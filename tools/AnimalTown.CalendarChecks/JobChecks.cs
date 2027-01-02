using AnimalTown;
using AnimalTown.Jobs;

static partial class Program
{
    static partial void JobChecks()
    {
        int amsterdam=Enumerable.Range(1,DaylightLocations.Count)
            .Single(i=>DaylightLocations.Get(i).City=="Amsterdam");

        // Use the ordinary stored-offer and acceptance path. Never synthesize
        // ledger records, since claims, ownership and the wire format matter.
        GameState Accept(JobTemplate template,long start,bool classic=false)
        {
            var state=new GameState(23){Tutorial=7};
            state.Town.CalendarZone=classic?0:amsterdam;
            uint seed=0;
            for(;seed<10000;seed++)
                if(JobSelection.RollTemplate(new JobRandom(seed),out var draw,true)&&draw==template)break;
            Check(seed<10000,"reachable scheduled favour");
            var service=new VillagerJobService(state,new JobRandom(seed));
            service.Enable(12345,start);
            var npc=state.Town.Residents[0];
            state.Space=npc.Space;state.X=npc.PosX;state.Z=npc.PosZ;
            Check(service.BeginConversation(0,out _),"conversation for timed favour");
            var offer=service.Execute(service.Command(JobCommandKind.Ask));
            Check(offer.Result==JobResult.ExistingOffer&&state.Town.Jobs.Offer(0,0).Template==template,"scheduled offer");
            var accepted=service.Execute(service.Command(JobCommandKind.Accept,offer.Job,state.Town.Jobs.Offer(0,0).Revision));
            Check(accepted.Result==JobResult.Ok,"accepted timed favour");
            service.EndConversation();
            return state;
        }

        static VillagerJobRecord Favor(GameState state)=>state.Town.Jobs.Job(OfflineJobLedger.SharedStart);
        foreach(var (month,day,hour) in new[]{(3,28,13),(10,24,11)}){
            long start=JobCalendar.At(2026,month,day,12);
            var state=Accept(JobTemplate.FavorFruit,start);
            var job=Favor(state);
            Check(job.DueAt==JobCalendar.At(2026,month,day+1,hour),"24 elapsed hours across a daylight change");
            var restored=SplitSaveCodec.Decode(SplitSaveCodec.Encode(state));
            restored.ResidentJobs.Enable(restored.Town.Jobs.TownId,job.DueAt);
            Check(Favor(restored).Id==job.Id&&Favor(restored).DueAt==job.DueAt,"resume keeps one deadline");
            restored.ResidentJobs.AdvanceTo(job.DueAt+1);
            Check(!Favor(restored).Occupying,"elapsed deadline expires exactly once");
        }

        var old=Accept(JobTemplate.FavorVisit,JobCalendar.At(2026,3,29,1,55),classic:true);
        var original=Favor(old);
        Check(original.StageAt==JobCalendar.At(2026,3,29,2,5),"pre-zone appointment");
        var migrated=SaveCodec.Decode(SaveCodec.Encode(old));
        migrated.Town.CalendarZone=amsterdam;
        migrated.ResidentJobs.Enable(migrated.Town.Jobs.TownId,JobCalendar.At(2026,3,29,3,30));
        Check(Favor(migrated).Id==original.Id&&Favor(migrated).StageAt==JobCalendar.At(2026,3,29,3,5),"recover a previously unreachable visit before expiry");
        var again=SaveCodec.Decode(SaveCodec.Encode(migrated));
        again.ResidentJobs.Enable(again.Town.Jobs.TownId,JobCalendar.At(2026,3,29,3,31));
        Check(Favor(again).Revision==Favor(migrated).Revision,"no repeated appointment migration");

        // If only the end of the proposed hour falls inside the spring gap,
        // select the first full reachable hour following the gap.
        var appointment=Accept(JobTemplate.FavorVisit,JobCalendar.At(2026,3,29,1,25));
        var visit=Favor(appointment);
        Check(visit.StageAt==JobCalendar.At(2026,3,29,3)&&visit.DueAt==visit.StageAt+3600,"full attainable visit hour");
        var saved=SaveCodec.Decode(SaveCodec.Encode(appointment));
        saved.ResidentJobs.Enable(saved.Town.Jobs.TownId,JobCalendar.At(2026,3,28,12));
        Check(Favor(saved).Id==visit.Id&&Favor(saved).StageAt==visit.StageAt,"civil visit survives rollback and card load");
        saved.ResidentJobs.AdvanceTo(visit.DueAt+1);
        Check(!Favor(saved).Occupying,"missed home visit reconciled after absence");
    }
}
