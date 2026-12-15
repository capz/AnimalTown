#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Input;
using Dolphin.Diagnostics;
using Dolphin.Timing;

internal sealed partial class OnlinePlay:IDisposable
{
    const string Empty="00000000-0000-0000-0000-000000000000";
    readonly TownSession session;readonly DevConfig config;
    OnlineApi api=null!;OnlineMenuUi? ui;
    OnlineTravelStore.Snapshot? journal;
    GameState home;
    Action? serviceTick;
    bool toTitle;
    bool closingTown;
    bool erasingTown;
    bool closureCompleted;
    bool reviewLeaseActive;
    CancellationTokenSource stopping=new CancellationTokenSource();
    OnlinePlay(DevConfig config,TownSession session){this.config=config;this.session=session;home=session.State;}
    internal static bool Recover(DevConfig config,TownSession session)
    {
        if(!SaveCards.Enabled||!session.Loaded||session.Damaged)return !session.OnlineRecoveryRequired;
        OnlineTravelStore.Snapshot? saved;
        try
        {
            if(OnlineAuditCard.Pending(session.State))return Run(config,session,true);
            saved=OnlineTravelCard.Load(session.State);
        }
        catch(Exception)
        {
            using var notice=new OnlinePlay(config,session);notice.Message("Heading home","This card’s recovery record could not be verified. Keep the card and return to title.");return false;
        }
        if(saved==null)return true;
        session.State.HostedCommerceLocked=true;
        if(saved.Record.Phase==OnlineTravelPhase.Ready)
        {
            bool resident=false;for(int p=0;p<GameState.ProfileCount;p++)if(session.State.Profiles[p].Created)resident=true;
            if(!resident)return true; // A safely closed empty town may create its next profile offline.
        }
        return Run(config,session,true);
    }
    internal static bool CloseLastResident(DevConfig config,TownSession session,bool eraseTown=false)
    {
        using var flow=new OnlinePlay(config,session){closingTown=true,erasingTown=eraseTown};
        try{return flow.ConfirmClosure()&&flow.Show(false)&&flow.closureCompleted;}
        catch(Exception error){flow.ReleaseUi();flow.Message(eraseTown?"Town closure":"Last resident",Describe(error),eraseTown?"Your town has been kept.":"The resident has been kept.");return false;}
    }
    internal static bool Run(DevConfig config,TownSession session,bool recoveryOnly=false)
    {
        if(!SaveCards.Enabled)return true;
        using var flow=new OnlinePlay(config,session);
        try
        {
            if (!recoveryOnly && session.PostcardsRequested)
            {
                session.PostcardsRequested = false;
                return flow.ShowPostcards();
            }
            return flow.Show(recoveryOnly);
        }
        catch(Exception error)
        {
            DebugOverlay.WriteLine("ANIMALTOWN ONLINE FLOW FAILED "+FailureKind(error));
            flow.session.Flight.Cancel();
            flow.session.Online=null;flow.session.RestoreOnlineHome(flow.home);
            flow.ReleaseUi();
            flow.Message("Online play",Describe(error),"Your card and accepted progress are safe.");
            // An unsettled journal must never fall through into offline play.
            try{return !flow.toTitle&&!flow.auditRequired&&!OnlineAuditCard.Pending(flow.home)&&OnlineTravelCard.Load(flow.home)?.Record.Phase==OnlineTravelPhase.Ready;}
            catch(Exception){return false;}
        }
    }
    static string FailureKind(Exception error)
    {
        if(error is Dolphin.Network.SocketException socket)
            return "socket "+socket.ErrorCode+" tls "+Dolphin.Network.TlsConfiguration.LastErrorCode;
        return error is OperationCanceledException?"cancelled":error is TimeoutException?"timeout":error is FormatException?"reply":error is OutOfMemoryException?"memory":error is IOException?"io":error is InvalidOperationException?"operation":error is ArgumentException?"argument":error is IndexOutOfRangeException?"index":error is NullReferenceException?"null-reference":error is NotSupportedException?"unsupported":"runtime";
    }
    OnlineMenuUi Ui=>ui??=new OnlineMenuUi(session);
    T Await<T>(Task<T> request,string title="Travelling",string detail="Connecting…",bool saving=false)
    {
        PumpRequest(request,title,detail,saving);
        return request.GetAwaiter().GetResult();
    }
    void Await(Task request,string title,string detail)
    {
        PumpRequest(request,title,detail);
        request.GetAwaiter().GetResult();
    }
    void PumpRequest(Task request,string title,string detail,bool saving=false)
    {
        var cancellation=stopping;
        Ui.Set(title,"Keep your home card in "+SaveCards.Slot,detail,null,auditRequired?"":"B: cancel safely");
        while(!request.IsCompleted)
        {
            var pad=saving?Ui.PresentSave(serviceTick):Ui.Present(serviceTick);
            if(!auditRequired&&pad.B.WasPressed&&!cancellation.IsCancellationRequested)
            {cancellation.Cancel();Ui.Set("Returning safely","Your accepted progress is safe.","Finishing the interrupted step…",null,"");}
        }
        if(cancellation.IsCancellationRequested){stopping=new CancellationTokenSource();cancellation.Dispose();}
    }
    OnlineJson Request(string method,string path,string? body=null,string title="Travelling",string detail="Connecting…",bool saving=false)
    {
        EnsureAccess();
        try{return Await(api.Json(method,path,body,stopping.Token),title,detail,saving);}
        catch(IOException error)
        {
            if(reviewLeaseActive||error.Message!=OnlineApi.ExpiredAuthorization)throw;
            // The console clock can fall behind the service. This response
            // comes from authentication before the operation handler runs.
            EnsureAccess(forceRenewal:true);
            return Await(api.Json(method,path,body,stopping.Token),title,detail,saving);
        }
    }
    void EnsureAccess(bool forceRenewal=false)
    {
        if(reviewLeaseActive)return;
        if(!forceRenewal&&session.OnlineCredentials!=null&&session.OnlineCredentials.AccessExpiresAt>Clock.Timestamp+20000000)
        {
            if(api==null)
            {
                api=new OnlineApi(session.OnlineCredentials);
                Await(api.Initialize(stopping.Token),"Online","Opening your secure connection…");
            }
            return;
        }
        session.Online?.Disconnect();ReleaseUi();api?.Dispose();session.OnlineCredentials=null;
        OnlinePairing.Run(session);
        if(session.OnlineCredentials==null)throw new IOException("device-authorization-expired");
        api=new OnlineApi(session.OnlineCredentials);
        Await(api.Initialize(stopping.Token),"Online","Renewing your secure connection…");
    }
    void Message(string title,string detail,string subtitle="")
    {Ui.Set(title,subtitle,detail,new[]{"Continue"},"A: continue");Ui.Choose(serviceTick,false);}
    bool Show(bool recoveryOnly)
    {
        journal=OnlineTravelCard.Load(home);
        auditRequired=OnlineAuditCard.Pending(home);
        bool recoveringAudit=recoveryOnly&&auditRequired;
        auditIntroductionPending=auditRequired;
        if(!auditRequired&&!HasPendingReturn&&OfflineOnSelectedCard()){home.HostedCommerceLocked=false;return true;}
        if(HasPendingReturn)
        {
            int profile=journal!.Record.Profile;
            if(!home.Profiles[profile].Created||home.ProfileLocked(profile))throw new IOException("selected-villager-changed");
            if(home.ActiveProfile!=profile)session.SelectProfile(profile);
        }
        if(!ConnectService(out bool open))return !toTitle&&!HasPendingReturn&&!auditRequired;
        if(auditRequired)
        {
            while(true)
            {
                try{if(PrepareOnlineCard())break;throw new IOException("town-card-changed");}
                catch(Exception error)
                {
                    if(!IsServiceFailure(error)&&error is not InvalidOperationException)throw;
                    RetryAudit(error);
                }
            }
        }
        else if(!PrepareOnlineCard())return !toTitle&&!HasPendingReturn;
        if(HasPendingReturn)
        {
            if(!FinishReturn())return false;
            if(recoveryOnly&&!recoveringAudit)return true;
        }
        if(recoveryOnly&&!recoveringAudit)return journal==null||Sync();
        if(recoveringAudit&&auditRequired&&!Sync())return false;
        if(closingTown)return closureCompleted=CloseTown();
        while(!toTitle)
        {
            Ui.Set("Online","Linked as "+home.Name,"",new[]{open?"Join my open town":"Open gate","Visit a friend","Sync town","Account and service"},"A: choose   B: back");
            DebugOverlay.WriteLine("ANIMALTOWN ONLINE MENU READY");
            int choice=Ui.Choose();if(choice<0)break;
            if(choice==3)
            {
                if(AccountAndService()&&(!ConnectService(out open)||!PrepareOnlineCard()))return !toTitle&&!HasPendingReturn;
                continue;
            }
            if(choice==2){if(!Sync())return false;Message("Town synchronized","Your home card has the latest reviewed changes and earnings.");continue;}
            if(choice==0&&open)
            {
                Ui.Set("Your gate","Guests may play while your console is off.","The backend and tunnel must stay running.",new[]{"Play in my town","Close gate"},"A: choose   B: back");
                int action=Ui.Choose();if(action<0)continue;
                if(action==1){Request("DELETE","/v1/online/gate",title:"Your gate",detail:"Closing the gate…");open=false;continue;}
            }
            if(!Sync())return false;
            auditIntroductionPending=false;
            string host=api.Account,visit=Empty;
            if(choice==1)
            {
                string? friend=ChooseFriend();if(friend==null)continue;host=friend;
                try
                {
                    var admission=Request("POST","/v1/online/visits","{\"host\":"+OnlineApi.Quote(host)+"}","Travelling","Reserving your place in the town…");
                    visit=admission.Field("id").Text;
                }
                catch(IOException error)
                {
                    if(error.Message!="town-full")throw;
                    Message("Town full","That town is full. Choose another open town.");
                    continue;
                }
            }
            else{Request("POST","/v1/online/gate/open","{}","Your gate","Opening your town to friends and postcard visitors…");open=true;}
            if(!TravelTo(host,visit))return false;
            if(session.Flight.Phase==FlightPhase.Cruise)return true;
            if(session.PostcardsRequested)
            {
                session.PostcardsRequested=false;
                return ShowPostcards();
            }
            if(!ReadServiceGate(out open))return false;
        }
        return !toTitle&&!auditRequired&&(journal==null||journal.Record.Phase==OnlineTravelPhase.Ready);
    }
    bool ConfirmClosure()
    {
        string title=erasingTown?"Town closure":"Last resident";
        var bytes=new byte[OnlineTownProjection.MaximumBytes];int length=OnlineTownProjection.Write(home,bytes);
        var scene=OnlineTownProjection.Read(bytes,length);Array.Clear(bytes,0,bytes.Length);Ui.ReviewScene(scene,config);
        Ui.Set(title,erasingTown?"Review before erasing this town":"Review before deleting this profile","Close the gate and settle activity.\nKeep confirmed guest earnings.\nReview placements and mail.\nDeletion waits for safe closure.",new[]{"Review and close online town",erasingTown?"Keep town for now":"Keep resident for now"},"D-pad / A: choose   B: keep");
        Ui.ReviewFocus(0,home.HomeX(home.ActiveProfile)+3.5f,home.HomeZ(home.ActiveProfile)+4.5f,"Current town · closure review");
        try{return Ui.Choose()==0;}
        finally{Ui.EndReview();}
    }
    bool CloseTown()
    {
        string title=erasingTown?"Town closure":"Last resident";
        var state=Request("GET","/v1/online/card",title:title,detail:"Checking pending online activity…");
        if(erasingTown&&state.Field("retired").Flag)return true;
        if(state.Field("closed").Flag)return !erasingTown||RetireTown();
        Request("DELETE","/v1/online/gate",title:title,detail:"Closing admission and allowing guests to return home…");
        if(!Sync(allowHostedNpcVisits:false))return false;
        state=Request("GET","/v1/online/card",title:title,detail:"Checking the final verified card head…");
        string id=Await(OnlineApi.NewId(stopping.Token),title,"Preparing a durable closure…");
        var closed=Request("POST","/v1/online/closure","{\"id\":"+OnlineApi.Quote(id)+",\"revision\":"+state.Field("revision").Number+",\"fingerprint\":"+OnlineApi.Quote(state.Field("sha256").Text)+",\"wholeTown\":"+(erasingTown?"true":"false")+"}",title,"Preserving confirmed guest progress before closure…",saving:true);
        return closed.Field("closed").Flag&&closed.Field("sha256").Text==Fingerprint()&&(!erasingTown||RetireTown());
    }
    bool RetireTown()
    {
        string id=Await(OnlineApi.NewId(stopping.Token),"Town closure","Preparing recoverable town retirement…");
        var result=Request("POST","/v1/online/retire","{\"id\":"+OnlineApi.Quote(id)+"}","Town closure","Keeping the old checkpoint and protecting guest earnings…",saving:true);
        return result.Field("retired").Flag&&result.Field("town").Text==session.OnlineCredentials!.Town;
    }
    string? ChooseFriend()
    {
        int page=0;
        while(true)
        {
            var listed=Request("GET","/v1/online/friends?page="+page,title:"Visit a friend",detail:"Looking for open towns…");
            var friends=listed.Field("friends").Children;
            if(friends.Count==0){Message("Visit a friend","No mutual friends have an open town. Open the account page to add each other as friends.");return null;}
            // Keep the approved four-row list and page through all server rows.
            for(int start=0;start<friends.Count;start+=3)
            {
                int count=Math.Min(3,friends.Count-start);bool more=start+count<friends.Count||listed.Field("more").Flag;
                var labels=new string[count+1];
                for(int i=0;i<count;i++)
                {
                    var town=friends[start+i];int capacity=GuestCapacity(town),guests=town.Field("guests").Int32;
                    labels[i]=town.Field("name").Text+(guests>=capacity?"   Full":"   "+guests+" / "+capacity);
                }
                labels[count]=more?"More towns":"Refresh";
                Ui.Set("Visit a friend","Open towns · mutual friends","",labels,"A: visit   B: back");int choice=Ui.Choose();if(choice<0)return null;
                if(choice<count)
                {
                    var town=friends[start+choice];
                    if(town.Field("guests").Int32>=GuestCapacity(town)){Message("Town full","Choose a town with a free guest place.");start-=3;continue;}
                    return town.Field("id").Text;
                }
            }
            if(listed.Field("more").Flag)page++;else page=0;
        }
    }
    static int GuestCapacity(OnlineJson town)=>Math.Min(town.Optional("capacity")?.Int32??Town.VisitorCount,Town.VisitorCount);
    bool Sync(bool allowHostedNpcVisits=true)
    {
        DebugOverlay.WriteLine("ANIMALTOWN ONLINE SYNC BEGIN");
        if(!PrepareOnlineCard())return false;
        if(!auditRequired)auditIntroductionPending=!closingTown;
        else if(!HasPendingReturn&&!Review())return false;
        var status=Request("GET","/v1/online/card",title:"Sync town",detail:"Checking this card’s acknowledged save…");
        var pending=status.Field("pending");
        if(!pending.Null)
        {
            if(journal==null||journal.Record.Reservation!=pending.Field("id").Text)throw new IOException("card-lineage-changed");
            // The server may have reserved just before a card-write failure.
            if(journal.Record.Phase==OnlineTravelPhase.Ready)
                Remember(OnlineTravelPhase.Reserved,journal.Record.Revision,journal.Record.Fingerprint,journal.Record.Reservation);
            return FinishReturn();
        }
        var npcAuthority=NpcAuthorityRequest("GET","");
        bool hostNpcVisits=allowHostedNpcVisits&&npcAuthority.Field("available").Flag;
        bool releasedNpcAuthority=RecoverNpcAuthorityMarker(npcAuthority,hostNpcVisits);
        long revision=status.Field("revision").Number;
        if(journal==null)
        {
            string fingerprint=Fingerprint();
            // Persist and read back the first lineage before importing it.
            // Recover an interrupted import only when the acknowledged save
            // is byte-identical to the selected card.
            if(revision>0&&fingerprint!=status.Field("sha256").Text)throw new IOException("card-lineage-changed");
            string intent=Await(OnlineApi.NewId(stopping.Token),"Sync town","Recording the first card checkpoint before upload…");
            Remember(OnlineTravelPhase.Ready,revision>0?revision:1,fingerprint,intent);
        }
        OnlineJson head=status;
        long parent=journal!.Record.Revision;
        string savedFingerprint=auditRequired?WaitForAudit(OnlineAuditCard.FingerprintAsync(home,onlineCardContainer)):Fingerprint();
        if(revision>parent&&savedFingerprint==status.Field("sha256").Text)
        {
            // Recover a server-acknowledged replacement whose local journal
            // write was interrupted. The current card binding was checked above.
            string intent=Await(OnlineApi.NewId(stopping.Token),"Sync town","Recovering the acknowledged card checkpoint…");
            Remember(OnlineTravelPhase.Ready,revision,savedFingerprint,intent);
            parent=revision;
        }
        if(!auditRequired&&(revision!=parent||savedFingerprint!=status.Field("sha256").Text))
        {
            if(revision==0&&parent!=1)throw new IOException("card-lineage-changed");
            var uploaded=Await(api.Upload(home,revision==0?null:parent,onlineCardContainer,stopping.Token),"Sync town","Uploading and verifying this card’s offline progress…",saving:true);
            head=Request("GET","/v1/online/card",title:"Sync town",detail:"Verifying the acknowledged checkpoint…");
            if(head.Field("revision").Number!=uploaded.Field("revision").Number)throw new IOException("card-lineage-changed");
        }
        if(!head.Field("residentReview").Null)
        {
            if(head.Field("residentReview").Field("sha256").Text!=Fingerprint())throw new IOException("card-lineage-changed");
            RequireAudit();
            if(!Review())return false;
            head=Request("GET","/v1/online/card",title:"Sync town",detail:"Verifying your saved town changes…");
            if(!head.Field("residentReview").Null)throw new IOException("resident-review-required");
        }
        if(hostNpcVisits&&!releasedNpcAuthority)head=SynchronizeNpcAuthority(npcAuthority,head);
        string id=Await(OnlineApi.NewId(stopping.Token),"Sync town","Preparing a recoverable card reservation…");
        Remember(OnlineTravelPhase.Ready,head.Field("revision").Number,head.Field("sha256").Text,id);
        Reserve(api.Account,Empty);
        return FinishReturn();
    }
    void Remember(OnlineTravelPhase phase,long revision,string fingerprint,string reservation)
    {
        var value=new OnlineTravelRecord(api.Origin,session.OnlineCredentials!.Town,api.Account,reservation,revision,home.ActiveProfile,phase,fingerprint);
        Ui.Save(()=>journal=OnlineTravelCard.Save(home,journal,value));home.HostedCommerceLocked=true;
        DebugOverlay.WriteLine("ANIMALTOWN ONLINE JOURNAL phase "+(int)phase+" revision "+revision);
    }
    void Reserve(string host,string visit)
    {
        if(journal==null||journal.Record.Phase!=OnlineTravelPhase.Ready)throw new IOException("card-reservation-required");
        string id=Await(OnlineApi.NewId(stopping.Token),"Travelling","Preparing your home card…");
        Remember(OnlineTravelPhase.Ready,journal.Record.Revision,journal.Record.Fingerprint,id);
        Request("POST","/v1/online/reservations","{\"id\":"+OnlineApi.Quote(id)+",\"host\":"+OnlineApi.Quote(host)+",\"visit\":"+OnlineApi.Quote(visit)+",\"revision\":"+journal.Record.Revision+",\"fingerprint\":"+OnlineApi.Quote(journal.Record.Fingerprint)+",\"profile\":"+home.ActiveProfile+"}",saving:true);
        Remember(OnlineTravelPhase.Reserved,journal.Record.Revision,journal.Record.Fingerprint,id);
        Request("POST","/v1/online/reservations/"+id+"/activate","{}",saving:true);
        Remember(OnlineTravelPhase.Active,journal.Record.Revision,journal.Record.Fingerprint,id);
    }
    bool Review()
    {
        bool renew=false;
        while(true)
        {
            try
            {
                EnsureAccess(forceRenewal:renew);renew=false;
                if(auditRequired)
                {
                    RequireAudit();
                    RecoverAuditCheckpoint(ReadAuditStatus());
                }
                int outcome=ReviewSession();
                if(outcome==1)return true;
                renew=outcome==2;
            }
            catch(Exception error)
            {
                if(!auditRequired||!IsServiceFailure(error)&&error is not OperationCanceledException&&error is not InvalidOperationException)throw;
                RetryAudit(error);
                ReloadAuditHome();
                if(error.Message==OnlineApi.ExpiredAuthorization)renew=true;
            }
        }
    }
    int ReviewSession()
    {
        OnlineJson started;
        try{started=Request("POST","/v1/review?checkpoint=true","{}","Town review","Checking for changes around town…",saving:true);}
        catch(IOException error)
        {
            if(error.Message=="review-empty")return 1;
            if(error.Message is "review-in-progress" or "audit-checkpoint-pending")RequireAudit();
            throw;
        }
        string lease=started.Field("lease").Text;
        long nextBeat=Clock.Timestamp+3000000;Task<OnlineJson>? heartbeat=null;Action? previous=serviceTick;
        void Tick()
        {
            previous?.Invoke();
            if(heartbeat!=null&&heartbeat.IsCompleted)
            {
                var completed=heartbeat;heartbeat=null;
                try{completed.GetAwaiter().GetResult();}
                catch(IOException error){if(error.Message==OnlineApi.ExpiredAuthorization||error.Message=="review-lease-ended")throw;}
                catch(OperationCanceledException){}
            }
            if(heartbeat==null&&Clock.Timestamp>=nextBeat){nextBeat=Clock.Timestamp+3000000;heartbeat=api.Json("POST","/v1/review/"+lease+"/heartbeat","{}",stopping.Token);}
        }
        reviewLeaseActive=true;
        serviceTick=Tick;
        try
        {
            RequireAudit();
            if(started.Optional("checkpointMode")?.Flag!=true)throw new IOException("audit-save-service-update-required");
            if(!AuditIntroduction())return 2;
            var status=Request("GET","/v1/online/card",title:"Town review",detail:"Checking for changes around town…");
            if(!status.Field("residentReview").Null)
            {
                int outcome=ReviewResidents(lease,status.Optional("groundConflicts")?.Flag==true);
                return outcome==1?3:outcome;
            }
            if(status.Optional("groundReview")?.Flag==true)
            {
                int outcome=ReviewGroundChanges(lease);
                if(outcome!=1)return outcome;
            }
            while(true)
            {
                var page=Request("GET","/v1/review/"+lease+"/placements?preview=true",title:"Town review",detail:"Reading the latest remaining placements…");
                var entries=page.Field("entries").Children;if(entries.Count==0)return 1;
                var entry=entries[0];int item=entry.Field("item").Int32;
                if(!Catalog.Valid(item))throw new FormatException("Invalid reviewed item.");
                LoadReviewScene(lease);
                string itemName=Catalog.Items[item].Name;
                var preview=new OnlinePlacementPreview(entry);
                Ui.Set("Town review",itemName,"Spot "+entry.Field("x").Number+", "+entry.Field("z").Number+" · room "+entry.Field("room").Number+"\nGuests wait during review.\nEach decision is saved.",new[]{"Keep in town","Send to Koban"},"D-pad / A: choose");
                Ui.ReviewFocus(entry.Field("room").Int32,entry.Field("x").Int32+.5f,entry.Field("z").Int32+1.5f,itemName);
                if(!preview.HasConflictingPlacements)
                {
                    Ui.ReviewSelection(index=>preview.Show(Ui,index==0,false));
                    int choice=AuditChoice("A visitor left this "+itemName.ToLowerInvariant()+" here. Would you like to keep it?");
                    if(choice<0)return 2;
                    try{Decide(entry,choice==0?"keep":"koban");continue;}
                    catch(IOException error){if(error.Message!="placement-conflict")throw;}
                }
                Ui.Set("Choose this spot","Placements overlap here","The displaced item goes to Koban.\nYour purchases and earnings stay yours.",new[]{"Keep my placement","Keep guest placement"},"D-pad / A: choose");
                Ui.ReviewSelection(index=>preview.Show(Ui,index!=0,index!=0));
                int conflictChoice=AuditChoice("These items overlap. Which should stay here? I'll take the other to Koban.");
                if(conflictChoice<0)return 2;
                Decide(entry,conflictChoice==0?"koban":"keep-guest");
            }
        }
        catch(IOException error)
        {
            if(error.Message==OnlineApi.ExpiredAuthorization)return 2;
            if(error.Message=="review-lease-ended")return 3;
            if(error.Message is "guest-placement-not-found" or "placement-changed" or "ground-removal-not-found")return 3;
            if(error.Message is "koban-capacity-exceeded" or "resident-review-capacity" or "ground-conflict-capacity")
                return MakeRoomInKoban(lease);
            throw;
        }
        finally
        {
            serviceTick=previous;
            try
            {
                Ui.EndReview();
                if(heartbeat!=null)try{Await(heartbeat,"Town review","Finishing the review heartbeat…");}catch(IOException){}
                try{Request("DELETE","/v1/review/"+lease,title:"Town review",detail:"Resuming guests…");}catch(IOException){/* The bounded lease expires if release cannot reach the service. */}
            }
            finally{reviewLeaseActive=false;}
        }
        void Decide(OnlineJson entry,string kind)
        {
            string op=WaitForAudit(OnlineApi.NewId(stopping.Token));
            ConfirmAuditChoice("/v1/review/"+lease+"/placements/ops","{\"id\":"+OnlineApi.Quote(op)+",\"placement\":"+OnlineApi.Quote(entry.Field("id").Text)+",\"version\":"+entry.Field("version").Number+",\"kind\":"+OnlineApi.Quote(kind)+"}");
        }
    }
    int ReviewGroundChanges(string lease)
    {
        string path="/v1/review/"+lease+"/ground";
        while(true)
        {
            var entry=Request("GET",path,title:"Town review",detail:"Reading requests to remove plants and trees…").Field("entry");
            if(entry.Null)return 1;
            int kind=entry.Field("kind").Int32,item=entry.Field("item").Int32;
            int x=entry.Field("x").Int32,z=entry.Field("z").Int32;
            if((kind!=2&&kind!=3)||!Catalog.Valid(item)||(uint)x>=Town.Width||(uint)z>=Town.Height)
                throw new FormatException("Invalid ground review.");
            bool available=entry.Field("available").Flag;
            string name=kind==2?Catalog.Items[item].Name:item==2?"Palm tree":item==Catalog.PineSapling?"Pine tree":
                item==Catalog.CherrySapling?"Cherry blossom tree":Catalog.Items[item].Name+" tree";
            LoadReviewScene(lease);
            Ui.Set(kind==3?"Tree removal":"Plant removal","Requested by "+entry.Field("villager").Text,
                available?"If approved, it goes to Koban for replanting.\nGuests wait during review.":"This spot has changed since the request.",
                available?new[]{"Approve removal",kind==3?"Keep tree":"Keep plant"}:new[]{"Keep current spot"},"D-pad / A: choose");
            Ui.ReviewFocus(0,x+.5f,z+1.5f,name);
            if(available)
            {
                var before=new ReviewOutline(0,x,z,1,1,item,0,false,kind);
                var outlines=new[]{before};
                Ui.ReviewSelection(index=>Ui.ReviewGround(before,outlines,index==0));
            }
            int choice=AuditChoice(available?"A visitor asked to remove this "+name.ToLowerInvariant()+". Should I take it to Koban for replanting?":"This spot has changed since the request. Let's keep what's here now.");
            if(choice<0)return 2;
            string op=WaitForAudit(OnlineApi.NewId(stopping.Token));
            string body="{\"id\":"+OnlineApi.Quote(op)+",\"removal\":"+OnlineApi.Quote(entry.Field("id").Text)+
                ",\"approve\":"+(available&&choice==0?"true":"false")+"}";
            try{ConfirmAuditChoice(path+"/ops",body);}
            catch(IOException error){if(error.Message!="ground-removal-changed")throw;}
        }
    }
    void LoadReviewScene(string lease)
    {
        var scene=Await(api.ReviewScene(lease,stopping.Token),"Town review","Loading the current town for inspection…");
        Ui.ReviewScene(scene,config);
    }
    int ReviewGroundConflicts(string lease)
    {
        string path="/v1/review/"+lease+"/ground-conflicts";
        while(true)
        {
            var page=Request("GET",path,title:"Town review",detail:"Checking for changes at the same spot…");
            var entry=page.Field("entry");if(entry.Null)return 1;
            int x=entry.Field("x").Int32,z=entry.Field("z").Int32;
            if((uint)x>=Town.Width||(uint)z>=Town.Height)throw new FormatException("Invalid ground review position.");
            var local=ReviewGroundItem(entry.Field("local"),x,z);var online=ReviewGroundItem(entry.Field("online"),x,z);
            bool empty=local==null&&online==null, fits=entry.Field("fits").Flag&&!empty;
            LoadReviewScene(lease);
            Ui.Set("Choose this spot","Card and online town changes",
                empty?"The find is gone from both saves.\nYour saved pockets stay as they are.":
                    fits?"The item you set aside goes to the koban.\nChoose what stays here.":"The online change no longer fits here.\nKeep this spot and send the item to the koban.",
                empty?new[]{"Confirm empty spot"}:fits?new[]{"Keep my card's version","Keep the online version"}:new[]{"Keep my card's version"},"D-pad / A: choose");
            Ui.ReviewFocus(0,x+.5f,z+1.5f,"Spot "+x+", "+z);
            var before=local==null?OnlinePlacementPreview.NoOutlines:new[]{new ReviewOutline(0,x,z,1,1,local.Item,0,false,local.Kind)};
            Ui.ReviewSelection(index=>Ui.ReviewGroundConflict(x,z,online,before,index==1));
            int choice=AuditChoice(empty?"This spot is empty in both saves. Let's keep it clear.":fits?"This spot changed on your card and online. Which version should stay?":"The online change won't fit here. I'll take it to Koban.");
            if(choice<0)return 2;
            string op=WaitForAudit(OnlineApi.NewId(stopping.Token));
            string body="{\"id\":"+OnlineApi.Quote(op)+",\"review\":"+OnlineApi.Quote(page.Field("review").Text)+
                ",\"cell\":"+entry.Field("cell").Number+",\"stamp\":"+OnlineApi.Quote(entry.Field("stamp").Text)+
                ",\"keepOnline\":"+(choice==1?"true":"false")+"}";
            try{ConfirmAuditChoice(path+"/ops",body);}
            catch(IOException error){if(error.Message!="ground-conflict-changed")throw;}
        }
    }
    static GroundItem? ReviewGroundItem(OnlineJson row,int x,int z)
    {
        if(row.Null)return null;
        int item=row.Field("item").Int32,kind=row.Field("kind").Int32;
        if(!Catalog.Valid(item)||(uint)kind>3)throw new FormatException("Invalid ground review item.");
        return new GroundItem{Item=item,Kind=kind,X=x,Z=z,Wrapped=row.Field("wrapped").Flag};
    }
    int ReviewResidents(string lease,bool groundReview)
    {
        if(groundReview)
        {
            int outcome=ReviewGroundConflicts(lease);if(outcome!=1)return outcome;
        }
        string path="/v1/review/"+lease+"/residents";
        var page=Request("GET",path,title:"Sync town",detail:"Checking saved town changes…");
        string op=WaitForAudit(OnlineApi.NewId(stopping.Token));
        try
        {
            ConfirmAuditChoice(path+"/complete","{\"id\":"+OnlineApi.Quote(op)+",\"review\":"+OnlineApi.Quote(page.Field("id").Text)+",\"version\":"+page.Field("version").Number+"}");
            return 1;
        }
        catch(IOException error){if(error.Message=="ground-conflict-review-required")return 3;throw;}
    }
    bool FinishReturn()
    {
        if(journal==null)return true;
        while(true)
        {
            try
            {
                if(journal!.Record.Phase==OnlineTravelPhase.Published)
                {Acknowledge();CompleteAudit();return true;}
                string path="/v1/online/reservations/"+journal.Record.Reservation;
                OnlineJson? publication=null;
                if(journal.Record.Phase==OnlineTravelPhase.Reserved||journal.Record.Phase==OnlineTravelPhase.Active)
                {
                    publication=Request("GET",path,title:"Heading home",detail:"Checking the state of your return…");
                    // A reset can occur after the service seals the return and
                    // before the Publishing journal reaches the memory card.
                    if(publication.Field("phase").Int32<2)
                    {
                        if(!Review())return false;
                        publication=Request("POST",path+"/settlement","{}","Heading home","Preparing your home, purchases and earnings…",saving:true);
                    }
                    Remember(OnlineTravelPhase.Publishing,publication.Field("revision").Number,publication.Field("sha256").Text,journal.Record.Reservation);
                }
                if(journal.Record.Phase!=OnlineTravelPhase.Publishing)throw new IOException("card-reservation-required");
                publication??=Request("GET",path,title:"Heading home",detail:"Recovering your verified home checkpoint…");
                if(publication.Field("revision").Number!=journal.Record.Revision||publication.Field("sha256").Text!=journal.Record.Fingerprint)throw new IOException("publication-fingerprint-mismatch");
                // If the new bank won immediately before a cut, its exact
                // fingerprint permits the same acknowledgment without saving a
                // second generation. Every other case uses the guarded writer.
                string cardFingerprint=auditRequired?WaitForAudit(OnlineAuditCard.FingerprintAsync(home,onlineCardContainer)):Fingerprint();
                bool already=cardFingerprint==journal.Record.Fingerprint;
                if(!already)
                {
                    using var download=Await(api.Download(journal.Record.Reservation,publication,stopping.Token),"Heading home","Downloading and checking your home checkpoint…");
                    Ui.Set("Heading home","Keep your home card in "+SaveCards.Slot,"Saving and reading back your home…",null,"");Ui.Present();
                    if(auditRequired)PublishAudit(download);else Ui.Save(()=>Publish(download));
                }
                Remember(OnlineTravelPhase.Published,journal.Record.Revision,journal.Record.Fingerprint,journal.Record.Reservation);
                Acknowledge();CompleteAudit();return true;
            }
            catch(Exception error)
            {
                DebugOverlay.WriteLine("ANIMALTOWN ONLINE RETURN FAILED "+FailureKind(error));
                if(auditRequired)
                {
                    RetryAudit(error);ReloadAuditHome();
                    if(journal!.Record.Phase==OnlineTravelPhase.Ready)return Sync();
                    continue;
                }
                Ui.Set("Heading home","Your accepted progress is waiting safely.",Describe(error)+"\nReinsert your home card, then try again.",new[]{"Retry saving","Change service","Return to title"},"A: choose");
                int choice=Ui.Choose(null,false);
                if(choice==0){ReloadHome();journal=OnlineTravelCard.Load(home)??throw new IOException("The recovery record is missing. Keep this card.");continue;}
                if(choice==1)
                {
                    string? changed=Ui.EditService(api.Origin);if(changed==null)continue;
                    Ui.Save(()=>OnlineServiceOrigin.Save(changed));session.OnlineCredentials=null;
                    Message("Recover online progress","Open this same town again and relink your account. The new service must prove it still holds this pending return.");
                }
                toTitle=true;return false;
            }
        }
    }
    string Fingerprint()
    {
        using var card=SaveCards.Mount();var storage=new CardSaveStorage(card,new byte[0],new byte[0],SaveCards.Device,initializeArchive:false);
        using var export=new SaveRepository(storage).OpenCheckpointExport(home);using var hash=new OnlineCheckpointHash();var buffer=new byte[16384];int count;
        while(true)
        {
            FrameProfile.BeginSetupFrame();count=export.Read(buffer,0,buffer.Length);
            if(count==0){FrameProfile.CancelOpenFrame();break;}
            hash.Append(buffer,0,count);Ui.Present(serviceTick);
        }
        Array.Clear(buffer,0,buffer.Length);return hash.Complete();
    }
    void Publish(OnlineCheckpointDownload download)
    {
        SaveRepository? repository=null;
        try
        {
            using var card=SaveCards.Mount();
            var storage=new CardSaveStorage(card,File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3")),File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3")),SaveCards.Device,home);
            repository=new SaveRepository(storage);
            home=download.Publish(repository,home);home.HostedCommerceLocked=true;session.RestoreOnlineHome(home);
            FrameProfile.QualificationEvent(4,unchecked((uint)download.Position),(uint)repository.PublicationStage);
        }
        catch(Exception error)
        {
            try{DebugOverlay.WriteLine("ANIMALTOWN ONLINE PUBLICATION FAILED download "+(int)download.Stage+" repository "+(int)(repository?.PublicationStage??OnlinePublicationStage.None)+" reason "+OnlineReturnFailure.InvariantReason(error));}
            catch(Exception){} // Evidence must not replace the original failure.
            throw;
        }
    }
    void ReloadHome()
    {
        using var card=SaveCards.Mount();var storage=new CardSaveStorage(card,new byte[0],new byte[0],SaveCards.Device,home,initializeArchive:false);
        var loaded=new SaveRepository(storage).Load(home)??throw new IOException("The home card could not be read.");
        if(loaded.Town.Jobs.TownId!=home.Town.Jobs.TownId)throw new IOException("The home card changed.");home=loaded;home.HostedCommerceLocked=true;session.RestoreOnlineHome(home);
    }
    void Acknowledge()
    {
        Request("POST","/v1/online/reservations/"+journal!.Record.Reservation+"/published","{\"fingerprint\":"+OnlineApi.Quote(journal.Record.Fingerprint)+"}","Heading home","Confirming the card readback…",saving:true);
        Remember(OnlineTravelPhase.Ready,journal.Record.Revision,journal.Record.Fingerprint,journal.Record.Reservation);
    }
    void Connect(OnlinePlayVisit visit,bool reconnect=false)
    {
        // Let ordinary input (including capture controls) run after world
        // disposal and before even the first synchronous connection work.
        Ui.Set("Travelling","Keep your home card in "+SaveCards.Slot,reconnect?"Reconnecting… Your accepted actions will be recovered.":"Connecting to the town…",null,"B: cancel safely");
        ControllerState initialPad;
        do{initialPad=Ui.Present(serviceTick);}while(FrameProfile.InputConsumed);
        if(initialPad.B.WasPressed)throw new OperationCanceledException();
        FrameProfile.BeginSetupOperation();
        DebugOverlay.WriteLine(reconnect?"ANIMALTOWN ONLINE RECONNECT BEGIN":"ANIMALTOWN ONLINE CONNECT BEGIN");
        if(session.OnlineCredentials!.AccessExpiresAt<Clock.Timestamp+30000000)
        {
            visit.Connection?.Dispose();ReleaseUi();api.Dispose();session.OnlineCredentials=null;OnlinePairing.Run(session);
            if(session.OnlineCredentials==null)throw new IOException("device-authorization-expired");
            api=new OnlineApi(session.OnlineCredentials);Await(api.Initialize(stopping.Token),"Travelling","Renewing the secure connection…");
        }
        var issued=Request("POST","/v1/gameplay/tickets","{\"host\":"+OnlineApi.Quote(visit.Host)+",\"visit\":"+OnlineApi.Quote(visit.Visit)+"}","Travelling",reconnect?"Reconnecting… Your accepted actions will be recovered.":"Connecting to the town…");
        var muted=issued.Optional("mutes");
        if(muted!=null)
        {
            if(muted.Children.Count>32)throw new FormatException("The mute list is too long.");
            var mutes=new OnlineId[muted.Children.Count];
            for(int i=0;i<mutes.Length;i++)mutes[i]=OnlineIdentifiers.Parse(muted.Children[i].Text);
            visit.LoadMutes(mutes);
        }
        string hex=issued.Field("ticket").Text;if(!OnlineCardCredential.Hex(hex,0,64))throw new FormatException("Invalid gameplay ticket.");
        var ticket=new byte[32];const string digits="0123456789abcdef";
        for(int i=0;i<32;i++){char a=hex[i*2],b=hex[i*2+1];if(a>='A'&&a<='F')a=(char)(a+32);if(b>='A'&&b<='F')b=(char)(b+32);int high=digits.IndexOf(a),low=digits.IndexOf(b);ticket[i]=(byte)(high*16+low);}
        DebugOverlay.WriteLine("ANIMALTOWN ONLINE WSS BEGIN");
        var connection=Await(OnlineGameplayConnection.ConnectAsync(api.Origin,ticket,visit.State,stopping.Token),"Travelling","Loading the town and your pockets…");
        DebugOverlay.WriteLine("ANIMALTOWN ONLINE WSS READY");
        visit.SetToolSupport(issued.Optional("guestTools")?.Flag==true);
        if(reconnect)visit.Reconnect(connection);else visit.Connection=connection;
        visit.CredentialExpiresAt=session.OnlineCredentials!.AccessExpiresAt;
        long deadline=Clock.Timestamp+30000000;
        while(visit.World==null||visit.State.NeedsSnapshot||visit.Recovering||connection.Epoch==0||!connection.TryGetActor(connection.LocalSlot,out _))
        {
            FrameProfile.BeginSetupFrame();Tick(visit);
            if(!visit.Connected||Clock.Timestamp>=deadline)throw new IOException("online-connection-interrupted");Ui.Present();
        }
        DebugOverlay.WriteLine("ANIMALTOWN ONLINE WORLD SYNC READY");
        if(FrameProfile.RecordingSetup)
        {
            // Finish the final synchronous setup interval, then preserve this
            // capture before gameplay can contribute another presentation.
            Ui.Present();FrameProfile.FreezeSetupCapture();
        }
    }
    void Play(string host,string membership)
    {
        using var visit=new OnlinePlayVisit(api.Account,host,membership,home.ActiveProfile);Connect(visit);
        session.Online=visit;
        try
        {
            while(!visit.ReturnRequested)
            {
                session.ShowOnlineWorld(visit.World!);ReleaseUi();
                int action = Program.RunSession(config,session);
                DebugOverlay.WriteLine("ANIMALTOWN ONLINE WORLD EXIT");
                session.RestoreOnlineHome(home);
                if (action == OnboardingFlow.ToTitle)
                {
                    toTitle = true;
                    return;
                }
                if (action == TownGame.TravelRestart && session.Flight.Phase == FlightPhase.Cruise)
                    return;
                if(visit.ControlRequested!=0)
                {
                    int control=visit.ControlRequested;visit.ControlRequested=0;serviceTick=()=>Tick(visit);
                    try
                    {
                        if(control==1){Review();CompleteAudit();}
                        else if(control==2)
                        {
                            var status=Request("GET","/v1/online/gate",title:"Your guests",detail:"Checking the current guests…");var guests=status.Field("guests").Children;
                            if(guests.Count==0)Message("Your guests","There are no guests to remove.");
                            else
                            {
                                var labels=new string[guests.Count];for(int i=0;i<labels.Length;i++)labels[i]="Remove "+guests[i].Field("name").Text;
                                Ui.Set("Your guests","Removed guests cannot rejoin this gate.","Their accepted purchases and earnings stay safe.",labels,"A: remove   B: back");
                                int choice=Ui.Choose(serviceTick);if(choice>=0)Request("POST","/v1/online/visits/"+guests[choice].Field("id").Text+"/end","{}","Your guests","Removing this guest…");
                            }
                        }
                        else{Request("DELETE","/v1/online/gate",title:"Your gate",detail:"Closing the gate…");visit.ReturnRequested=true;}
                    }
                    finally{serviceTick=null;}
                }
                if(!visit.Connected&&!visit.ReturnRequested)
                {
                    while(true)
                    {
                        try{Connect(visit,true);break;}
                        catch(Exception error)
                        {
                            Ui.Set("Travelling","Your accepted progress is safe.",Describe(error),new[]{"Reconnect","Return home"},"A: choose",unreachable:true);
                            if(Ui.Choose(null,false)==0)continue;visit.ReturnRequested=true;break;
                        }
                    }
                }
            }
        }
        finally
        {
            session.Online=null;session.RestoreOnlineHome(home);
        }
    }
    bool TravelTo(string host, string visit)
    {
        try
        {
            Reserve(host, visit);
            Play(host, visit);
        }
        finally
        {
            if (visit != Empty) EndGuestVisit(visit);
        }
        // Both guest exits must publish and acknowledge the verified private
        // home before we resume play there or allow another profile to load.
        if (!FinishReturn() || toTitle) return false;
        session.PrepareLanding();
        return true;
    }

    void EndGuestVisit(string membership)
    {
        try{Request("POST","/v1/online/visits/"+membership+"/end","{}","Heading home","Leaving the visited town…");}
        catch(Exception error){DebugOverlay.WriteLine("ANIMALTOWN ONLINE LEAVE FAILED "+FailureKind(error));}
    }
    static void Tick(OnlinePlayVisit visit)
    {
        long at=FrameProfile.BeginOnline();
        try{visit.Tick(default);}finally{FrameProfile.EndOnline(at);}
    }
    static string Describe(Exception error)
    {
        string code=error.Message??"";
        if(code==OnlineCredentialCard.PendingNpcVisits||code=="offline-npc-visit-unsettled")return OnlineCredentialCard.PendingNpcVisits;
        if(code=="town-full")return "That town is full. Choose another open town.";
        if(code=="town-in-review")return "The owner is reviewing the town. Your visit will resume shortly.";
        if(code=="card-lineage-changed"||code=="offline-reconciliation-required"||code=="offline-ground-conflict")return "This card needs reconciliation. Keep the original card and return to title.";
        if(code=="original-service-required")return "This service could not prove the existing return. Keep this card and reconnect to the backend holding its progress.";
        if(code=="device-authorization-expired"||code==OnlineApi.ExpiredAuthorization)return "Your online link needs renewal. Reopen Online with this same card.";
        if(code=="placement-conflict")return "That spot has changed. Check the latest placement to finish the review.";
        if(code is "town-card-changed" or "town-audit-card-changed" or "town-audit-card-missing")return "Reinsert the home card to finish the review.";
        if(code=="audit-save-service-update-required")return "The online service needs an update before it can save this review.";
        if(code=="koban-capacity-exceeded")return "Make room in the koban before completing this review.";
        if(code=="online-closure-pending")return "Guests or queued mail still need to finish returning. The gate is closed and your resident is kept. Try deletion again after their progress settles.";
        if(code=="online-town-closed")return "This online town was closed before its last resident was removed. Synchronize the new resident changes before reopening.";
        return "The connection or card could not be verified. Your accepted progress is safe.";
    }
    void ReleaseUi(){ui?.Dispose();ui=null;LoadingScreen.Finish();TextureCache.TrimUnused();AnimalTown.GameCube.NativeTexturePages.Collect();}
    public void Dispose(){serviceTick=null;stopping.Cancel();stopping.Dispose();ReleaseUi();api?.Dispose();}
}
#endif
