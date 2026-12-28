using System;
using System.Threading;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    private int loadingSpecies=-1,loadingActors;
    private CancellationTokenSource? loadingCancellation;

    private readonly ModelTextureResidency modelTextures=new ModelTextureResidency();
    private readonly int[] speciesEdges=new int[VillagerSpecies.Count];
    private int villagerMipLimit=128;
    private int delayedFrames;
    private long deferMipsUntil;
    // Keep already published detail stable. Delay new optional I/O after
    // sustained missed frames, then allow one read at a time as before.
    internal void ObserveTextureFrame(long now,long interval)
    {
        if(interval>45000){
            if(++delayedFrames>=3){deferMipsUntil=now+250000;delayedFrames=0;}
        }else delayedFrames=0;
    }
    private void AdjustVillagerMip(int direction)
    {
        if(direction>0)villagerMipLimit=villagerMipLimit==128?32:villagerMipLimit*2;
        else villagerMipLimit=villagerMipLimit==32?128:villagerMipLimit/2;
        DebugOverlay.WriteLine("ANIMALTOWN VILLAGER MIP LIMIT "+villagerMipLimit);
    }
    private void PumpVillagerTextures(long deadline,bool allowRead)
    {
        Array.Clear(speciesEdges,0,speciesEdges.Length);
        for(int actor=0;actor<actors.Length;actor++){
            int slot=VillagerSpecies.Count+actor;
            if(actors[actor]==null||!actorVisibility.Visible[actor]||!ActorAssetsReady(actor)){
                if(visualOverrides[actor]&&!VillagerAuthoredModels.Contains(state.ActorAppearance(actor)))modelTextures.Demand(slot,actors[actor]?.Model,null,0);
                else modelTextures.Forget(slot);
                continue;
            }
            int edge=actorVisibility.TextureEdges[actor];
            if(screen=="dialogue"&&jobNpc>=0&&actor==jobNpc+1)edge=128;
            if(visualOverrides[actor]){
                int appearance=visualSwap!.Selection.Current(state,actor);
                // Authored levels own complete texture chains matched to their
                // UVs; legacy external atlas pages cannot be applied to them.
                if(VillagerAuthoredModels.Contains(appearance))modelTextures.Forget(slot);
                else modelTextures.Demand(slot,actors[actor]!.Model,VillagerAppearance.Models[appearance],villagerMipLimit==32?0:Math.Min(edge,villagerMipLimit));
            }else{
                int species=actor==0?state.Species:state.NpcSpecies(actor-1);
                speciesEdges[species]=Math.Max(speciesEdges[species],edge);
                modelTextures.Forget(slot);
            }
        }
#if ANIMALTOWN_ONLINE_PLAY
        if(onlineActors!=null)foreach(var remote in onlineActors){
            if(remote.Instance==null||remote.Room!=room||!Visible(remote.X,remote.Z,1.8f))continue;
            if(room==0){
                remote.TextureEdge=VillagerLod.TextureAtOffset(remote.X-state.X,remote.Z-state.Z);
            }else remote.TextureEdge=128;
            speciesEdges[remote.Species]=Math.Max(speciesEdges[remote.Species],remote.TextureEdge);
        }
#endif
        for(int i=0;i<models.Length;i++)
            modelTextures.Demand(i,models[i],modelNames[i],villagerMipLimit==32?0:Math.Min(speciesEdges[i],villagerMipLimit));
        if(OfficerPresent){
            var v=kobanDuty.Officer;
            int edge=room==0?VillagerLod.TextureAtOffset(v.PosX-state.X,v.PosZ-state.Z):128;
            modelTextures.Demand(ModelTextureResidency.KobanSlot,kobanModel,kobanAppearance,villagerMipLimit==32?0:Math.Min(edge,villagerMipLimit));
        }
        long now=Clock.Timestamp;
        modelTextures.Pump(now,deadline,allowRead&&villagerMipLimit>32&&now>=deferMipsUntil);
    }

    private void PrepareActorDemand()
    {
        modelResidency.BackgroundNpcRestores=OutdoorPlay;
        modelResidency.SceneryReady=terrain.Ready&&!buildings.RequiredWorkPending;
        modelResidency.TravelHeadroom=terrain.TravelHeadroom;
        cachedPlayerHeight=PlayerHeight();
        if(room!=0)indoorCamera.Configure(BuildingWorld.Definition(state,BuildingWorld.Building(room)));
        int opaque=0;
        for(int type=0;type<BuildingCatalog.Count;type++)if(buildings.ExteriorReady(type))opaque|=1<<type;
        actorVisibility.Prepare(state,villagers.Doors,indoorCamera,waterInspection,cachedPlayerHeight,opaque,
            room==0&&terrain.Ready,fullDetail:session.Draft!=null);
        RequireVillagerVisuals();
        // A visible base model is required even while scenery streams.
        // Suppress only speculative work until the opaque kits are ready.
        int needed=actorVisibility.NeededMask;
        int imminent=buildings.RequiredWorkPending?needed:actorVisibility.ImminentMask;
        int lookahead=buildings.RequiredWorkPending?needed:actorVisibility.LookaheadMask;
        // Keep enough room to open the current backpack. Only narrow
        // speculative outdoor demand, retaining the normal warm grace and
        // every visible actor. Ignore transient in-flight reservations.
        var memory=visualMemory.Pressure;
        if(OutdoorPlay&&screen=="world"&&memory.UnderPressure&&memory.Available&&
           memory.FreeBytes<VisualMemoryPressure.SafetyBytes+
               (headingFont==null?UiFont.HeadingBytes(headings.MenuPages):0)+itemIcons.MissingBytes(PocketMask()))
            imminent=lookahead=needed;
        if(screen==VillagerVisualScreen)needed|=1<<visualActor;
        for(int actor=1;actor<actors.Length;actor++)if(visualOverrides[actor]){needed&=~(1<<actor);imminent&=~(1<<actor);lookahead&=~(1<<actor);}
        modelResidency.VisibleActors=needed;
        modelResidency.ImminentActors=imminent|needed;modelResidency.LookaheadActors=lookahead|imminent|needed;
    }
    private bool ActorAssetsReady(int actor)
    {
        if(actors[actor]==null)return false;
        if(visualOverrides[actor])return true;
        int species=actor==0?state.Species:state.NpcSpecies(actor-1);
        return modelResidency.Ready(species)&&actors[actor]!.Model==models[species];
    }
    private bool NeededVillagersReady
    {
        get{
            if(!modelResidency.ReadyForScene)return false;
            for(int actor=0;actor<actors.Length;actor++)if((modelResidency.RequiredActors&(1<<actor))!=0&&!ActorAssetsReady(actor))return false;
            return true;
        }
    }
    // Outdoor NPC restoration must not replace the live town with a loading
    // screen. The draw path already omits unready actors until their model and
    // instance are published. Player, room/portal and explicit model-inspector
    // readiness retain their existing strict gates.
    private bool OutdoorPlay=>room==0&&screen!=VillagerVisualScreen&&uvDebug==0&&requestedUv<0&&!villagers.Doors.Busy(0);
    private bool ForegroundVillagersReady=>ActorAssetsReady(0)&&(OutdoorPlay||NeededVillagersReady);
    private bool PumpVillagerAssets(long deadline)
    {
        if(loadingModel!=null){
            int rank=modelResidency.Priority(loadingSpecies);
            if((!modelResidency.Required(loadingSpecies)||modelResidency.HigherPriorityMissing(rank)||rank>0&&!NeededVillagersReady)&&loadingCancellation?.IsCancellationRequested==false)loadingCancellation.Cancel();
            if(!loadingModel.IsCompleted||Clock.Timestamp>=deadline)return false;
            int species=loadingSpecies;
            try{
                if(!modelResidency.Required(species)||loadingCancellation?.IsCancellationRequested==true){
                    Model? unused=null;
                    try{unused=loadingModel.GetAwaiter().GetResult();}catch(Exception){}
                    finally{loadingModel=null;unused?.Dispose();startupAdmission.Cancel();}
                    DebugOverlay.WriteLine("ANIMALTOWN MODEL LOAD UNUSED "+species);return false;
                }
                if(!AdoptStartupModel(species))return false;
                DebugOverlay.WriteLine("ANIMALTOWN MODEL LOAD READY "+species+" "+modelNames[species]+" request "+loadingIndex);
            }finally{loadingCancellation?.Dispose();loadingCancellation=null;loadingSpecies=-1;}
            return false;
        }
        if(Clock.Timestamp>=deadline)return false;
        for(int rank=0;rank<3;rank++){
        if(Clock.Timestamp>=deadline||rank>0&&!NeededVillagersReady)return false;
        for(int order=0;order<models.Length;order++){
            int species=ModelStartup.SpeciesAt(state.Species,order);
            if(models[species]!=null||!modelResidency.Required(species)||modelResidency.Priority(species)!=rank)continue;
            if(loadingSpecies!=species){loadingSpecies=species;loadingIndex++;}
            loadingLabel="Preparing visible villagers";
            int actorMask=modelResidency.InstanceActorsForLoad(state,species,rank);
            int count=StartupInstanceCount(species,actorMask);
            int peak=startupAdmission.FilePeak(species,count,species==state.Species);
            if(!modelResidency.CanAdmitBackgroundPackage(species,peak,rank,Clock.Timestamp)){
                // A smaller outdoor actor can still fit alongside the terrain.
                if(rank==0&&(!modelResidency.SceneryReady||modelResidency.TravelHeadroom==0))return false;
                continue;
            }
            if(rank==0){if(!PrepareStartupResidency(peak)||Clock.Timestamp>=deadline)return false;}
            else if(modelResidency.PendingSpecies>=0||!ModelResidency.CanAdmitColdLookahead(visualMemory.Pressure,rank,peak,Clock.Timestamp))continue;
            if(!startupAdmission.BeginFile(species,count,species==state.Species,Clock.Timestamp)){
                if(startupWaitingSpecies!=species){
                    startupWaitingSpecies=species;
                    DebugOverlay.WriteLine("ANIMALTOWN STARTUP ADMISSION WAIT "+species+" free "+visualMemory.Pressure.FreeBytes+" reserved "+visualMemory.Pressure.ReservedBytes+" requested "+visualMemory.Pressure.WaitingPeakBytes);
                }
                // A smaller actor may still fit while this species waits.
                if(rank==0&&OutdoorPlay&&ActorAssetsReady(0))continue;
                return false;
            }
            startupWaitingSpecies=-1;
            loadingActors=actorMask;
            loadingLabel="Loading "+modelNames[species];
            try{
                loadingCancellation=new CancellationTokenSource();
                loadingModel=ModelResources.LoadAsync(modelNames[species],loadingCancellation.Token);
                DebugOverlay.WriteLine("ANIMALTOWN MODEL LOAD BEGIN "+species+" "+modelNames[species]+" request "+loadingIndex+" required species "+modelResidency.RequiredSpeciesCount);
            }catch(Exception error){
                loadingCancellation?.Dispose();loadingCancellation=null;loadingSpecies=-1;
                if(!startupAdmission.Fail(error,Clock.Timestamp))throw;
            }
            return false;
        }
        if(rank==2)continue; // Outer guard packages never speculate on skins.
        if(Clock.Timestamp>=deadline)return false;
        // Current actors precede optional work. A warm package can prepare one
        // imminent skin before reveal without duplicating its package/cohort.
        int instanceMask=rank==0?modelResidency.RequiredActors:modelResidency.ImminentInstanceActors&~modelResidency.RequiredActors;
        for(int actor=0;actor<actors.Length;actor++){
            if((instanceMask&(1<<actor))==0||ActorAssetsReady(actor))continue;
            int species=actor==0?state.Species:state.NpcSpecies(actor-1);
            if(!modelResidency.Ready(species))continue;
            if(rank==1&&!ModelResidency.CanAdmitLookahead(visualMemory.Pressure,1,startupAdmission.GuardedInstancePeak(species),Clock.Timestamp))continue;
            if(!modelResidency.TryLockReplacement(species)){if(rank==0)return false;continue;}
            try{
                if(!startupAdmission.BeginInstance(species,Clock.Timestamp))return false;
                ModelInstance? instance=null;
                try{
                    instance=models[species].CreateInstance(ModelMemoryPlan.MaximumInstanceBytes);
                    actors[actor]?.Dispose();actors[actor]=instance;instance=null;
                    restartClips[actor]=true;appliedClips[actor]=-2;
                    if(actor>0)attention.Register(actor-1,actors[actor]!);
                    RecordSpeciesPeak(species);startupAdmission.Complete();
                    DebugOverlay.WriteLine("ANIMALTOWN MODEL INSTANCE READY actor "+actor+" species "+species);
                }catch(Exception error){instance?.Dispose();if(!startupAdmission.Fail(error,Clock.Timestamp))throw;}
            }finally{modelResidency.UnlockReplacement(species);}
            return false;
        }
        }
        loadingSpecies=-1;
        return NeededVillagersReady;
    }
    private void RecordSpeciesPeak(int species)
    {
        int bytes=0;
        for(int actor=0;actor<actors.Length;actor++)if(actors[actor]!=null&&actors[actor]!.Model==models[species])bytes+=actors[actor]!.NativeBytes;
        modelResidency.RecordWarmPeak(species,bytes);
    }
}
