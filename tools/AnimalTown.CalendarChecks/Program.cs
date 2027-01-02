using AnimalTown;
using AnimalTown.Jobs;

static partial class Program
{
    static int checks;
    static partial void OtherChecks();
    static partial void HostedSnapshotChecks();
    static void Check(bool condition,string message)
    {
        checks++;
        if(!condition)throw new InvalidOperationException(message);
    }

    static void Main()
    {
        Occurrences();
        Rewards();
        Ownership();
        Sweep();
        OtherChecks();
        HostedSnapshotChecks();
        Console.WriteLine("Calendar checks passed: "+checks);
    }

    static void Occurrences()
    {
        var state=new GameState(71);
        var events=new TownEventCalendar();
        long bloom=JobCalendar.At(2027,3,1,5);
        events.Preview(state,bloom-1);
        Check(!events.Blossoms&&events.Phase(0)==EventPhase.Announced,"pre-bloom");
        events.Preview(state,bloom);
        Check(events.Blossoms&&events.Phase(0)==EventPhase.Active,"bloom at 05:00");
        Check(events.TryCelebrate(state,0)==""&&state.Town.EventReceipts.All(x=>x==0),"read-only preview");
        events.Preview(state,bloom+10*86400-1);
        Check(events.Blossoms,"March 11 before 05:00");
        events.Preview(state,bloom+10*86400);
        Check(!events.Blossoms,"bloom expires");

        long bells=JobCalendar.At(2027,12,31,23);
        events.Preview(state,bells-36*3600);
        Check(events.Phase(5)==EventPhase.Announced,"announcement");
        events.Preview(state,bells-24*3600);
        Check(events.Phase(5)==EventPhase.Preparing&&events.Decoration!=0,"preparation");
        events.Preview(state,bells);
        Check(events.Phase(5)==EventPhase.Active&&events.Music==3&&events.Weather==0,"festival effects");
        events.Preview(state,bells+3600);
        Check(events.Phase(5)==EventPhase.Active&&events.NextTransition==bells+7200,"prior year at midnight");
        events.Preview(state,bells+7200);
        Check(events.Phase(5)==EventPhase.FollowUp&&events.Weather==-1&&events.Music==-1,"expire and restore");
        events.Preview(state,bells+10*3600);
        Check(events.Phase(5)==EventPhase.Inactive,"follow-up completed");
        Check(events.PreviewStart(state,4,bells)==JobCalendar.At(2027,11,20,10),"third Saturday in November");
        events.Preview(state,JobCalendar.At(2025,8,9,10));
        Check(events.Phase(3)==EventPhase.Suppressed&&events.Phase(15)==EventPhase.Active,"conflicting plaza");
        events.Preview(state,JobCalendar.At(2025,8,10,8));
        Check(events.Market&&events.Visitor>=0&&events.Visitor<Town.LocalResidentCount,"Sunday market host");
        Check(events.NoticeCount>0&&events.NoticeBody(0).Length>0&&events.Rumour(0).Length>0,"notices and chat without jobs");
        long swap=events.PreviewStart(state,2,bells);
        Check(swap==new TownEventCalendar().PreviewStart(state,2,bells),"generated occurrence stable");
        for(int i=0;i<Town.LocalResidentCount;i++){
            int id=10+i;
            events.Preview(state,events.PreviewStart(state,id,bells));
            Check(events.Phase(id)==EventPhase.Active&&events.Name(id).StartsWith(state.Town.Residents[i].Name),"personal celebration");
        }
    }

    static void Rewards()
    {
        var state=new GameState(100);
        var events=new TownEventCalendar();
        long start=JobCalendar.At(2027,6,12,8);
        Check(events.Update(state,start)&&events.Phase(3)==EventPhase.Active,"fishing tournament");
        int npc=Enumerable.Range(0,Town.LocalResidentCount).First(i=>events.Phase(10+i)!=EventPhase.Active);
        Check(!events.Update(state,start+1)&&events.TryCelebrate(state,npc)=="","no grant without fish");
        Check(state.Receive(14),"fish available");
        while(state.Receive(1)){}
        Check(events.TryCelebrate(state,npc)==""&&state.Town.EventReceipts[16+3]==0,"pockets full");
        state.Pockets[state.Find(1)]=0;
        Check(events.TryCelebrate(state,npc)!=""&&state.Find(Catalog.SkyShirt)>=0&&state.Find(14)>=0,"grant without consuming fish");
        state.Pockets[state.Find(1)]=0;
        Check(events.TryCelebrate(state,npc)=="","no duplicate prize");
        var restored=SaveCodec.Decode(SaveCodec.Encode(state));
        Check(state.Town.EventReceipts.SequenceEqual(restored.Town.EventReceipts),"saved receipts");
        Check(!events.Update(restored,start+2)&&events.TryCelebrate(restored,npc)=="","no repost or replay on reload");
        events.Update(restored,JobCalendar.At(2027,5,8,8));
        Check(events.Phase(3)==EventPhase.Active&&events.TryCelebrate(restored,npc)=="","no earlier prize on rollback");
        restored.SelectProfile(1);
        restored.Receive(14);
        events.Update(restored,start);
        Check(events.TryCelebrate(restored,npc)!="","co-resident owns separate receipt");
        restored.DeleteProfile(1);
        Check(restored.Town.EventReceipts[32+3]==0&&restored.Town.EventReceipts[16+3]!=0,"deleted profile receipt cleared");
        events.Update(restored,JobCalendar.At(2027,7,10,8));
        Check(events.TryCelebrate(restored,npc)!="","fresh monthly prize");
    }

    static void Ownership()
    {
        var host=new GameState(200);
        var home=new GameState(201);
        var events=new TownEventCalendar();
        long when=JobCalendar.At(2027,12,31,23);
        events.Update(host,when);
        Check(events.TryCelebrate(host,home,0)!=""&&home.Find(12)>=0&&host.Find(12)<0,"guest receives prize at home");
        Check(events.TryCelebrate(host,home,0)==""&&host.Town.EventReceipts[16+5]==0,"home records ownership");
        Check(events.TryCelebrate(host,0)!="","host retains claim");
        events.Update(host,when+3600);
        Check(events.TryCelebrate(host,0)=="","midnight retains claim");
        events.Update(host,when+24*3600);
        Check(events.Phase(5)==EventPhase.Inactive,"missed event expires");
    }

    static void Sweep()
    {
        var state=new GameState(312);
        var events=new TownEventCalendar();
        var reference=new TownEventCalendar();
        long start=JobCalendar.At(2000,1,1);
        long end=JobCalendar.At(2100,1,1);
        for(long now=start;now<end;now=events.NextTransition){
            events.Preview(state,now);
            Check(events.NextTransition>now&&events.NoticeCount<=TownEventCalendar.EventCount,"bounded, advancing transitions");
            long probe=Math.Min(end-1,events.NextTransition-1);
            // Compare cached state on the last second of each window against a
            // cold recomputation by forcing the second resolver across a jump.
            reference.Preview(state,start-1);
            reference.Preview(state,probe);
            for(int i=0;i<TownEventCalendar.EventCount;i++)
                Check(events.Phase(i)==reference.Phase(i),"skipped phase boundary");
        }
        events.Preview(state,start);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<86400;i++)events.Preview(state,start+i);
        Check(GC.GetAllocatedBytesForCurrentThread()==before,"no per-second planner allocations");
    }
}
