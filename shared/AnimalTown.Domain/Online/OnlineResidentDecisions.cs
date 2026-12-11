using AnimalTown.Jobs;

namespace AnimalTown.Online;

// Reconcile the saved roster by stable identity. An empty resolved owner means
// pending effects of that deleted identity are discarded, even if its slot was reused.
public sealed class OnlineResidentDecisions
{
    readonly int changes;
    readonly JobIdentity[]? recipients;
    public bool IsAutomatic=>recipients==null;
    private OnlineResidentDecisions(int changes)=>this.changes=changes;
    public static OnlineResidentDecisions Automatic(GameState local,GameState baseline)=>new(Changes(local,baseline));

    // Older clients can still complete a review they started with recipient choices.
    public OnlineResidentDecisions(int approvedChanges,JobIdentity[] recipients):this(approvedChanges)
    {
        if(recipients.Length!=GameState.ProfileCount)throw new ArgumentException("Four recipient identities are required.");
        this.recipients=(JobIdentity[])recipients.Clone();
    }

    public static int Changes(GameState local,GameState baseline)
    {
        int result=0;
        for(int p=0;p<GameState.ProfileCount;p++)if(local.Town.Jobs.Player(p)!=baseline.Town.Jobs.Player(p))result|=1<<p;
        for(int n=0;n<Town.SavedVillagerCount;n++)if(local.Town.Jobs.Npc(n)!=baseline.Town.Jobs.Npc(n))result|=1<<(GameState.ProfileCount+n);
        return result;
    }
    public static bool IsNewProfile(GameState local,GameState baseline,int profile)
        =>(uint)profile<GameState.ProfileCount&&local.Profiles[profile].Created&&
            !local.Town.Jobs.Player(profile).IsEmpty&&baseline.Town.Jobs.FindPlayer(local.Town.Jobs.Player(profile))<0;

    public static bool RemovedProfile(GameState local,GameState baseline,int profile)
        =>(uint)profile<GameState.ProfileCount&&!baseline.Town.Jobs.Player(profile).IsEmpty&&
            local.Town.Jobs.FindPlayer(baseline.Town.Jobs.Player(profile))<0;

    public void Validate(GameState local,GameState baseline,GameState hosted)
    {
        if(changes!=Changes(local,baseline)||Changes(hosted,baseline)!=0)
            throw new InvalidOperationException("The resident review no longer matches these checkpoints.");
        if(recipients!=null)
            for(int p=0;p<GameState.ProfileCount;p++)
                if(!baseline.Town.Jobs.Player(p).IsEmpty)Resolve(local,baseline,baseline.Town.Jobs.Player(p));
    }
    public JobIdentity Resolve(GameState local,GameState baseline,JobIdentity owner)
    {
        int existing=local.Town.Jobs.FindPlayer(owner);
        if((uint)existing<GameState.ProfileCount&&local.Profiles[existing].Created)return owner;
        int previous=baseline.Town.Jobs.FindPlayer(owner);
        if((uint)previous>=GameState.ProfileCount||(changes&(1<<previous))==0)
            throw new InvalidOperationException("This online effect has no reconciled owner.");
        if(recipients==null)return default;
        var recipient=recipients[previous];int target=local.Town.Jobs.FindPlayer(recipient);
        if((uint)target>=GameState.ProfileCount||!local.Profiles[target].Created)
            throw new InvalidOperationException("Choose a surviving resident for the pending online value.");
        return recipient;
    }
}
