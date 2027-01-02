using AnimalTown;
using AnimalTown.Jobs;
using AnimalTown.Online;

static partial class Program
{
    static partial void HostedSnapshotChecks()
    {
        // Amsterdam has just sprung forward. The same instant still belongs
        // to the previous gameplay day in the visitor's New York home.
        long now=JobCalendar.At(2027,3,28,3);
        var host=new GameState(571);
        var home=new GameState(522);
        host.Town.CalendarZone=1;
        home.Town.CalendarZone=6;
        host.ResidentJobs.Enable(101,now);
        home.ResidentJobs.Enable(102,now);
        var a=CalendarMath.FromUtc(now,host.Town.CalendarZone);
        var b=CalendarMath.FromUtc(now,home.Town.CalendarZone);
        host.AdvanceHostedCalendar(a.TownDay,a.TownMonth);
        home.AdvanceHostedCalendar(b.TownDay,b.TownMonth);
        host.Town.EventReceipts[0]=a.TownDay;
        host.Town.EventReceipts[TownEventCalendar.EventCount]=a.TownDay;
        var publicWorld=new byte[OnlineTownProjection.MaximumBytes];
        int length=OnlineTownProjection.Write(host,publicWorld);
        var inventory=new byte[512];
        var i=new OnlinePacketWriter(inventory);
        i.Long(1);i.Int(10);i.Int(0);i.Long(0);i.Long(0);
        i.Int(0);i.Int(0);i.Int(0);i.Text("Guest",32);
        for(int p=0;p<GameState.MaximumPockets;p++)i.Int(0);
        var bytes=new byte[OnlineVisitState.SnapshotLimit];
        var w=new OnlinePacketWriter(bytes);
        w.Byte(2);w.Long(1);w.Int(length);w.Bytes(publicWorld,0,length);
        w.Int(i.Count);w.Bytes(inventory,0,i.Count);w.Int(0);
        int tail=w.Count;
        OnlineVisitState.WriteCalendar(w,now,host.Town,home.Town);
        using var visitor=new OnlineVisitState();
        bool Read()
        {
            for(int p=0;p<w.Count;p+=1024)
            {
                var page=new byte[1050];
                var frame=new OnlinePacketWriter(page);
                frame.Byte(1);frame.Int(1);frame.Long(1);frame.Int(w.Count);frame.Int(p);
                frame.Bytes(bytes,p,Math.Min(1024,w.Count-p));
                if(!visitor.Apply(new OnlineFrameHeader(OnlineFrameType.SnapshotPage,frame.Count,1,1),page,0,frame.Count))return false;
            }
            return true;
        }
        Check(Read()&&visitor.CalendarUtc==now&&visitor.CalendarRevision==1,"hosted calendar snapshot");
        Check(visitor.World!.Town.Day==a.TownDay&&visitor.HomeDay==b.TownDay&&a.TownDay==b.TownDay+1,"distinct host and home dates");
        Check(visitor.HostBoundaryUtc==a.NextBoundaryUtc&&visitor.HomeBoundaryUtc==b.NextBoundaryUtc,"zone-specific next boundaries");
        Check(visitor.World.Town.EventReceipts[0]==a.TownDay&&visitor.World.Town.EventReceipts.Skip(TownEventCalendar.EventCount).All(x=>x==0),"private reward receipts stay home");
        bytes[tail+24]^=1;
        Check(!Read()&&visitor.CalendarRevision==1,"reject inconsistent next boundary");
        CheckMergedStore(now, a);
    }

    static void CheckMergedStore(long now, CalendarSnapshot clock)
    {
        var baseline=new GameState(571){Sequence=9};
        baseline.ResidentJobs.Enable(101,now-86400);
        baseline.Rollover(clock.TownDay-1,CalendarMath.Month(clock.TownDay-1));
        var saved=SaveCodec.Encode(baseline);
        var local=SaveCodec.Decode(saved);
        var hosted=SaveCodec.Decode(saved);
        local.HostedCommerceLocked=true;
        local.Rollover(clock.TownDay,clock.TownMonth);
        OnlineTownMerge.Apply(local,baseline,hosted,clock.LocalSeconds);
        Check(local.Town.Stock[0]==10+clock.TownDay%4,"a dormant shop catches up to the offline card");

        local=SaveCodec.Decode(saved);
        hosted.AdvanceHostedCalendar(clock.TownDay,clock.TownMonth);
        hosted.Town.Stock[0]=0;
        OnlineTownMerge.Apply(local,baseline,hosted,clock.LocalSeconds);
        Check(local.Town.Day==clock.TownDay&&!local.AdvanceHostedCalendar(clock.TownDay,clock.TownMonth)&&
            local.Town.Stock[0]==0,"joining a newer public day does not refill a sold display");
    }
}
