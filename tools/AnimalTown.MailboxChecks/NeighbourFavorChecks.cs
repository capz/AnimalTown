using AnimalTown;
using AnimalTown.Jobs;

internal static class NeighbourFavorChecks
{
    private static readonly long Start=JobCalendar.At(2026,6,10,23,55,32);

    private static void Require(bool ok,string message)
    {
        if(!ok)throw new Exception(message);
    }

    private static void Speak(GameState state,int npc)
    {
        state.ResidentJobs.EndConversation();
        var v=state.Town.Residents[npc];
        state.Space=v.Space;state.X=v.PosX;state.Z=v.PosZ;
        Require(state.ResidentJobs.BeginConversation(npc,out _),"Conversation with "+v.Name);
    }

    private static GameState Reload(GameState state)
    {
        state.ResidentJobs.EndConversation();
        var copy=SaveCodec.Decode(SaveCodec.Encode(state));
        copy.ResidentJobs.Enable(copy.Town.Jobs.TownId,state.ResidentJobs.Now);
        return copy;
    }

    private static GameState Accept(JobTemplate template)
    {
        var state=new GameState(23){Tutorial=7};
        state.ResidentJobs.Enable(12345,Start);
        uint seed=0;
        while(seed<10000){
            if(JobSelection.RollTemplate(new JobRandom(seed),out var draw,true)&&draw==template)break;
            seed++;
        }
        Require(seed<10000,"Reachable job draw for "+template);
        state.Town.JobState.Offers.Restore(seed);
        Speak(state,0);
        var service=state.ResidentJobs;
        var offer=service.Execute(service.Command(JobCommandKind.Ask));
        Require(offer.Result==JobResult.ExistingOffer,"Offer for "+template);
        state=Reload(state);
        Speak(state,0);
        var saved=state.Town.Jobs.Offer(0,0);
        Require(saved.Id==offer.Job&&saved.Template==template,"Stored offer for "+template);
        service=state.ResidentJobs;
        var accepted=service.Execute(service.Command(JobCommandKind.Accept,saved.Id,saved.Revision));
        Require(accepted.Result==JobResult.Ok,"Accept "+template);
        return Reload(state);
    }

    private static VillagerJobRecord Job(GameState state)=>state.Town.Jobs.Job(OfflineJobLedger.SharedStart);

    private static JobResult Handoff(GameState state,int npc)
    {
        Speak(state,npc);
        var job=Job(state);
        return state.ResidentJobs.Execute(state.ResidentJobs.Command(JobCommandKind.Handoff,job.Id,job.Revision)).Result;
    }

    private static void Finish(GameState state)
    {
        int initial=state.Town.Residents[0].Friendship;
        Require(Handoff(state,0)==JobResult.Ok,"Finish "+Job(state).Template);
        state=Reload(state);
        Require(Job(state).Status==JobStatus.CompletedRetained&&Handoff(state,0)==JobResult.Retained&&
            state.Town.Residents[0].Friendship==initial+3,"Exactly one reward and relationship change");
    }

    private static void Visit()
    {
        var state=Accept(JobTemplate.FavorVisit);
        var job=Job(state);
        Require(job.StageAt==JobCalendar.At(2026,6,11,0,5)&&job.DueAt==job.StageAt+3600,"Cross-midnight appointment");
        var early=Reload(state);
        var host=early.Town.Residents[0];
        host.Space=BuildingWorld.Space(1);host.PosX=host.PosZ=2;
        early.ResidentJobs.AdvanceTo(job.StageAt-1);
        Require(Handoff(early,0)==JobResult.NotReady,"No early visit inside");
        state.ResidentJobs.AdvanceTo(job.StageAt);
        Require(Handoff(state,0)==JobResult.NotReady,"No outdoor visit");
        state.ResidentJobs.EndConversation();
        var npc=state.Town.Residents[0];
        state.Space=TownShop.Room;
        var journey=new VillagerJourney();
        for(int tick=0;tick<600;tick++)journey.Tick(state);
        Require(npc.Space==BuildingWorld.Space(1),"Host waits at home past normal dwell");
        var missed=Reload(state);
        missed.ResidentJobs.AdvanceTo(job.DueAt+1);
        Require(!Job(missed).Occupying&&missed.Town.Jobs.FindReward(job.Obligation)<0&&
            Reload(missed).Town.Jobs.Terminal(0).Reason==JobEndReason.Expired,"Missed visit frees the reservation");
        state.ResidentJobs.AdvanceTo(job.StageAt-1);
        Require(Job(state).StageAt==job.StageAt&&Job(state).DueAt==job.DueAt,"Clock rollback preserves the booked wall times");
        Require(Handoff(state,0)==JobResult.NotReady,"Rolling back before the booked time closes the visit window");
        state.ResidentJobs.AdvanceTo(job.StageAt);
        Finish(state);
    }

