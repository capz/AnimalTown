namespace AnimalTown.Jobs;

public enum WorkKind { Order,Cafe,Decorating,Post,Project }
public enum WorkResult { Unavailable,WrongPlace,MissingItem,WalletFull,Finished,Progress,Correct,Incorrect,Paid }

// Daily work is local to this town. Only the completed shift counts carry
// across 06:00. No letter or customer order occupies a parcel or mailbox slot.
public struct WorkProgress
{
    public int Cups,Correct,Route,FirstRecipient,Contribution;
    public bool Decorated,ProjectPaid;
    public int CafeShifts,Designs,Routes;
}

internal sealed class TownWork
{
    internal const int Goal=8,Words=1+GameState.ProfileCount*10;
    internal int Total;
    internal readonly WorkProgress[] Workers=new WorkProgress[GameState.ProfileCount];

    internal void NewDay()
    {
        Total=0;
        for(int i=0;i<Workers.Length;i++){
            var old=Workers[i];
            Workers[i]=new WorkProgress{CafeShifts=old.CafeShifts,Designs=old.Designs,Routes=old.Routes};
        }
    }

    internal void Write(JobWireWriter writer)
    {
        writer.Int(Total);
        for(int i=0;i<Workers.Length;i++){
            var p=Workers[i];
            writer.Int(p.Cups);writer.Int(p.Correct);writer.Int(p.Route);writer.Int(p.FirstRecipient);
            writer.Int(p.Contribution);writer.Int(p.Decorated?1:0);writer.Int(p.ProjectPaid?1:0);
            writer.Int(p.CafeShifts);writer.Int(p.Designs);writer.Int(p.Routes);
        }
    }

    internal static TownWork Read(JobWireReader reader)
    {
        var work=new TownWork{Total=reader.Range(0,Goal)};
        int contributed=0;
        for(int i=0;i<work.Workers.Length;i++){
            ref var p=ref work.Workers[i];
            p.Cups=reader.Range(0,3);p.Correct=reader.Range(0,p.Cups);
            p.Route=reader.Range(0,4);p.FirstRecipient=reader.Range(0,Town.LocalResidentCount);
            p.Contribution=reader.Range(0,work.Total);p.Decorated=reader.Range(0,1)!=0;p.ProjectPaid=reader.Range(0,1)!=0;
            p.CafeShifts=reader.Range(0,1000000);p.Designs=reader.Range(0,1000000);p.Routes=reader.Range(0,1000000);
            contributed+=p.Contribution;
            if(contributed>work.Total||(p.Route>=2)!=(p.FirstRecipient>0)||p.ProjectPaid&&(p.Contribution==0||work.Total<Goal))
                throw new InvalidOperationException("Invalid town work record");
        }
        return work;
    }
}

public sealed partial class VillagerJobService
{
    public const int ProjectGoal=TownWork.Goal;
    public bool WorkAvailable=>Enabled&&!state.Visiting&&!state.IsOnlineProjection&&state.Tutorial>=7&&state.Town.Day>=0&&
        (uint)state.ActiveProfile<GameState.ProfileCount&&!state.ProfileLocked(state.ActiveProfile)&&ledger.Player(state.ActiveProfile).IsValid;
    public WorkProgress Progress=>!WorkAvailable||ledger.Work==null?default:ledger.Work.Workers[state.ActiveProfile];
    public int ProjectTotal=>ledger.Work==null?0:ledger.Work.Total;
    public bool BeachDay=>((state.Town.Day^state.Town.Seed)&1)==0;
    private bool AtCounter=>state.Space==TownShop.Room&&ShopLayout.Near(state,state.X,state.Z)==ShopLayout.Counter;
    private int Rotation(int count,int offset=0)=>(int)(((uint)state.Town.Seed+(long)state.Town.Day+state.ActiveProfile+offset)%count);

    private void SaveProgress(WorkProgress progress)
    {
        ledger.Work??=new TownWork();
        ledger.Work.Workers[state.ActiveProfile]=progress;
        ledger.Revision++;
    }

    // Shared work counts only actual new plantings or generated beach finds.
    internal void RecordProjectAction(bool beach)
    {
        if(!WorkAvailable||beach!=BeachDay||ProjectTotal>=ProjectGoal||state.Space!=0)return;
        var p=Progress;
        p.Contribution++;
        SaveProgress(p);
        ledger.Work!.Total++;
    }

    public int OrderItem
    {
        get{
            int task=Rotation(4,state.Jobs);
            return task==0?1:task==1?17:task==2?2:14;
        }
    }

    public int DecorItem=>10+Rotation(3);
    public int DesignClient=>Rotation(Town.LocalResidentCount);
    public int CafeCustomer=>Rotation(Town.LocalResidentCount,Progress.Cups);
    public int CoffeeChoice=>Rotation(3,CafeCustomer*2+Progress.Cups*2);

    // Re-evaluate the roster in case a resident left town between deliveries.
    public int PostalRecipient
    {
        get{
            var p=Progress;
            if(p.Route!=1&&p.Route!=2)return -1;
            for(int i=0;i<Town.LocalResidentCount;i++){
                int npc=Rotation(Town.LocalResidentCount,p.Route+i);
                if(npc+1!=p.FirstRecipient&&state.ResidentPresent(npc))return npc;
            }
            return -1;
        }
    }

