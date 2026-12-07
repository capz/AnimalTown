using AnimalTown;

internal static class BuildingGraphicsDemandChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var state=new GameState(4){HousePlaced=true,Space=0,X=140,Z=140};
        var doors=new PortalSystem();var camera=new InteriorCamera();
        var demand=new BuildingGraphicsDemand();
        demand.Prepare(state,doors,camera,0,false,false);
        check(demand.VisibleBuildings==0&&demand.Parts.All(x=>x==0),"an offscreen town view requests no building graphics");
        check(demand.ProjectedPixels.All(x=>x==0),"offscreen building kits request no fine textures");
        BuildingWorld.Entrance(state,0,out state.X,out state.Z);state.Z+=3;
        demand.Prepare(state,doors,camera,0,false,false);
        check(demand.VisibleBuildings!=0&&demand.Parts[0]==3&&demand.Parts.All(x=>(x&~3)==0),"visible shared exteriors request only shell and door, without nearby rooms");
        check(demand.ProjectedPixels[0]>0,"building texture demand reuses the visible projected envelope");
        doors.Actors[0].Phase=DoorPhase.Waiting;
        doors.Actors[0].Source=new ActorLocation(0,state.X,state.Z,0);doors.Actors[0].Destination=new ActorLocation(1,2,2,0);
        demand.Prepare(state,doors,camera,0,false,false);
        int roomMask=4;for(int wall=0;wall<4;wall++)if(camera.WallVisible(wall))roomMask|=1<<(wall+3);
        check(demand.Parts[0]==(roomMask|3),"an explicit crossing requests floor, drawn walls and crossing exterior, without the cutaway wall");
        doors.Actors[0].Phase=DoorPhase.Idle;state.Space=1;
        demand.Prepare(state,doors,camera,0,false,false);
        check(demand.VisibleBuildings==0&&demand.Parts[0]==roomMask&&demand.Parts.Skip(1).All(x=>x==0),"an indoor view has no exterior demand and no unrelated room demand");
        check(demand.ProjectedPixels[0]==float.MaxValue,"visible room parts may refine after their initial coarse frame");
        long allocated=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++)demand.Prepare(state,doors,camera,0,false,false);
        check(GC.GetAllocatedBytesForCurrentThread()==allocated,"building draw and loading demand reuses fixed storage without frame allocations");
        state.Space=0;state.X=state.Z=140;demand.Prepare(state,doors,camera,0,false,true);
        check(demand.Parts[0]==3,"explicit home placement preview requests its shared cottage kit");
    }
}
