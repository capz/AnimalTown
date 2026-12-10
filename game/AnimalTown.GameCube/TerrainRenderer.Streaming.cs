using AnimalTown;
using Dolphin.Timing;

internal sealed partial class TerrainRenderer
{
    // Profiling reports the same fixed policy as the archive's sole DMA owner.
    internal bool WarmTerrainPrefetch=>true;
    internal long BakeWorkDeadline;

    // Both orders share the caller's original grant. After drawing has
    // selected the view, generation gets first use so DMA polling cannot
    // consume every residency opportunity before the builder can advance.
    // Floor sources and the cache must still be ready before a door commits.
    internal bool PrepareOutdoorResidency(float x,float z,long deadline,bool refreshSelection=false,bool generationFirst=false)
    {
        if(archive!=null)archive.Memory=Memory;
        if(!RestoreFloorTextures(deadline))return false;
        if(legacy||archive==null||!archive.Ready)return true;
        archive.WarmPrefetch=WarmTerrainPrefetch;
        if(generationFirst&&archive.Regional&&archiveState!=null)archive.PumpRegions(archiveState,this,staging,data,deadline);
        bool ready=archive.PrepareAsync(x,z,Rows,deadline);
        if(archive.Regional&&archiveState!=null){
            if(!generationFirst)archive.PumpRegions(archiveState,this,staging,data,deadline);
            return archive.InitialReady;
        }
        return ready;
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