    private static void Medicine()
    {
        var state=Accept(JobTemplate.FavorMedicine);
        var service=state.ResidentJobs;
        var npc=state.Town.Residents[0];
        BuildingWorld.Entrance(state,1,out npc.PosX,out npc.PosZ);
        npc.X=(int)npc.PosX;npc.Z=(int)npc.PosZ;
        var journey=new VillagerJourney();
        for(int tick=0;tick<400;tick++)journey.Tick(state);
        Require(npc.Space==BuildingWorld.Space(1)&&Handoff(state,0)==JobResult.NotReady,"Patient stays home awaiting medicine");
        service.EndConversation();
        state.Space=TownShop.Room;
        ShopLayout.Approach(state,ShopLayout.Cabinet,out state.X,out state.Z);
        Require(!service.TryCollectMedicine(out _),"Cabinet cannot give medicine");
        ShopLayout.Approach(state,ShopLayout.Counter,out state.X,out state.Z);
        state.X-=1;
        Require(!service.TryCollectMedicine(out _),"The empty end of the counter cannot dispense medicine");
        state.X=state.Shopkeeper.X;
        var pockets=state.Pockets.ToArray();int wallet=state.Wallet;
        Require(service.TryCollectMedicine(out var patient)&&patient==Job(state).Requester&&!service.TryCollectMedicine(out _)
            &&wallet==state.Wallet&&pockets.SequenceEqual(state.Pockets),"One free dose per patient without a pocket item");
        state=Reload(state);
        var full=Reload(state);
        Array.Fill(full.Pockets,1,0,full.Capacity);
        Require(Handoff(full,0)==JobResult.FullPockets&&Job(full).Status==JobStatus.CompletedRetained,
            "Full pockets keep the reward owed and the patient recovered");
        full=Reload(full);
        full.Pockets[0]=0;
        Speak(full,0);
        var collect=full.ResidentJobs.Command(JobCommandKind.Collect,Job(full).Obligation);
        Require(full.ResidentJobs.Execute(collect).Result==JobResult.Ok&&full.Town.Residents[0].Friendship==3,
            "Collect the saved reward without another dose");
        Finish(state);
    }

    private static void Investigation(int day)
    {
        var state=Accept(JobTemplate.FavorLostItem);
        var job=Job(state);
        int witness=state.Town.Jobs.FindNpc(job.Target);
        Require(witness>0&&Catalog.Has(job.Item,ItemFlags.Property),"Distinct witness and lost property");
        Require(Handoff(state,witness)==JobResult.WrongNpc&&Handoff(state,0)==JobResult.NotReady,"Cannot skip investigation");
        state.ResidentJobs.EndConversation();
        state.Town.Day=day;
        var duty=new KobanDuty();
        duty.Tick(state,false,false);
        Require(!state.ResidentJobs.TryAskOfficer(duty,out _),"No remote police lead");
        state.Space=duty.Officer.Space;state.X=duty.Officer.PosX;state.Z=duty.Officer.PosZ;
        Require(state.ResidentJobs.TryAskOfficer(duty,out var lead)&&lead.Target==job.Target&&
            !state.ResidentJobs.TryAskOfficer(duty,out _),"Officer gives the lead once");
        state=Reload(state);
        Require(state.ResidentJobs.BestInteraction(witness).Job==job.Id&&Handoff(state,0)==JobResult.NotReady,"Witness is actionable before owner");
        Require(Handoff(state,witness)==JobResult.ExistingJob&&Job(state).Evidence==job.Target&&Job(state).Target.IsEmpty,"Recover the owner's property");
        Finish(Reload(state));
    }

    internal static void Run()
    {
        Visit();
        Medicine();
        Investigation(0);
        Investigation(1);
        Console.WriteLine("Neighbour visits, medicine and lost property passed including save recovery.");
    }
}