    public bool DeliverPost(int npc)
    {
        if(npc<0||npc!=ConversationNpc||!InReach(npc)||npc!=PostalRecipient)return false;
        var p=Progress;
        if(p.Route==1)p.FirstRecipient=npc+1;
        p.Route++;
        SaveProgress(p);
        return true;
    }

    // The sample room stays the player's property. Adjoining edges count,
    // including the long edge of a rotated table, but touching corners do not.
    private bool DesignReady()
    {
        int room=BuildingWorld.PlayerRoom(state.ActiveProfile);
        for(int i=0;i<state.Town.PlacedCount;i++){
            var a=state.Town.Placed[i];
            if(a.Room!=room||a.Item!=DecorItem)continue;
            BuildingWorld.Footprint(a,out int w,out int h);
            for(int k=0;k<state.Town.PlacedCount;k++){
                var b=state.Town.Placed[k];
                if(b.Room!=room||b.Item==a.Item)continue;
                BuildingWorld.Footprint(b,out int bw,out int bh);
                if((a.X+w==b.X||b.X+bw==a.X)&&a.Z<b.Z+bh&&b.Z<a.Z+h||
                   (a.Z+h==b.Z||b.Z+bh==a.Z)&&a.X<b.X+bw&&b.X<a.X+w)return true;
            }
        }
        return false;
    }

    public int WorkPay(WorkKind kind)
    {
        var p=Progress;
        if(kind==WorkKind.Order)return 800;
        if(kind==WorkKind.Project)return 1000;
        int shifts=kind==WorkKind.Cafe?p.CafeShifts:kind==WorkKind.Decorating?p.Designs:p.Routes;
        int bonus=Math.Min(shifts/5,4)*50;
        return bonus+(kind==WorkKind.Cafe?300+200*p.Correct:kind==WorkKind.Decorating?1200:900);
    }

    public WorkResult ServeCoffee(int day,int cup,int recipe)
    {
        if(!WorkAvailable||day!=state.Town.Day||(uint)recipe>=3||Progress.Cups!=cup||cup>=3)return WorkResult.Unavailable;
        if(!AtCounter)return WorkResult.WrongPlace;
        bool correct=recipe==CoffeeChoice;
        var p=Progress;
        p.Cups++;
        if(correct)p.Correct++;
        // Credit the final cup and wages together. A full wallet leaves the
        // last order open without consuming a try or losing the bonus.
        if(p.Cups==3){
            int pay=WorkPay(WorkKind.Cafe)+(correct?200:0);
            if(!Pay(pay))return WorkResult.WalletFull;
            p.CafeShifts=Math.Min(p.CafeShifts+1,1000000);
        }
        SaveProgress(p);
        return correct?WorkResult.Correct:WorkResult.Incorrect;
    }

    private bool Pay(int amount)
    {
        if(state.Wallet>GameState.WalletLimit-amount)return false;
        state.Wallet+=amount;
        return true;
    }

    public WorkResult DoWork(WorkKind kind)
    {
        if(!WorkAvailable)return WorkResult.Unavailable;
        var p=Progress;
        if(kind==WorkKind.Order){
            if(state.Jobs>=2)return WorkResult.Finished;
            if(!AtCounter)return WorkResult.WrongPlace;
            int slot=state.Find(OrderItem);
            if(slot<0||state.IsJobItem(slot))return WorkResult.MissingItem;
            if(!Pay(WorkPay(kind)))return WorkResult.WalletFull;
            state.Pockets[slot]=0;state.Jobs++;ledger.Revision++;
            return WorkResult.Paid;
        }
        if(kind==WorkKind.Decorating){
            if(p.Decorated)return WorkResult.Finished;
            if(state.Space!=BuildingWorld.PlayerRoom(state.ActiveProfile))return WorkResult.WrongPlace;
            if(!DesignReady())return WorkResult.MissingItem;
            if(!Pay(WorkPay(kind)))return WorkResult.WalletFull;
            p.Decorated=true;p.Designs=Math.Min(p.Designs+1,1000000);
        }else if(kind==WorkKind.Post){
            if(p.Route==4)return WorkResult.Finished;
            if(state.Space!=25)return WorkResult.WrongPlace;
            if(p.Route==0){p.Route=1;SaveProgress(p);return WorkResult.Progress;}
            if(p.Route<3)return WorkResult.Progress;
            if(!Pay(WorkPay(kind)))return WorkResult.WalletFull;
            p.Route=4;p.Routes=Math.Min(p.Routes+1,1000000);
        }else if(kind==WorkKind.Project){
            if(p.ProjectPaid)return WorkResult.Finished;
            if(ProjectTotal<ProjectGoal||p.Contribution==0)return WorkResult.Progress;
            if(state.Space!=25)return WorkResult.WrongPlace;
            if(!Pay(WorkPay(kind)))return WorkResult.WalletFull;
            p.ProjectPaid=true;
        }else return WorkResult.Unavailable;
        SaveProgress(p);
        return WorkResult.Paid;
    }
}
