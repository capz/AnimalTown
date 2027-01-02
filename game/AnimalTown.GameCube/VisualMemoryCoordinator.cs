using System;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Timing;

// One policy observes the real MEM1 allocator and asks each owning subsystem to
// reclaim only resources outside its current/doorway demand. Never sums native
// owner charges: shared textures can appear in more than one owner's accounting.
internal sealed class VisualMemoryCoordinator
{
    private long nextRefresh;
    internal readonly VisualMemoryPressure Pressure;
    internal VisualMemoryCoordinator(){Pressure=new VisualMemoryPressure(Refresh);}
    private void Refresh(long now)
    {
        int free=NativeMemory.FreeBytes();
        Pressure.Observe(free,free<0?0:NativeMemory.TakeFailure(),now);
        nextRefresh=now+100000;
    }
    internal void ReconcileCompleted()
    {
        // A model can finish after this opportunity's first sample. Resolve
        // its real ownership before a required snow allocation, retaining
        // every ticket if the allocator cannot provide a fresh observation.
        // Warm frames neither read the clock nor resample the allocator here.
        if(Pressure.RequiresObservation)Sample(Clock.Timestamp);
    }
    internal void Sample(long now,bool force=false)
    {
        if(force||Pressure.RequiresObservation||now>=nextRefresh)Refresh(now);
    }
    internal void RefreshDemand(GameState state,PortalSystem doors,BuildingRenderer buildings,long now)
    {
        if(GraphicsDevice.Default.IsFrameActive)throw new InvalidOperationException("Visual residency changes require EndFrame");
        Sample(now);
        buildings.Memory=Pressure;
        buildings.PrepareDemand(state,doors,now,Pressure.UnderPressure);
    }
    internal void Prepare(GameState state,PortalSystem doors,bool outdoorDemand,
        LowPolyTrees trees,DroppedItemRenderer items,BuildingRenderer buildings,long now,long deadline)
    {
        if(GraphicsDevice.Default.IsFrameActive)throw new InvalidOperationException("Visual residency changes require EndFrame");
        // Demand and physical sampling precede the executable grant. A completed
        // required part gets first credit, before optional reclamation scans.
        buildings.PrepareResidency(state,doors,now,deadline,Pressure.UnderPressure,allowOptional:false);
        // Each call retires at most one category/part. Memory pressure bypasses
        // idle grace, never the pin for a scene being drawn or a door crossing.
        if(Clock.Timestamp<deadline){
            bool reclaimed=Pressure.UnderPressure&&TextureCache.TrimOneUnused();
            if(!reclaimed)reclaimed=items.ReleaseUnused(outdoorDemand,now,Pressure.UnderPressure);
            if(!reclaimed)reclaimed=trees.ReleaseUnused(outdoorDemand,now,Pressure.UnderPressure);
            if(!reclaimed)reclaimed=buildings.ReleaseUnused(state,doors,now,Pressure.UnderPressure,demandPrepared:true);
            if(reclaimed)Refresh(now);
        }
    }
    internal void PrepareOptionalBuildings(GameState state,PortalSystem doors,BuildingRenderer buildings,long now,long deadline,bool essentialWorkPending=false)
    {
        if(essentialWorkPending||buildings.RequiredWorkPending)return;
        buildings.PrepareResidency(state,doors,now,deadline,Pressure.UnderPressure,allowOptional:true);
    }
}
