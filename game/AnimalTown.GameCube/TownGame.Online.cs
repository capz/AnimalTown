#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using AnimalTown.Jobs;
using AnimalTown.Online;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    sealed class OnlineJobRow
    {
        internal OnlineId Id;internal int Requester,Target,Template,Item,Phase,Version,Pocket;internal long Due;
        internal static OnlineJobRow Read(OnlinePacketReader r)=>new OnlineJobRow{Id=r.Id(),Requester=r.Int(),Target=r.Int(),Template=r.Int(),Item=r.Int(),Phase=r.Int(),Version=r.Int(),Due=r.Long(),Pocket=r.Int()};
    }
    readonly string[] onlineLabels=new string[40];int onlineRows,onlineSelected,onlineMode,onlineReply,onlinePage,onlinePocket;
    readonly WrappedText onlineDescription=new WrappedText(48),onlineStatusText=new WrappedText(60);
    readonly WrappedText onlineShopDetail=new WrappedText(25),onlineShopStatus=new WrappedText(25);
    readonly TextPages[] onlineChatText={new TextPages(54),new TextPages(54),new TextPages(54)};
    readonly string[] onlineChatBodies=new string[3],onlineChatSpeakers=new string[3];
    OnlineId onlinePlacementId;
    readonly int[] onlineValues=new int[40];
    readonly OnlineJobRow?[] onlineJobs=new OnlineJobRow?[5];OnlineJobRow? onlineJob;
    int onlineNpc=-1,onlinePrice=100,onlineDigit=2,onlineShopFixture,onlineShopSource;bool onlineReprice;
    string onlineTitle="Online",onlineDetail="",onlineStatus="",onlinePausedScreen="world";

    // Only persisted commands and the explicit Save Now check need feedback.
    // Do not show a card for snapshot traffic, browsing or chat.
    private bool OnlineSaving
    {
        get{
            var pending=session.Online?.Pending;
            if(pending==null)return false;
            var kind=pending.Kind;
            return kind==OnlineCommandKind.Inventory||kind==OnlineCommandKind.EnterRoom||
                kind==OnlineCommandKind.Place||kind==OnlineCommandKind.MovePlacement||kind==OnlineCommandKind.PickupPlacement||
                kind==OnlineCommandKind.Buy||kind==OnlineCommandKind.List||kind==OnlineCommandKind.CancelListing||kind==OnlineCommandKind.Reprice||
                kind==OnlineCommandKind.AcceptJob||kind==OnlineCommandKind.CompleteJob||kind==OnlineCommandKind.AbandonJob||
                kind==OnlineCommandKind.CollectReward||kind==OnlineCommandKind.SendMail||kind==OnlineCommandKind.Mute||kind==OnlineCommandKind.Report||
                kind==OnlineCommandKind.EquipTool||kind==OnlineCommandKind.UseTool||kind==OnlineCommandKind.Plant||kind==OnlineCommandKind.UsePocketItem;
        }
    }
    bool OnlineBusy=>session.Online!.Pending!=null&&session.Online.Pending.Kind!=OnlineCommandKind.Snapshot;
    void OnlineList(int mode,string title,string detail,int rows)
    {onlineMode=mode;onlineTitle=title;onlineDetail=detail;onlineRows=rows;onlineSelected=0;screen="online-list";onlineStatus="";}
    void OnlineNotice(string text){OnlineList(0,"Online",text,1);onlineLabels[0]="Continue";}
    bool OnlineSend(OnlineCommand command)
    {if(!session.Online!.Send(command)){onlineStatus="A moment, please…";return false;}onlineStatus="Waiting for confirmation…";return true;}
    private OnlineServiceStatus? townHealth;
    internal void OnlineFrame(ControllerState pad)
    {
        var visit=session.Online;
        if(visit==null){
            // Online visits own the network. Only a loaded local town needs
            // an anonymous health check, even while the clock is hidden.
            if(resourcesReady&&modelSceneReady&&!ExitToTitle&&!session.Flight.Active){
                long now=Clock.Timestamp;
                townHealth??=OnlineServiceStatus.ForTown(OnlinePairing.StatusOrigin(),now);
                townHealth.Update(now);
                if(townHealth.DiagnosticResult.Length!=0&&screen=="world"&&physicalDraft==null){
                    if(DebugMenuSettings.Visible)Say("Debug",townHealth.DiagnosticResult);
                    townHealth.DiagnosticResult="";
                }
            }
            return;
        }
        // The short takeoff owns the local pose until the session unwinds.
        // A final position correction must not pull the player out of the cabin.
        if(session.Flight.Active||ExitToTitle)return;
        visit.Tick(default);
        facingYaw=state.Facing;
        PlayerMovement.Target((float)Math.Sin(facingYaw),(float)Math.Cos(facingYaw),out faceX,out faceZ);
        if(!visit.Reviewing&&screen=="online-wait")screen=onlinePausedScreen;
        if(visit.ReplySerial!=onlineReply){onlineReply=visit.ReplySerial;OnlineReply(visit);}
        RestoreModeration();
        if(visit.Reviewing&&screen!="online-wait"){onlinePausedScreen=screen;screen="online-wait";}
    }
    void OnlineReply(OnlinePlayVisit visit)
    {
        var kind=visit.RepliedKind;if(kind==OnlineCommandKind.Snapshot||kind==OnlineCommandKind.Replay||kind==OnlineCommandKind.ToolStatus)return;
        bool ok=visit.Status>=200&&visit.Status<300;
        if (kind == OnlineCommandKind.Inventory)
        {
            saveStatus = ok && visit.Revision >= visit.State.InventoryRevision
                ? "Progress saved online."
                : "Couldn't verify your online save. Try again.";
            return;
        }
        if(!ok&&(visit.Error=="shop-changed"||visit.Error=="visitor-inventory-changed"||visit.Error=="placement-changed"||visit.Error=="guest-placement-not-found"||visit.Error=="tool-target-changed"))visit.State.ExpectSnapshot();
        string failure=visit.Error=="visitor-pockets-full"||visit.Error=="job-capacity-required"?"Make a free pocket, then try again.":
            visit.Error=="shop-changed"?"The display changed. Please check it again.":visit.Error=="resident-out-of-reach"||visit.Error=="start-resident-conversation"?"Speak to that resident nearby first.":
            visit.Error=="chat-too-fast"?"Please wait a moment before sending another message.":visit.Error=="town-in-review"?"The owner is reviewing the town. Please wait.":visit.Error=="placement-occupied-by-player"?"Choose a spot clear of players.":"That action could not be confirmed. Check the town and try again.";
        if(kind is OnlineCommandKind.EquipTool or OnlineCommandKind.UseTool or OnlineCommandKind.Plant or OnlineCommandKind.UsePocketItem)
        {OnlineToolReply(visit,ok,failure);return;}
        if(kind==OnlineCommandKind.Chat)
        {
            if(ok&&pendingSpeech.Length>0)Remember(pendingSpeech);
            pendingSpeech="";
            if(physicalDraft!=null&&chatEntry==null){
                if(ok)physicalDraft=null;
                else physicalDraft.Status=failure;
                return;
            }
            if(ok){visit.ChatDraft="";ReleaseChatEntry();screen="world";}
            else if(chatEntry!=null)chatEntry.Status=failure;return;
        }
        if(kind==OnlineCommandKind.SendMail)
        {
            if(ok){visit.MailDraft="";ReleaseLetterEntry();OnlineNotice("Your letter is queued for the next post round.");}
            else if(letterEntry!=null){letterEntry.Status="Send failed. Your draft is still here. "+failure;screen="online-letter";}
            return;
        }
        if(kind==OnlineCommandKind.Mute||kind==OnlineCommandKind.Report)return;
        if(kind==OnlineCommandKind.EnterRoom&&visit.Error=="resident-out-of-town")
        {ShowOvernightNotice();visit.State.ExpectSnapshot();return;}
        if(!ok&&kind==OnlineCommandKind.Place&&screen=="item"){OnlineToolMessage("Backpack",failure);return;}
        if(!ok){onlineStatus=failure;return;}
        var r=new OnlinePacketReader(visit.Extra,0,visit.ExtraCount);
        if(kind==OnlineCommandKind.Jobs)
        {
            int count=r.Int();if(count<0||count>5)throw new InvalidOperationException("Invalid online job page.");
            for(int i=0;i<count;i++){onlineJobs[i]=OnlineJobRow.Read(r);onlineLabels[i]=JobTitle((JobTemplate)onlineJobs[i]!.Template);}
            for(int i=count;i<5;i++)onlineJobs[i]=null;
            OnlineList(3,"Town jobs","Only requests you can finish on this visit appear here.",count+1);onlineLabels[count]=count==5?"More requests":"Refresh";r.End();return;
        }
        if(kind==OnlineCommandKind.CollectReward)
        {
            int outcome=r.Int();r.Int();r.Int();r.End();
            OnlineNotice(outcome==(int)JobResult.Ok?"Your reward is in your pockets or balance.":"The reward is still owed. Make room and try again.");return;
        }
        if(kind==OnlineCommandKind.AbandonJob){OnlineNotice("The request has ended.");return;}
        if(kind==OnlineCommandKind.AskJob||kind==OnlineCommandKind.AcceptJob||kind==OnlineCommandKind.CompleteJob)
        {
            if(visit.Status==205){string greeting=r.Text(200);r.End();OnlineNotice(greeting);return;}
            if(visit.Status==204||visit.ExtraCount==0){OnlineNotice("No eligible request is available right now. Try another resident.");return;}
            onlineJob=OnlineJobRow.Read(r);r.End();ShowOnlineJob();return;
        }
        if(kind==OnlineCommandKind.EnterRoom)
        {
            room=r.Int();state.X=r.Int()/65536f;state.Z=r.Int()/65536f;r.End();indoorCamera.Reset();screen="world";return;
        }
        onlineStatus="Confirmed.";
        if(kind==OnlineCommandKind.Place||kind==OnlineCommandKind.MovePlacement||kind==OnlineCommandKind.PickupPlacement)screen="world";
    }
    void ShowOnlineJob()
    {
        var job=onlineJob!;string npc=(uint)job.Requester<Town.SavedVillagerCount?state.Town.Residents[job.Requester].Name:"Resident";
        string target=(uint)job.Target<Town.SavedVillagerCount?state.Town.Residents[job.Target].Name:npc;
        string detail=job.Phase==0?npc+" has a request for you.":job.Phase==5?"Your earned reward is waiting. Make room to collect it.":job.Phase>=4?"This request has been handled. Your earnings travel home.":
            job.Template==(int)JobTemplate.FavorLetter?"Send a real letter to "+npc+". Your reply follows the next post round.":job.Template==(int)JobTemplate.FavorFruit?"Bring "+npc+" a "+Catalog.Items[job.Item].Name+" from your pockets.":
            job.Template==(int)JobTemplate.RetrievalBorrowed?job.Phase==2?"Return the borrowed possession to "+npc+".":"Ask "+target+" about the borrowed possession.":"Deliver the bound parcel to "+target+".";
        bool compact=job.Phase>=4||job.Phase>0&&job.Template>=(int)JobTemplate.FavorFruit;
        OnlineList(4,JobTitle((JobTemplate)job.Template),detail,compact?2:3);
        onlineLabels[0]=job.Phase==0?"Accept request":job.Phase==5||job.Phase==4?"Collect owed reward":job.Phase>=6?"Continue":job.Template==(int)JobTemplate.FavorLetter?"Write the resident a letter":"Hand over / ask about item";
        if(compact){onlineLabels[1]="Back";return;}
        onlineLabels[1]=job.Phase==0?"Not now":"Abandon request";onlineLabels[2]="Back";
    }
    void OpenOnlineMenu()
    {OnlineList(1,"Online play","Your accepted purchases and earnings stay yours.",4);onlineLabels[0]="Town jobs";onlineLabels[1]="Write a letter";onlineLabels[2]="People / gate";onlineLabels[3]="Return home";}
    void OpenOnlineSaleItems()
    {
        OnlineList(10,"List an item","Choose an ordinary item to offer for sale.",state.Capacity);
        for(int i=0;i<state.Capacity;i++){onlineValues[i]=i;onlineLabels[i]=state.Pockets[i]==0?"Empty pocket":Catalog.Items[state.Pockets[i]].Name;}
    }
    bool IsOnlineJobResident(int npc) => state.NpcPresent(npc) && !state.NpcVisitor(npc).HasValue;

    void OpenOnlineRecipients()
    {
        onlineRows=0;
        for(int npc=0;npc<Town.SavedVillagerCount;npc++)if(IsOnlineJobResident(npc)){onlineValues[onlineRows]=npc;onlineLabels[onlineRows++]=state.Town.NpcAt(npc).Name;}
        for(int profile=0;profile<GameState.ProfileCount;profile++)if(state.Profiles[profile].Created&&state.OnlineResidents!=null&&!state.OnlineResidents[profile].IsEmpty){onlineValues[onlineRows]=6+profile;onlineLabels[onlineRows++]=state.Profiles[profile].Name;}
        OnlineList(5,"Write a letter","Residents of the visited town. Letters cannot carry presents.",onlineRows);
    }
    void OpenOnlineLetter()
    {
        var visit=session.Online!;letterEntry=new ChatEntry(JobRulesV1.LetterMaximumScalars,true);letterEntry.RestoreDraft(visit.MailDraft);
        letterDraft=letterEntry.Text;RefreshLetterPreview();screen="online-letter";
    }
    void OpenOnlineShop(int fixture)
    {
        onlineShopFixture=fixture;onlineShopSource=fixture==ShopLayout.Cabinet?(int)ShopSource.Cabinet:fixture<TownShop.DisplayCount?(int)ShopSource.Display:(int)ShopSource.Consignment;
        if(onlineShopSource==(int)ShopSource.Cabinet)
        {
            OnlineList(6,"Essentials cabinet","Always in stock.",TownShop.CabinetCount);
            for(int i=0;i<onlineRows;i++){int item=TownShop.CabinetItem(i);onlineValues[i]=i;onlineLabels[i]=Catalog.Items[item].Name+" · "+UiFont.Money(Catalog.Items[item].Buy);}
            return;
        }
        int slot=onlineShopSource==(int)ShopSource.Display?fixture:fixture-TownShop.DisplayCount;
        int id=state.Town.Shop.Item(state,(ShopSource)onlineShopSource,slot);bool own=session.Online!.Owner&&onlineShopSource==(int)ShopSource.Consignment&&state.Town.Shop.SaleOwners[slot]==session.Online.Profile;
        onlineValues[0]=slot;OnlineList(7,id==0?"Empty display":Catalog.Items[id].Name,id==0?"Only the town's residents may stock this display.":"Price: "+UiFont.Money(state.Town.Shop.Price(state,(ShopSource)onlineShopSource,slot)),id==0?1:own?2:1);
        onlineLabels[0]=id==0?session.Online.Owner?"List from my pockets":"Back":own?"Change price":"Buy";onlineLabels[1]="Retrieve listing";
    }
    bool OnlineHelicopterInReach()
    {
        return session.Online is { Owner: false } && room == 0 && resourcesReady && terrain.Ready &&
            state.Town.Helipad.ArrivalLaneContains((int)state.X, (int)state.Z) &&
            state.Town.Helipad.AtGate((int)state.X, (int)state.Z);
    }

    private string pendingSpeech="";
    private void SendOnlineChat(ChatEntry entry)
    {
        if(entry.Text.Length==0){entry.Status="Write a message first.";return;}
        int emote=ReactionIndex(entry.Text);
        string body=entry.Text;
        if(emote>=0){
            React(emote);
            if(body.Length==commands[emote].Length){
                session.Online!.ChatDraft="";physicalDraft=null;ReleaseChatEntry();screen="world";return;
            }
            body=body.Substring(commands[emote].Length+1);
        }
        if(DebugMenuSettings.Visible&&body.Trim().StartsWith("/")){
            entry.Status="Use debug commands in your local town.";return;
        }
        if(!OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Chat,Text=body}))
            entry.Status="A moment, please.";
        else pendingSpeech=entry.Text;
    }

    void OnlineInput(ControllerState p)
    {
        var visit=session.Online!;
        RestoreModeration();
        if(visit.Recovering)return;
        if(visit.Reviewing){if(p.A.WasPressed)visit.ReturnRequested=true;return;}
        if(OnlineBusy)return;
        if(screen=="quick-chat"){QuickInput(p,true);return;}
        if(screen==ChatEntry.Screen)
        {
            if(p.Y.WasPressed){QuickOpen(0);return;}
            if(p.B.WasPressed||KeyPressed(76)){visit.ChatDraft=chatEntry!.Text;ReleaseChatEntry();screen="world";return;}
            if(p.Start.WasPressed){SendOnlineChat(chatEntry!);return;}
            KeyboardInput(chatEntry!,ChatEntry.Screen,p);visit.ChatDraft=chatEntry!.Text;
            if(KeyPressed(97))SendOnlineChat(chatEntry);return;
        }
        if(screen=="online-letter")
        {
            if(p.B.WasPressed||KeyPressed(76)){visit.MailDraft=letterEntry!.Text;ReleaseLetterEntry();screen="world";return;}
            if(p.Start.WasPressed||ControlEnter())
            {
                if(!JobLetterGrader.TryGrade(letterEntry!.Text,false,out _)){letterEntry.Status="Check the length and text before sending.";return;}
                OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.SendMail,Entity=visit.MailRecipient,A=visit.MailPaper,B=-1,Text=letterEntry.Text});return;
            }
            KeyboardInput(letterEntry!,"online-letter",p);visit.MailDraft=letterEntry!.Text;letterDraft=letterEntry.Text;RefreshLetterPreview();return;
        }
        if(screen=="map"){if(p.B.WasPressed||p.Y.WasPressed)screen="world";return;}
        int direction=menuNavigation.Read(screen,onlineMode,p.Stick.X,p.Stick.Y,(int)p.PressedButtons,Clock.Timestamp,screen!="world");
        if(screen=="save-quit"){SaveQuitInput(p,direction);return;}
        if (SettingsOpen)
        {
            if (p.B.WasPressed) { screen = "world"; return; }
            if (direction == MenuNavigation.Up || direction == MenuNavigation.Down) selected = 1 - selected;
            if (Press(p)) SettingsAction();
            return;
        }
        if(screen=="menu"||screen=="item"){OnlineBackpackInput(visit,p,direction);return;}
        if(screen=="dialogue")
        {if(p.A.WasPressed||p.B.WasPressed){dialogueVoice.Stop();ClearChatPresentation();screen="world";}return;}
        if(screen=="online-price")
        {
            if(p.B.WasPressed){screen="world";return;}
            if(direction==MenuNavigation.Left)onlineDigit=Math.Min(4,onlineDigit+1);if(direction==MenuNavigation.Right)onlineDigit=Math.Max(0,onlineDigit-1);
            int step=1;for(int i=0;i<onlineDigit;i++)step*=10;
            if(direction==MenuNavigation.Up||direction==MenuNavigation.Down)onlinePrice=Math.Clamp(onlinePrice+(direction==MenuNavigation.Up?step:-step),1,99999);
            if(p.A.WasPressed)OnlineSend(new OnlineCommand{Kind=onlineReprice?OnlineCommandKind.Reprice:OnlineCommandKind.List,Revision=state.Town.Shop.Revision,A=(int)ShopSource.Consignment,B=onlineShopFixture-TownShop.DisplayCount,C=onlinePocket,D=onlinePrice});return;
        }
        if(screen=="online-list")
        {
            if(p.B.WasPressed){if(onlineMode>=PeopleMenu)ModerationBack();else screen="world";return;}
            if(onlineRows>0&&(onlineMode<PeopleMenu||Moderation.Operation==null)){if(direction==MenuNavigation.Up)onlineSelected=(onlineSelected+onlineRows-1)%onlineRows;if(direction==MenuNavigation.Down)onlineSelected=(onlineSelected+1)%onlineRows;}
            if(onlineMode>=PeopleMenu)SaveModerationPanel();
            if(!p.A.WasPressed||onlineRows==0)return;
            int choice=onlineSelected;
            if(onlineMode==0){screen="world";return;}
            if(onlineMode==1)
            {
                if(choice==0){onlinePage=0;OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Jobs});}
                else if(choice==1){visit.MailPaper=PocketMenu.WritingPaper(state,-1);if(visit.MailPaper<0)OnlineNotice("You need writing paper. The shop cabinet sells it.");else OpenOnlineRecipients();}
                else if(choice==2)OpenPeople();
                else if(choice==3)visit.ReturnRequested=true;else screen="world";return;
            }
            if(onlineMode==3)
            {
                if(choice<5&&onlineJobs[choice]!=null){onlineJob=onlineJobs[choice];ShowOnlineJob();}
                else{onlinePage=choice==5?onlinePage+5:0;OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Jobs,A=onlinePage});}return;
            }
            if(onlineMode==4)
            {
                var job=onlineJob!;
                if(choice==2||job.Phase>=6||choice==1&&(job.Phase==0||job.Phase>=4||job.Template>=(int)JobTemplate.FavorFruit)){screen="world";return;}
                if(choice==0&&job.Phase>0&&job.Phase<4&&job.Template==(int)JobTemplate.FavorLetter)
                {
                    visit.MailPaper=PocketMenu.WritingPaper(state,-1);
                    if(visit.MailPaper<0){OnlineNotice("You need writing paper. The shop cabinet sells it.");return;}
                    var recipient=state.Town.Jobs.Npc(job.Requester);visit.MailRecipient=new OnlineId(recipient.Town,recipient.Serial);
                    visit.MailRecipientName=state.Town.Residents[job.Requester].Name;OpenOnlineLetter();return;
                }
                var kind=choice==1?OnlineCommandKind.AbandonJob:job.Phase==0?OnlineCommandKind.AcceptJob:job.Phase>=4?OnlineCommandKind.CollectReward:OnlineCommandKind.CompleteJob;
                int pocket=job.Template==(int)JobTemplate.FavorFruit?state.Find(job.Item):job.Pocket;
                OnlineSend(new OnlineCommand{Kind=kind,Entity=job.Id,Revision=job.Version,A=onlineNpc,B=pocket});return;
            }
            if(onlineMode==5)
            {
                int row=onlineValues[choice];var id=row<6?state.Town.Jobs.Npc(row):state.OnlineResidents![row-6];
                visit.MailRecipient=new OnlineId(id.Town,id.Serial);visit.MailRecipientName=onlineLabels[choice];OpenOnlineLetter();return;
            }
            if(onlineMode==6){OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.Buy,Revision=state.Town.Shop.Revision,A=(int)ShopSource.Cabinet,B=onlineValues[choice]});return;}
            if(onlineMode==7)
            {
                int slot=onlineShopSource==(int)ShopSource.Display?onlineShopFixture:onlineShopFixture-TownShop.DisplayCount;
                int item=state.Town.Shop.Item(state,(ShopSource)onlineShopSource,slot);
                bool own=visit.Owner&&onlineShopSource==(int)ShopSource.Consignment&&state.Town.Shop.SaleOwners[slot]==visit.Profile;
                if(item==0)
                {
                    if(!visit.Owner){screen="world";return;}
                    OpenOnlineSaleItems();return;
                }
                if(own&&choice==0){onlinePrice=state.Town.Shop.SalePrices[slot];onlineReprice=true;screen="online-price";return;}
                OnlineSend(new OnlineCommand{Kind=own?OnlineCommandKind.CancelListing:OnlineCommandKind.Buy,Revision=state.Town.Shop.Revision,A=onlineShopSource,B=slot});return;
            }
            if(onlineMode==9)
            {
                int index=-1;for(int i=0;i<visit.State.PlacementCount;i++)if(visit.State.Placements[i].Same(onlinePlacementId)){index=i;break;}
                if(index<0){OnlineNotice("That placement has been reviewed or retrieved.");return;}
                var id=visit.State.Placements[index];int version=visit.State.PlacementVersions[index],baseCount=state.Town.PlacedCount-visit.State.PlacementCount;
                if(choice==3){screen="world";return;}
                var current=state.Town.Placed[baseCount+index];
                int x=current.X,z=current.Z;
                if(choice==0)Furniture.Ahead(state,current.Item,current.Rotation,faceX,faceZ,out x,out z);
                OnlineSend(new OnlineCommand{Kind=choice==2?OnlineCommandKind.PickupPlacement:OnlineCommandKind.MovePlacement,Entity=id,Revision=visit.State.InventoryRevision,A=version,
                    C=x,D=z,E=choice==1?(current.Rotation+1)%4:current.Rotation,F=room});return;
            }
            if(onlineMode==10)
            {
                onlinePocket=onlineValues[choice];int item=state.Pockets[onlinePocket];if(!TownShop.Sellable(item)){onlineStatus="Choose an ordinary sale item.";return;}
                onlinePrice=Math.Max(1,Catalog.Items[item].Buy);onlineReprice=false;screen="online-price";return;
            }
            if(onlineMode==11){if(choice<3)visit.ControlRequested=choice+1;else screen="world";return;}
            if(onlineMode>=PeopleMenu){ChooseModeration(choice);SaveModerationPanel();}
            return;
        }
        if(screen!="world"){screen="world";return;}
        if(p.Start.WasPressed){OpenSettings();return;}
        if(p.Z.WasPressed){OpenOnlineMenu();return;}
        if(PhysicalChatInput(true))return;
        if(p.R.WasPressed){OpenChat();chatEntry!.RestoreDraft(visit.ChatDraft);return;}
        if(p.X.WasPressed){menuTab=0;selected=0;screen="menu";visit.RefreshTools();return;}
        if(p.Y.WasPressed){screen="map";return;}
        int first=state.Town.PlacedCount-visit.State.PlacementCount;
        if(p.B.WasPressed){
            for(int i=0;i<visit.State.PlacementCount;i++){
                var placed=state.Town.Placed[first+i];
                if(placed.Room!=room||!visit.State.PlacementOwners[i].Same(visit.Self)||
                   !Furniture.Covers(placed,(int)state.X+faceX,(int)state.Z+faceZ))continue;
                OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.PickupPlacement,Entity=visit.State.Placements[i],
                    Revision=visit.State.InventoryRevision,A=visit.State.PlacementVersions[i],F=room});
                return;
            }
        }
        if(!p.A.WasPressed||TryOpenPostcardPinboard())return;
        if (OnlineHelicopterInReach())
        {
            if (HelipadSite.TryArrival(state, out float x, out float z))
                StartHelipadFlight(x, z, leaveView: true);
            else OnlineNotice("Clear the grass in front of the helipad before boarding.");
            return;
        }
        if(TownShop.IsShop(room)){
            if(ShopLayout.Stairs(state,room,state.X,state.Z,out _,out _,out _)){
                OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.EnterRoom,A=7});return;
            }
            // Hosted purchases stay on the server-authorized catalogue path.
            if(TalkingToShopkeeper){indoorCamera.BeginShopConversation(state);OpenOnlineShop(ShopLayout.Cabinet);return;}
            int fixture=ShopLayout.NearStock(state,state.X,state.Z);
            if(fixture>=0){OpenOnlineShop(fixture);return;}
        }
        int door=villagers.Doors.Nearby(state,0,facingYaw);
        if(door>=0){if(!TryReadOvernightNotice(door))OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.EnterRoom,A=door});return;}
        for(int i=0;i<visit.State.PlacementCount;i++)
        {
            var placed=state.Town.Placed[first+i];if(placed.Room!=room||!visit.State.PlacementOwners[i].Same(visit.Self))continue;
            if(Furniture.DistanceSquared(placed.Item,placed.Rotation,placed.X,placed.Z,state.X,state.Z)>2.25f)continue;
            onlinePlacementId=visit.State.Placements[i];OnlineList(9,Catalog.Items[placed.Item].Name,"Your pending placement.",4);onlineLabels[0]="Move ahead";onlineLabels[1]="Rotate";onlineLabels[2]="Retrieve";onlineLabels[3]="Back";return;
        }
        onlineNpc=-1;float near=6.25f;
        for(int npc=0;npc<Town.SavedVillagerCount;npc++)
        {if(!IsOnlineJobResident(npc))continue;var resident=state.Town.NpcAt(npc);if(resident.Space!=room)continue;float dx=resident.PosX-state.X,dz=resident.PosZ-state.Z,distance=dx*dx+dz*dz;if(distance<near){near=distance;onlineNpc=npc;}}
        if(onlineNpc>=0)
        {
            var identity=state.Town.Jobs.Npc(onlineNpc);
            OnlineSend(new OnlineCommand{Kind=OnlineCommandKind.AskJob,A=onlineNpc,Entity=new OnlineId(identity.Town,identity.Serial)});
            return;
        }
        TryOnlineTool(visit);
    }
    void OnlineStep(ControllerState pad)
    {
        if(resourcesReady)RefreshResidencyDemand(Clock.Timestamp);
        OnlineMovementInput onlineMovement=new OnlineMovementInput(0,0,false,SocialCue);
        var visit=session.Online!;
        moveClip=-1;tick++;
        if(tick%30==0||!weatherClockStarted){ReadWeatherClock();UpdateWeather();}
        if(!resourcesReady||room==0&&!terrain.Ready)return;
        if(screen=="world"&&!visit.Reviewing&&!visit.Recovering)
        {
            float x=pad.Stick.X,y=pad.Stick.Y;
            if(x*x+y*y<PlayerMovement.DeadZone*PlayerMovement.DeadZone){int held=(int)pad.HeldButtons;x=((held&2)!=0?1:0)-((held&1)!=0?1:0);y=((held&8)!=0?1:0)-((held&4)!=0?1:0);}
            if(room!=0){indoorCamera.Configure(BuildingWorld.Definition(state,BuildingWorld.Building(room)));indoorCamera.Tick(pad.CStick.X,pad.L.WasPressed);indoorCamera.Movement(x,y,out x,out y);}
            onlineMovement=new OnlineMovementInput((sbyte)Math.Clamp((int)(x*127),-127,127),(sbyte)Math.Clamp((int)(-y*127),-127,127),pad.B.IsHeld,SocialCue);
        }
        float beforeX=state.X,beforeZ=state.Z;
        // Continue against the last loaded town during a background refresh.
        if(visit.Connected&&!visit.Reviewing&&!visit.Recovering&&
            visit.State.Movement.Predict(state,onlineMovement))
        {
            facingYaw=state.Facing;
            PlayerMovement.Target(onlineMovement.X,onlineMovement.Z,out faceX,out faceZ);
            moveClip=onlineMovement.Run?1:0;
            RecordFallFootstep(beforeX,beforeZ);
        }
        state.Facing=facingYaw;cachedPlayerHeight=PlayerHeight();if(room==0)RenderView.Prepare(state.X,state.Z,cachedPlayerHeight);
        StepActorAnimation(0,state.Species,moveClip);
        StepOnlineNpcAnimations(Clock.Timestamp);
        StepShopkeeper();
        if(state.Town.Traffic.Snow!=null)state.Town.Traffic.Snow.TickSnowfall(weather.Snowing(0));
    }
    void DrawOnlineShop(Color32 ink)
    {
        bool price=screen=="online-price";
        DrawShopFrame(price?"Choose a price":onlineTitle,ink);
        if(price){
            Strong(UiFont.Money(onlinePrice),ShopTextLeft,150,ink,1.8f);
            ShopText("Left / right   Digit\nUp / down   Amount",ShopTextLeft,220,ink,1.05f);
        }else{
            ShopText(onlineShopDetail.Get(onlineDetail),ShopTextLeft,114,ink,1);
            int first=onlineSelected/4*4;
            for(int i=first;i<first+4&&i<onlineRows;i++)
                DrawShopRow(onlineLabels[i]??"",i==onlineSelected,169+(i-first)*33,ink);
        }
        if(onlineStatus.Length>0)ShopText(onlineShopStatus.Get(onlineStatus),ShopTextLeft,310,ink,.95f);
        DrawShopFooter(ink,"back",price?"confirm":"choose");
    }
    bool DrawOnlineUi(Color32 ink)
    {
        var visit=session.Online;if(visit==null)return false;
        if(screen=="save-quit"||SettingsOpen)return false;
        if(screen=="menu"||screen=="item"){DrawBackpack();return true;}
        if(screen=="dialogue"){SpeechBubble();return true;}
        if(screen==ChatEntry.Screen){DrawChat(ink);return true;}
        if(screen=="online-letter")
        {var entry=letterEntry!;DrawTextEntry(entry,"Letter to "+visit.MailRecipientName,"Residents of this town · no presents",letterPreview,"What would you like to write?",entry.Status.Length==0?"Your draft stays here if sending fails.":entry.Status,entry.Status.Length>0,ink);return true;}
        if(screen=="map"){DrawMap();return true;}
        if(screen=="online-wait")
        {
            Panel(44,24,552,432);Heading("A moment, please",74,48,ink,1.1f);Text("Owner review in progress",76,99,ink,1);
            Text("The owner is reviewing changes to the town.\nYour visit will resume when review ends.\nYour purchases and earnings are safe.",76,160,ink,1.15f);Text("A: return home",76,410,ink,1);return true;
        }
        if(screen=="online-price"||screen=="online-list"&&(onlineMode==6||onlineMode==7||onlineMode==10))
        {DrawOnlineShop(ink);return true;}
        if(screen=="online-list")
        {
            if(onlineMode>=PeopleMenu){DrawModeration(ink);return true;}
            Panel(44,24,552,432);Heading(onlineTitle,74,48,ink,1.05f);Text(onlineDescription.Get(onlineDetail),76,105,ink,1);
            int first=onlineSelected/4*4;
            for(int row=0;row<4&&first+row<onlineRows;row++)
            {int i=first+row;if(i==onlineSelected)Rounded(64,204+row*46,512,40,16,new Color32(221,231,188));Text(onlineLabels[i]??"",84,212+row*46,ink,1.15f);}
            if(onlineStatus.Length>0)Text(onlineStatusText.Get(onlineStatus),76,395,ink,.88f);Text("A: choose   B: back",76,429,ink,.95f);return true;
        }
        if(screen=="world")
        {
            int first=visit.State.ChatCount,shown=0;
            while(first>0&&shown<3){first--;if(!visit.IsMuted(visit.State.ChatAt(first).Sender))shown++;}
            int y=60,at=0;
            for(int i=first;i<visit.State.ChatCount;i++)
            {
                var line=visit.State.ChatAt(i);if(visit.IsMuted(line.Sender))continue;var wrapped=onlineChatText[at];
                if(onlineChatBodies[at]!=line.Text||onlineChatSpeakers[at]!=line.Name)
                {onlineChatBodies[at]=line.Text;onlineChatSpeakers[at]=line.Name;wrapped.Set(line.Name+": "+line.Text);}
                int lines=Math.Min(3,wrapped.Lines);
                Rounded(19,y-2,574,lines*22+3,11,new Color32(255,245,221));
                Text(wrapped.Window(0,lines),25,y,ink,.85f);y+=lines*22+4;at++;
            }
            Text("R: chat   X: pockets   Z: online",25,443,ink,.85f);return true;
        }
        return true;
    }
}
#endif
