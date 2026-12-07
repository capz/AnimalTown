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

    private void PrepareActorDemand()
    {
        cachedPlayerHeight=PlayerHeight();
        if(room!=0)indoorCamera.Configure(BuildingWorld.Definition(state,BuildingWorld.Building(room)));
        int opaque=0;
        for(int type=0;type<BuildingCatalog.Count;type++)if(buildings.ExteriorReady(type))opaque|=1<<type;
        actorVisibility.Prepare(state,villagers.Doors,indoorCamera,waterInspection,cachedPlayerHeight,opaque,room==0&&terrain.Ready);
        Array.Clear(modelTexturePixels,0,modelTexturePixels.Length);
        for(int actor=0;actor<actors.Length;actor++){
            if(actor>0&&!state.NpcPresent(actor-1)){modelTextures.Forget(VillagerSpecies.Count+actor);continue;}
            float pixels=actorVisibility.Visible[actor]?actorVisibility.ProjectedPixels[actor]/VillagerLod.ModelHeight:0;
            if(visualOverrides[actor]){
                int appearance=visualSwap!.Selection.Current(state,actor);
                modelTextures.Demand(VillagerSpecies.Count+actor,actors[actor]?.Model,VillagerAppearance.Models[appearance],pixels);
            }else{
                int species=actor==0?state.Species:state.NpcSpecies(actor-1);
                if(species>=0&&species<modelTexturePixels.Length)modelTexturePixels[species]=Math.Max(modelTexturePixels[species],pixels);
                modelTextures.Forget(VillagerSpecies.Count+actor);
            }
        }
        for(int species=0;species<models.Length;species++)modelTextures.Demand(species,models[species],modelNames[species],modelTexturePixels[species]);
        // Establish visible opaque kits before admitting villagers behind them.
        int needed=buildings.RequiredWorkPending?1:actorVisibility.NeededMask;
        if(screen==VillagerVisualScreen)needed|=1<<visualActor;
        for(int actor=1;actor<actors.Length;actor++)if(visualOverrides[actor])needed&=~(1<<actor);
        modelResidency.VisibleActors=needed;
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
            if(!modelResidency.ReadyForDemand)return false;
            for(int actor=0;actor<actors.Length;actor++)if((modelResidency.RequiredActors&(1<<actor))!=0&&!ActorAssetsReady(actor))return false;
            return true;
        }
    }
    private bool PumpVillagerAssets(long deadline)
    {
        if(loadingModel!=null){
            if(!modelResidency.Required(loadingSpecies)&&loadingCancellation?.IsCancellationRequested==false)loadingCancellation.Cancel();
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
        for(int order=0;order<models.Length;order++){
            int species=ModelStartup.SpeciesAt(state.Species,order);
            if(models[species]!=null||!modelResidency.Required(species))continue;
            if(loadingSpecies!=species){loadingSpecies=species;loadingIndex++;}
            loadingLabel="Preparing visible villagers";
            int count=StartupInstanceCount(species);
            if(!PrepareStartupResidency(startupAdmission.Peak(species,count))||Clock.Timestamp>=deadline)return false;
            if(!startupAdmission.Begin(species,count,Clock.Timestamp)){
                if(startupWaitingSpecies!=species){
                    startupWaitingSpecies=species;
                    DebugOverlay.WriteLine("ANIMALTOWN STARTUP ADMISSION WAIT "+species+" free "+visualMemory.Pressure.FreeBytes+" reserved "+visualMemory.Pressure.ReservedBytes+" requested "+visualMemory.Pressure.WaitingPeakBytes);
                }
                return false;
            }
            startupWaitingSpecies=-1;
            loadingActors=modelResidency.RequiredActors;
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
        loadingSpecies=-1;
        // A shared package can already be resident while a newly visible NPC's
        // skin/animation instance has never been created. Admit one instance,
        // not another package or an entire invisible same-species cohort.
        for(int actor=0;actor<actors.Length;actor++){
            if((modelResidency.RequiredActors&(1<<actor))==0||ActorAssetsReady(actor))continue;
            int species=actor==0?state.Species:state.NpcSpecies(actor-1);
            if(!modelResidency.Ready(species)||!modelResidency.TryLockReplacement(species))return false;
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
        return NeededVillagersReady;
    }
    private void RecordSpeciesPeak(int species)
    {
        int bytes=0;
        for(int actor=0;actor<actors.Length;actor++)if(actors[actor]!=null&&actors[actor]!.Model==models[species])bytes+=actors[actor]!.NativeBytes;
        modelResidency.RecordWarmPeak(species,bytes);
    }
}
