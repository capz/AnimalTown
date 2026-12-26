using System;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Timing;

// Shared parts follow the actual draw mask and explicit player door crossings.
// A small exterior guard loads under spare grants without holding scene readiness.
internal sealed class BuildingRenderer : IDisposable
{
    private const int PartsPerDefinition=BuildingMemoryCatalog.Parts;
    private readonly Model?[] models=new Model?[BuildingCatalog.MaximumDefinitions*PartsPerDefinition];
    private readonly ModelInstance?[] parts=new ModelInstance?[BuildingCatalog.MaximumDefinitions*PartsPerDefinition];
    private readonly Transform[] roots=new Transform[BuildingWorld.Count],poses=new Transform[32];
    private readonly bool[] ready=new bool[BuildingCatalog.MaximumDefinitions];
    private readonly bool[] required=new bool[BuildingCatalog.MaximumDefinitions],wanted=new bool[BuildingCatalog.MaximumDefinitions];
    private readonly long[] lastRequired=new long[BuildingCatalog.MaximumDefinitions*PartsPerDefinition],retryAt=new long[BuildingCatalog.MaximumDefinitions];
    private readonly BuildingGraphicsDemand graphicsDemand;
    internal InteriorCamera? InteriorView;
    internal bool TerrainOcclusion,PreviewRequired;
    private readonly int[] ownedBytes=new int[BuildingCatalog.MaximumDefinitions*PartsPerDefinition];
    private const long IdleGraceUs=3000000,RetryDelayUs=1000000;
    private const int ModelBudgetBytes=256*1024,PartPeakBytes=ModelBudgetBytes+16*1024,ResidentLimitBytes=768*1024;
    private int residencySlot=-1,interiorTypes;
    internal BuildingMemoryCatalog? Plans;
    private int memoryTicket,pendingPeak,blockedSlot=-1;
    private bool pendingPlain;
    private long blockedAt;
    internal int BlockedBytes {get;private set;}
    internal bool TimedOut(long now)=>BlockedBytes>0&&now-blockedAt>=6000000;
    private void ClearWait(){blockedSlot=-1;BlockedBytes=0;}
    private void Block(int slot,int peak,long now)
    {
        if(blockedSlot!=slot){
            blockedAt=now;blockedSlot=slot;
            LoadingLabel="Loading "+BuildingMemoryCatalog.Name(BuildingCatalog.Get(slot/PartsPerDefinition),slot%PartsPerDefinition);
        }
        BlockedBytes=peak;
    }
    private int pendingFailureCount;
    private long pendingAt;
    private bool tracedPending;
    private bool textureFree,pendingTextureFree;
    private readonly int[] failureSnapshot=new int[5];
    internal VisualMemoryPressure? Memory;
    private int used;
    internal int ResidentBytes {get;private set;}
    internal BuildingRenderer(Transform world,OpaqueActorOcclusion? occlusion=null)
    {
        graphicsDemand=new BuildingGraphicsDemand(occlusion);
        for(int type=0;type<BuildingCatalog.Count;type++)ready[type]=true;
        for(int i=0;i<roots.Length;i++)roots[i]=new Transform{Parent=world};for(int i=0;i<poses.Length;i++)poses[i]=new Transform{Parent=world};
    }
    private System.Threading.Tasks.Task<Model>? pending;
    internal string LoadingLabel {get;private set;}="Loading buildings";
    public void Dispose()
    {
        // A completed async load owns a native model even before AdvanceLoading
        // adopts it. Drain it outside a frame so disc work cannot outlive a draft.
        Model? unadopted=null;
        if(pending!=null){try{unadopted=pending.GetAwaiter().GetResult();}catch(Exception){if(!pending.IsCompleted)throw;}pending=null;}
        for(int i=0;i<parts.Length;i++){parts[i]?.Dispose();parts[i]=null;}
        unadopted?.Dispose();
        for(int i=0;i<models.Length;i++){models[i]?.Dispose();models[i]=null;}
        Memory?.Cancel(memoryTicket);memoryTicket=0;
        Array.Clear(ready,0,ready.Length);Array.Clear(ownedBytes,0,ownedBytes.Length);ResidentBytes=0;interiorTypes=0;used=0;residencySlot=-1;
    }
    internal bool AdvanceLoading(GameState state,PortalSystem? doors=null)
    {
        PrepareDemand(state,doors,Clock.Timestamp,Memory?.UnderPressure==true);
        PrepareResidency(state,doors,Clock.Timestamp,Clock.Timestamp+1000,Memory?.UnderPressure==true,allowOptional:false);
        return !RequiredWorkPending;
    }
    private bool AllocationEvidence(Exception error,long now)
    {
        bool failed=error is OutOfMemoryException;
        if(Memory!=null&&NativeMemory.Read(failureSnapshot)==1){
            failed|=failureSnapshot[3]!=pendingFailureCount;
            Memory.Observe(failureSnapshot[0],failureSnapshot[3],failureSnapshot[4],now);
        }
        return failed;
    }
    private void ReleasePart(int slot)
    {
        parts[slot]?.Dispose();parts[slot]=null;models[slot]?.Dispose();models[slot]=null;
        ResidentBytes-=ownedBytes[slot];ownedBytes[slot]=0;
    }
    internal void SetTextureFree(bool enabled)
    {
        if(textureFree==enabled)return;
        textureFree=enabled;ClearWait();interiorTypes=0;
        for(int slot=0;slot<parts.Length;slot++)ReleasePart(slot);
        for(int type=0;type<BuildingCatalog.Count;type++)ready[type]=true;
        Array.Clear(retryAt,0,retryAt.Length);
        Memory?.RequestObservation();
        Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN BUILDING VERTEX COLORS "+(enabled?1:0));
    }
    // Ordinary low memory keeps nearby shells warm. An actual headroom
    // request can reclaim guard-only shells and doors, never drawable parts.
    private int WantedParts(int type)=>graphicsDemand.Parts[type]|
        ((graphicsDemand.LookaheadTypes&(1<<type))!=0&&!(Memory?.WaitingPeakBytes>0)?3:0);
    internal void PrepareDemand(GameState state,PortalSystem? doors,long now,bool pressure)
    {
        Array.Clear(required,0,required.Length);Array.Clear(wanted,0,wanted.Length);
        int opaque=0;for(int type=0;type<BuildingCatalog.Count;type++)if(ExteriorReady(type))opaque|=1<<type;
        graphicsDemand.Prepare(state,doors,InteriorView,opaque,TerrainOcclusion,PreviewRequired);
        if(blockedSlot>=0&&(graphicsDemand.Parts[blockedSlot/PartsPerDefinition]&(1<<(blockedSlot%PartsPerDefinition)))==0)ClearWait();
        for(int type=0;type<wanted.Length;type++){
            int mask=WantedParts(type);required[type]=graphicsDemand.Parts[type]!=0;wanted[type]=mask!=0;
            for(int part=0;part<PartsPerDefinition;part++)if((mask&(1<<part))!=0)lastRequired[type*PartsPerDefinition+part]=now;
        }
    }
    internal bool ReadyForSpace(GameState state,int space)
    {
        int building=BuildingWorld.Building(space);if(building<0)return space==0;
        // ShopInterior owns its room meshes. Door transitions still request exterior parts.
        if(TownShop.IsShop(space))return BuildingWorld.Available(state,space);
        int type=BuildingWorld.InteriorType(state,space);if(!Ready(type))return false;
        int mask=graphicsDemand.Parts[type];if((mask&4)==0)return false;
        for(int part=0;part<PartsPerDefinition;part++)if((mask&(1<<part))!=0&&parts[type*PartsPerDefinition+part]==null)return false;
        return true;
    }
    internal bool RequiredWorkPending
    {
        get{
            for(int type=0;type<required.Length;type++)if(ready[type]&&required[type])
                for(int part=0;part<PartsPerDefinition;part++)if((graphicsDemand.Parts[type]&(1<<part))!=0&&parts[type*PartsPerDefinition+part]==null)return true;
            return false;
        }
    }
    internal bool ReleaseUnused(GameState state,PortalSystem doors,long now,bool pressure,bool demandPrepared=false)
    {
        if(!demandPrepared)PrepareDemand(state,doors,now,pressure);
        // A wall hidden by the conversation can be needed again mid-tween.
        // Retain already loaded interior parts without requesting extra models.
        // Before the conversation, memory pressure can still evict hidden parts.
        int shop=state.Space==TownShop.Room&&(InteriorView?.FramingShopkeeper==true||!pressure&&state.Shopkeeper.InReach(state))
            ?state.BuildingTypes[BuildingWorld.Building(TownShop.Room)]:-1;
        for(int type=0;type<ready.Length;type++)
            for(int part=PartsPerDefinition-1;part>=0;part--){int slot=type*PartsPerDefinition+part;
                if(type==shop&&part!=0)continue;
                if((WantedParts(type)&(1<<part))==0&&(pressure||now-lastRequired[slot]>=IdleGraceUs)&&parts[slot]!=null){ReleasePart(slot);return true;}
            }
        return false;
    }
    private bool ReleaseUnusedInteriors()
    {
        // Every current or incoming room requests its floor, even when its
        // camera hides walls. A type without floor demand can retire the
        // entire interior together, leaving the shared exterior and door.
        if(interiorTypes==0)return false;
        int before=ResidentBytes;
        for(int type=0;type<BuildingCatalog.Count;type++){
            if((interiorTypes&(1<<type))==0||(graphicsDemand.Parts[type]&4)!=0)continue;
            interiorTypes&=~(1<<type);
            for(int part=2;part<PartsPerDefinition;part++){
                int slot=type*PartsPerDefinition+part;
                if(parts[slot]!=null)ReleasePart(slot);
            }
        }
        if(ResidentBytes==before)return false;
        Memory?.RequestObservation();
        Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN BUILDING INTERIOR RELEASED owned bytes "+(before-ResidentBytes));
        return true;
    }
    internal void PrepareResidency(GameState state,PortalSystem? doors,long now,long deadline,bool pressure,bool allowOptional=true)
    {
        // Do this between frames even with no remaining loading credit.
        // Drain stale reads below, but sample reclaimed memory before new I/O.
        bool retired=ReleaseUnusedInteriors();
        if(pending!=null){
            TracePending(deadline);
            if(!pending.IsCompleted)return;
            // Inspect one completion even with no CPU credit. A no-longer-wanted
            // optional result may be disposed. A wanted exterior guard must
            // also drain in a required phase: its already-owned peak must not
            // block a newly required villager while optional starts are paused.
            int candidateType=residencySlot/PartsPerDefinition;
            bool matchingMode=pendingTextureFree==textureFree;
            bool stillWanted=matchingMode&&(WantedParts(candidateType)&(1<<(residencySlot%PartsPerDefinition)))!=0;
            if(stillWanted&&Clock.Timestamp>=deadline)return;
            int slot=residencySlot,type=slot/PartsPerDefinition;residencySlot=-1;
            Model? loaded=null;
            try{
                loaded=pending.GetAwaiter().GetResult();pending=null;
                if(!stillWanted){loaded.Dispose();Memory?.Cancel(memoryTicket);memoryTicket=0;return;}
                if(Plans!=null&&loaded.PackageBytes!=Plans.Length(slot,pendingPlain))
                    throw new InvalidOperationException("Building package differs from memory plan");
                int retained=NativeBuildings.Retain(loaded);
                if(retained==-2)throw new OutOfMemoryException();
                if(retained!=1)throw new InvalidOperationException("Static building geometry retention failed");
                models[slot]=loaded;loaded=null;parts[slot]=models[slot]!.CreateInstance(16*1024);
                ownedBytes[slot]=models[slot]!.NativeBytes+parts[slot]!.NativeBytes;ResidentBytes+=ownedBytes[slot];
                if(ResidentBytes>ResidentLimitBytes)throw new InvalidOperationException("Building resident memory budget");
                if(slot%PartsPerDefinition>=2)interiorTypes|=1<<type;
                ClearWait();Memory?.Complete(memoryTicket);memoryTicket=0;
                Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN BUILDING PART READY type "+type+" part "+slot%PartsPerDefinition+" required "+(required[type]?1:0)+" bytes "+ownedBytes[slot]);
            }catch(Exception error){
                pending=null;loaded?.Dispose();ReleasePart(slot);
                Memory?.Cancel(memoryTicket);memoryTicket=0;
                if(!stillWanted)return;
                retryAt[type]=now+RetryDelayUs;
                if(AllocationEvidence(error,now)){
                    Memory?.AllocationFailed(pendingPeak,now);
                    if(required[type])Block(slot,pendingPeak,now);
                }else{ClearWait();ready[type]=false;}
                Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN BUILDING RESIDENCY RETRY "+type+": "+error.Message);
            }
            return;
        }
        if(retired||Clock.Timestamp>=deadline)return;
        for(int rank=0;rank<(allowOptional?2:1);rank++)for(int type=0;type<ready.Length;type++)if(ready[type]&&wanted[type]&&required[type]==(rank==0)&&now>=retryAt[type]){
            for(int part=0;part<PartsPerDefinition;part++)if((WantedParts(type)&(1<<part))!=0&&parts[type*PartsPerDefinition+part]==null){
                int slot=type*PartsPerDefinition+part;
                bool essential=(graphicsDemand.Parts[type]&(1<<part))!=0;
                if(!essential&&!allowOptional)continue;
                bool plain=textureFree;
                int peak=Plans?.Peak(slot,plain)??PartPeakBytes;
                // Prefer the authored textured part. Only degrade the denied
                // part, leaving every other live model and the setting intact.
                if(essential&&!plain&&Plans!=null&&blockedSlot==slot&&now-blockedAt>=1500000&&
                   Memory!=null&&!Memory.CanAdmit(peak,now,true)&&Plans.Peak(slot,true)<peak){
                    plain=true;peak=Plans.Peak(slot,true);
                }
                if(!essential&&(RequiredWorkPending||ResidentBytes>ResidentLimitBytes-peak||
                    Memory!=null&&(!Memory.Available||Memory.WaitingPeakBytes>0||!Memory.CanAdmit(peak,now,true))))continue;
                if(Memory!=null&&!Memory.TryReserve(peak,now,true,out memoryTicket)){
                    if(essential)Block(slot,peak,now);
                    return;
                }
                pendingPeak=peak;pendingPlain=plain;BlockedBytes=0;
                try{
                    string name=BuildingMemoryCatalog.Name(BuildingCatalog.Get(type),part);
                    LoadingLabel="Loading "+name;
                    pendingFailureCount=Memory?.FailureCount??0;
                    pending=Model.LoadAsync(ContentPaths.Root+TexturePolicy.BuildingModelFile(name,plain),default,ModelBudgetBytes);
                    pendingTextureFree=textureFree;
                    residencySlot=slot;
                    pendingAt=Clock.Timestamp;tracedPending=false;
                    Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN BUILDING PART BEGIN type "+type+" part "+part+" required "+(required[type]?1:0));
                }catch(Exception error){Memory?.Cancel(memoryTicket);memoryTicket=0;if(AllocationEvidence(error,now))Memory?.AllocationFailed(peak,now);if(essential)Block(slot,peak,now);retryAt[type]=now+RetryDelayUs;Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN BUILDING RESIDENCY ADMISSION "+type+": "+error.Message);}
                return;
            }
        }
    }
    private void TracePending(long deadline)
    {
        long now=Clock.Timestamp;
        if(tracedPending||now-pendingAt<1000000)return;
        tracedPending=true;
        int type=residencySlot/PartsPerDefinition;
        Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN BUILDING PART WAIT type "+type+" part "+residencySlot%PartsPerDefinition+
            " required "+(required[type]?1:0)+" completed "+(pending!.IsCompleted?1:0)+" deadlineDebt "+Math.Max(0,now-deadline));
    }
    internal void Begin(PortalSystem doors){used=0;for(int i=0;i<ready.Length;i++)doors.Ready[i]=ready[i];}
    internal bool Ready(int type)=>type>=0&&type<ready.Length&&ready[type];
    internal bool ExteriorReady(int type)=>Ready(type)&&parts[type*PartsPerDefinition]!=null&&parts[type*PartsPerDefinition+1]!=null;
    private void Part(Renderer renderer,int type,int part,Transform parent,Vector3 position,Vector3 scale,float yaw=0)
    {
        if(!Ready(type)||parts[type*PartsPerDefinition+part]==null)return;if(used==poses.Length)throw new InvalidOperationException("Building draw budget");var pose=poses[used++];pose.Parent=parent;pose.LocalPosition=position;pose.LocalScale=scale;pose.LocalRotation=new Quaternion(0,(float)Math.Sin(yaw*.5f),0,(float)Math.Cos(yaw*.5f));renderer.DrawModel(parts[type*PartsPerDefinition+part]!,pose);
    }
    private void ExteriorParts(Renderer renderer,GameState state,int building,Transform root,float openness)
    {
        // Closing reuses the same exterior and hinged door as opening. Keeping
        // a third combined copy resident costs scarce MEM1 for one saved draw.
        int type=state.BuildingTypes[building];var definition=BuildingWorld.Definition(state,building);
        Part(renderer,type,0,root,Vector3.Zero,new Vector3(1,1,1));
        // The tied-back flap is part of the tent mesh. The interior still uses its door.
        if(type==BuildingCatalog.StarterTentType)return;
        Part(renderer,type,1,root,new Vector3(definition.HingeX,0,definition.HingeZ),new Vector3(1,1,1),-openness*1.4f);
    }
    internal void Exterior(Renderer renderer,GameState state,int building,PortalSystem doors)
    {
        if(!BuildingWorld.Exists(state,building))return;int type=state.BuildingTypes[building];if(!Ready(type))return;
        if((graphicsDemand.VisibleBuildings&(1<<building))==0)return;
        BuildingWorld.Origin(state,building,out float x,out float z);float h=TerrainElevation.At(state.Town,x+1.5f,z+1.5f);var p=CylinderWorld.Surface(z,state.Z,h);
        var root=roots[building];root.LocalPosition=new Vector3(x,p.Y,p.Z);float a=(z-state.Z)/CylinderWorld.Radius*.5f;root.LocalRotation=new Quaternion((float)Math.Sin(a),0,0,(float)Math.Cos(a));root.LocalScale=new Vector3(1,1,1);
        ExteriorParts(renderer,state,building,root,doors.Openness(building));
    }
    // Uses the active profile’s resident exterior. The ghost never places a
    // building, changes collision or allocates a second model/texture set.
    internal void PreviewHome(Renderer renderer,GameState state,int plotX,int plotZ)
    {
        int building=BuildingWorld.PlayerBuilding(state.ActiveProfile),type=state.BuildingTypes[building];
        if(!Ready(type))return;float x=plotX+2,z=plotZ+1;
        var p=CylinderWorld.Surface(z,state.Z,TerrainElevation.At(state.Town,x+1.5f,z+1.5f));
        float eye=TerrainElevation.At(state.Town,state.X,state.Z);
        if(!RenderView.Sphere(x+1.5f,p.Y+1.6f,p.Z+1.5f,3.5f,state.X,state.Z,eye)||
           !RenderView.AboveHorizon(p.Y+1.6f,p.Z+1.5f,3.5f,state.Z,eye))return;
        var root=roots[building];root.LocalPosition=new Vector3(x,p.Y,p.Z);root.LocalScale=new Vector3(1,1,1);
        float a=(z-state.Z)/CylinderWorld.Radius*.5f;root.LocalRotation=new Quaternion((float)Math.Sin(a),0,0,(float)Math.Cos(a));
        ExteriorParts(renderer,state,building,root,0);
    }
    internal void Interior(Renderer renderer,GameState state,Transform world,InteriorCamera camera,PortalSystem doors)
    {
        int building=BuildingWorld.Building(state.Space),type=BuildingWorld.InteriorType(state,state.Space);float size=BuildingWorld.Size(state,state.Space),scale=size/4;
        NativeShadows.Scope(2);
        try{Part(renderer,type,2,world,Vector3.Zero,new Vector3(scale,1,scale));}finally{NativeShadows.Scope(0);}
        for(int wall=0;wall<4;wall++)if(camera.WallVisible(wall))Part(renderer,type,3+wall,world,Vector3.Zero,new Vector3(scale,1,scale));
        if(type==BuildingCatalog.StarterTentType)return;
        // Keep the doorway legible even when the front wall is cut away.
        if(camera.WallVisible(2)||doors.Openness(building)>0)Part(renderer,type,1,world,new Vector3(size*.5f-.55f*scale,0,size+.01f),new Vector3(scale,1,1),doors.Openness(building)*1.4f);
    }
}
