using System;
using System.IO;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Storage;
using Dolphin.Timing;

// Read the shared save before constructing any game renderer or town assets.
internal sealed partial class TownSession
{
    internal GameState State {get;private set;}
    internal OnboardingDraft? Draft {get;private set;}
    internal bool PreviewStarted {get;set;}
    internal string OnboardingSaveError {get;private set;}="";
    internal bool Loaded {get;private set;}
    internal OnlineDeviceLink? OnlineCredentials {get;set;}
    internal bool OnlineRecoveryRequired {get;private set;}
    internal bool AuditRecoveryRequired {get;private set;}
    internal int OnlineDeletionProfile=-1;
#if ANIMALTOWN_ONLINE_PLAY
    internal OnlinePlayVisit? Online {get;set;}
    internal bool PostcardsRequested;
    internal ActorLocation PostcardPosition;
    internal HelipadDeparture? PostcardDeparture;
    GameState? onlineHome;
    internal static TownSession Review(GameState projection)
    {if(!projection.IsOnlineProjection)throw new InvalidOperationException("Expected a public review scene.");return new TownSession(projection,true,false,"Town review");}
    internal void ShowOnlineWorld(GameState projection)
    {
        if(!projection.IsOnlineProjection)throw new InvalidOperationException("Expected a public online world.");
        if(!State.IsOnlineProjection)onlineHome=State;
        State=projection;
    }
    internal void RestoreOnlineHome(GameState home)
    {
        // Early setup can fail before a saved home has an online identity.
        // Keeping that exact private object grants no replacement authority.
        if(home==State&&!home.IsOnlineProjection&&!home.Visiting){onlineHome=null;return;}
        var expected=State.IsOnlineProjection?onlineHome:State;
        if(expected==null||expected.IsOnlineProjection||expected.Visiting||home.IsOnlineProjection||home.Visiting||
            expected.Town.Jobs.TownId==0||home.Town.Jobs.TownId!=expected.Town.Jobs.TownId||
            home.Town.Seed!=expected.Town.Seed||home.ActiveProfile!=expected.ActiveProfile)
            throw new InvalidOperationException("The selected online home changed.");
        // A public destination is temporary. Verified publication/reload may
        // replace this home snapshot without performing a two-card town entry.
        onlineHome=null;State=home;Loaded=true;Status="Trip saved.";
    }
#endif
    internal readonly bool Damaged;
    internal string Status {get;private set;}
    private int travelAction,travelProfile,travelFrom,travelTo;private long travelAt;
    internal string TravelError {get;private set;}="";
    internal void QueueTravel(int action,int profile,int from,int to,long now)
    {travelAction=action;travelProfile=profile;travelFrom=from;travelTo=to;travelAt=now;}
    private TownSession(GameState state,bool loaded,bool damaged,string status){State=state;Loaded=loaded;Damaged=damaged;Status=status;}
    internal void RefreshVisitors(long now)
    {
        if(Draft!=null||State.IsOnlineProjection)return;
        State.LoadNpcVisits(now);
    }
    internal void AdoptTravel(GameState state)
    {
        if(state.Town.Jobs.TownId!=State.Town.Jobs.TownId){
            state.Town.Traffic.ResetSnowForTownEntry();
            OnlineCredentials=null;
        }
#if ANIMALTOWN_ONLINE_PLAY
        onlineHome=null;
#endif
        State=state;Loaded=true;Status="Trip saved.";
    }
    internal void SelectProfile(int profile)
    {
        if(State.ProfileLocked(profile))throw new InvalidOperationException("This villager is away.");
        if(!State.Profiles[profile].Created||!State.HomePlaced(profile)){
            Draft=new OnboardingDraft(State,profile,Loaded);State=Draft.State;
        }else State.SelectProfile(profile);
    }
    internal void DiscardDraft()
    {
        if(Draft==null)return;
        State=Draft.Restore();Draft.Dispose();Draft=null;
    }
    internal static ulong NewTownId(GameState state)
    {
        ulong nonce=unchecked((ulong)Clock.Timestamp^((ulong)(uint)state.Town.Seed<<32)^0x9e3779b97f4a7c15UL);
        nonce=unchecked((nonce^(nonce>>30))*0xbf58476d1ce4e5b9UL);nonce=unchecked((nonce^(nonce>>27))*0x94d049bb133111ebUL);nonce^=nonce>>31;
        return nonce==0?1:nonce;
    }
    internal bool SaveOnboarding()
    {
        if(Draft==null)return false;
        if(!SaveCards.Enabled){
            Draft.BeginWithoutSaving();State=Draft.State;Draft.Dispose();Draft=null;
            Status="Playing without saving";DebugOverlay.WriteLine("ANIMALTOWN ONBOARDING TEMPORARY");return true;
        }
        if(Damaged){OnboardingSaveError="Incomplete save preserved. Back up the card before recovery.";return false;}
        OnboardingSaveError="";string phase="mount";
        try{
            using var card=SaveCards.Mount();
            phase="artwork";
            var store=new CardSaveStorage(card,File.ReadAllBytes(AnimalTown.ContentPaths.Asset("savebanner.rgb5a3")),File.ReadAllBytes(AnimalTown.ContentPaths.Asset("saveicon.rgb5a3")),SaveCards.Device);
            phase="directory";
            bool files=false;var names=store.Names();
            for(int i=0;i<names.Length;i++)if(SplitSaveCodec.IsFile(names[i]))files=true;
            if(TownDataDeletion.Pending(names)){OnboardingSaveError="Finish town deletion in title Options first.";return false;}
            phase="save set";
            // The very first save can be opened from Link town before gameplay
            // ever runs. Capture the identity and binding in the retry snapshot too.
            if(!Loaded){
                var candidate=Draft.State;
                if(!candidate.Town.Jobs.Initialized)candidate.EnsureJobIdentities(NewTownId(candidate));
                store.PrepareTownBinding(candidate.Town);
                if(candidate.Town.CardContainerId!=card.ReadContainerSerial())
                    throw new InvalidOperationException("The town on this card has changed. Return to the title and reload.");
            }
            Draft.Commit(new SaveRepository(store),files,names);State=Draft.State;Draft.Dispose();Draft=null;Loaded=true;
            try{store.UpdateVillagerFiles(State);}
            catch(Exception error){DebugOverlay.WriteLine("VILLAGER CARD MIGRATION: "+error.Message);}
            store.MigrateSettings();
            Status="Progress saved.";return true;
        }catch(Exception error){
            string detail=error.Message??"Native save error (no message)";
            DebugOverlay.WriteLine("ONBOARDING SAVE ERROR: "+phase+" (code "+NativeCalendar.CardError()+", mount "+NativeCalendar.CardMountError()+", recovery "+NativeCalendar.CardRecoveryError()+"): "+detail);
            OnboardingSaveError=error.Message!=null&&(error.Message.StartsWith("The town on this card")||error.Message.StartsWith("This card already"))?
                "Card changed. Return to the title and reload your town.":
                CardSaveError.Describe(phase,NativeCalendar.CardError(),NativeCalendar.CardMountError(),NativeCalendar.CardRecoveryError(),detail,SaveCards.Slot);
            // A successful commit remains successful if closing the card fails.
            // Never leave a review screen holding an already released draft.
            return Draft==null;
        }
    }
    internal bool DeleteProfile(int profile)
    {
        if(!SaveCards.Enabled||!Loaded||Damaged||!State.Profiles[profile].Created)return false;
        try{
            using var card=SaveCards.Mount();
            var storage=new CardSaveStorage(card,File.ReadAllBytes(AnimalTown.ContentPaths.Asset("savebanner.rgb5a3")),File.ReadAllBytes(AnimalTown.ContentPaths.Asset("saveicon.rgb5a3")),SaveCards.Device);
            bool linked=State.HostedCommerceLocked||OnlineTravelCard.ReadMounted(card)!=null;
            State=new SaveRepository(storage).DeleteProfile(State,profile,reconcileOnline:linked);State.HostedCommerceLocked=linked;
            try{storage.Delete(AnimalTown.Online.TravelPostcards.RecordName(profile));storage.UpdateVillagerFiles(State);}
            catch(Exception error){DebugOverlay.WriteLine("VILLAGER CARD CLEANUP: "+error.Message);}
            return true;
        }catch(Exception){return false;}
    }
#if ANIMALTOWN_TMEM_BENCHMARK
    internal static TownSession Benchmark()
    {
        var state=new GameState(TmemBenchmark.Seed);
        state.Profiles[0].Created=true;
        float x=state.X,z=state.Z;
        WaterInspection.Focus(state,3); // bridge view; retain the normal player if the view is blocked
        if(!state.CanWalk(state.X,state.Z,0)){state.X=x;state.Z=z;}
        return new TownSession(state,false,false,"Benchmark (no saving)");
    }
#endif
    internal static TownSession Load()=>Load(null)!;
    internal static TownSession? Load(StartupTown? expected)
    {
        GameState? state=null;bool damaged=false,pendingOnline=false,pendingAudit=false;string status=SaveCards.Enabled?"New town - no valid save":"Playing without saving";
        if(SaveCards.Enabled)try{
            using var card=SaveCards.Mount();
            DebugOverlay.WriteLine("ANIMALTOWN TOWN LOAD CARD MOUNTED");
            var store=new CardSaveStorage(card,new byte[0],new byte[0],SaveCards.Device,initializeArchive:expected==null);
            DebugOverlay.WriteLine("ANIMALTOWN TOWN LOAD ARCHIVE READY");
            var names=store.Names();bool existing=false,pending=false;
            DebugOverlay.WriteLine("ANIMALTOWN TOWN LOAD DIRECTORY READY");
            for(int i=0;i<names.Length;i++){
                if(SplitSaveCodec.IsFile(names[i]))existing=true;
                if(names[i]==TownDataDeletion.Marker)pending=true;
                if(names[i]==TownDataDeletion.AuditMarker)pendingAudit=true;
            }
            pendingOnline=pendingAudit;
            if(pending){damaged=true;status="Finish town deletion in title Options.";}
            else{
                state=new SaveRepository(store).Load();
                DebugOverlay.WriteLine("ANIMALTOWN TOWN LOAD RECORDS READY");
                if(expected!=null){
                    if(state==null||!expected.Matches(SaveCards.Device,card.ReadContainerSerial(),state))return StartupCardChanged();
                    DebugOverlay.WriteLine("ANIMALTOWN STARTUP TOWN LOADED "+expected.Name+" "+SaveCards.Slot);
                }
                if(state!=null)
                {
                    status="Manual saves only.";
                    try
                    {
                        var recovery=OnlineTravelCard.ReadMounted(card);
                        DebugOverlay.WriteLine("ANIMALTOWN TOWN LOAD JOURNAL READY");
                        state.HostedCommerceLocked=recovery!=null||pendingAudit;
                        foreach(var entry in card.GetEntries())if(TownDataDeletion.IsCredentialFile(entry.Name)){state.HostedCommerceLocked=true;break;}
                        pendingOnline=pendingAudit||recovery!=null&&recovery.Record.Phase!=AnimalTown.Online.OnlineTravelPhase.Ready;
                    }
                    catch(Exception){pendingOnline=true;status="Keep this card. Its online recovery record could not be verified.";}
                }
                else if(existing){damaged=true;status="No complete save set. Backup card before recovery.";}
            }
        }catch(Exception error){DebugOverlay.WriteLine("TOWN LOAD ERROR: "+error.Message);damaged=true;status="Could not read "+SaveCards.Slot+". Return to title to recheck.";}
        if(expected!=null&&(damaged||state==null))return StartupCardChanged();
        bool loaded=state!=null;
        if(state==null){long now=Clock.Timestamp;int date=NativeCalendar.Read();state=new GameState(unchecked((int)(now^(now>>32)^date*7919L)));state.Profiles[0].Created=false;}
        return new TownSession(state,loaded,damaged,status){OnlineRecoveryRequired=pendingOnline,AuditRecoveryRequired=pendingAudit};
    }
    private static TownSession? StartupCardChanged()
    {
        TownDataStorage.Status="Memory card changed. Choose Start to check again.";
        DebugOverlay.WriteLine("ANIMALTOWN SAVE CARD CHANGED");
        return null;
    }
}
