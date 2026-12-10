using AnimalTown;
using Dolphin.Timing;

internal sealed partial class TerrainRenderer
{
    // Profiling reports the same fixed policy as the archive's sole DMA owner.
    internal bool WarmTerrainPrefetch=>true;
    internal long BakeWorkDeadline;

    // Both orders share the caller's original grant. Prepared required pages
    // get their DMA first; otherwise generation can use the full opportunity
    // instead of yielding every grant to speculative transfer polling.
    // Floor sources and the cache must still be ready before a door commits.
    internal bool PrepareOutdoorResidency(float x,float z,long deadline,bool refreshSelection=false,bool generationFirst=false)
    {
        if(archive!=null)archive.Memory=Memory;
        if(!RestoreFloorTextures(deadline))return false;
        if(legacy||archive==null||!archive.Ready)return true;
        archive.WarmPrefetch=WarmTerrainPrefetch;
        int built=archive.RegionsBuilt;
        bool buildFirst=generationFirst&&!archive.RequiredBindingsPending;
        if(buildFirst&&archive.Regional&&archiveState!=null)archive.PumpRegions(archiveState,this,staging,data,deadline,stopForRequiredBinding:true);
        bool ready=archive.PrepareAsync(x,z,Rows,deadline);
        if(archive.Regional&&archiveState!=null){
            if(!buildFirst)archive.PumpRegions(archiveState,this,staging,data,deadline,stopForRequiredBinding:true);
            if(archive.RegionsBuilt!=built&&Clock.Timestamp<deadline)archive.PrepareAsync(x,z,Rows,deadline);
            return archive.InitialReady;
        }
        return ready;
    }

    internal void PrepareArchive(GameState state,long deadline)
    {
        // Demand must follow the actual camera even when earlier masks spent
        // the scenery grant. Keep the existing bounded selection opportunity;
        // only generation and a newly published page's DMA borrow its remainder.
        long at=FrameProfile.Start();archive!.Prepare(state.X,state.Z,Rows);FrameProfile.DetailEnd(0,at);
        if(!archive.Regional){if(!archive.Ready)BakeArchive(state,staging,data);return;}
        if(archive.InitialPrepared&&Clock.Timestamp>=deadline)return;
        long buildDeadline=archive.InitialPrepared?deadline:BakeWorkDeadline>0?BakeWorkDeadline:Clock.Timestamp+12000;
        int built=archive.RegionsBuilt;
        archive.PumpRegions(state,this,staging,data,buildDeadline,archive.InitialPrepared?32:256,stopForRequiredBinding:true);
        if(archive.RegionsBuilt!=built&&Clock.Timestamp<buildDeadline)archive.PrepareAsync(state.X,state.Z,Rows,buildDeadline);
    }

    private void BakeArchive(GameState state,FloorStrips staging,byte[] data)
    {
        long deadline=BakeWorkDeadline>0?BakeWorkDeadline:Clock.Timestamp+12000;
        for(int stage=0;stage<256&&!archive!.Ready&&(stage==0||Clock.Timestamp<deadline);stage++){
            if(!archive.Bake(state,this,staging,data))break;
            BuiltThisFrame++;
        }
    }
}
