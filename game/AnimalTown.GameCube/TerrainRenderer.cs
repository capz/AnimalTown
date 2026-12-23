using System;
using System.IO;
using System.Threading.Tasks;
using Dolphin.Diagnostics;
using Dolphin.Timing;
using AnimalTown;
using Dolphin.Graphics;
using Hypercube.GameCube;

// Ordinary play streams immutable, independently prepared regions. The CPU
// builder has no temporary GPU meshes; visible draws retain a fixed view pool.
internal sealed partial class TerrainRenderer : IDisposable
{
    private readonly PathTextureResidency paths=new PathTextureResidency();
    private readonly GroundMipMaterials mipBands=new GroundMipMaterials();
    private SnowGroundVisibility? snowVisibility;
    private SnowEdgeRenderer? snowEdgeRenderer;
    private Action<int>? snowCompleted;
    private bool snowEdgeReady=true,snowBaseCullReady;
    private int snowRingX,snowRingZ;
    partial void RetireSnowGeometry(){snowBaseCullReady=false;snowEdgeRenderer?.Dispose();snowEdgeRenderer=null;snowEdgeReady=true;}
    internal bool RetireWinterResources(Town town)
    {
        if(!ReleaseSnowMask(town))return false;
        snowTransform=null;snowPoses=null;snowVisibility=null;snowCompleted=null;
        return true;
    }
    private TerrainArchive? archive;
    internal bool ReclaimGrowth()
    {
        if(legacy||archive==null||!archive.Ready||NativeTerrain.Stat(8)<=512*1024)return false;
        if(NativeTerrain.Trim()==1)return true;
        // A prefetched section can pin the last chunk. Drop at most one
        // per opportunity and retry after the next completed frame.
        archive.RetireGuard();
        return false;
    }
    private bool legacy=false; // The rolling stream supplies non-ring geometry on classic floors.
    internal bool SuspendForSave(){waterBump.Suspend();return !legacy&&archive!=null&&archive.SuspendForSave();}
    internal void ResumeAfterSave(){archive?.ResumeAfterSave();}
    internal TerrainSection CreateSection()=>new TerrainSection(soil,waterMaterial);
    internal TerrainSection CreateArchiveSection()=>new TerrainSection(soil,waterMaterial,true);
    private GameState? archiveState;
    internal void RecordRegionStage(){BuiltThisFrame++;}
    private readonly TerrainStream stream=new TerrainStream(compactPrefetch:RenderView.AspectRatio>1.5f);
    // A ready winter frame can still need a full snow mask on the next step.
    internal int TravelHeadroom=>legacy&&stream.CompactPrefetch&&snowTransform!=null?SnowMaskPeakBytes:0;
    private readonly TerrainSection?[] sections=new TerrainSection?[TerrainStream.Capacity];
    private readonly FloorStrips staging=new FloorStrips(TerrainStream.Width*TerrainStream.Height);
    private readonly TerrainSoil soil=new TerrainSoil();
    private readonly WaterMaterial waterMaterial=new WaterMaterial();
    private readonly WaterBumpEffect waterBump=new WaterBumpEffect();
    private readonly LocalOceanWaves oceanWaves=new LocalOceanWaves();
    private readonly TerrainWalls gallery;
    internal readonly Transform ScrollTransform=new Transform();
    private readonly CloudShadows clouds=new CloudShadows();
    private readonly ObjectShadows shadows;
    private readonly CliffShadows cliffs=new CliffShadows();
    private readonly Material[] materials=new Material[FloorStrips.MaximumMaterials];
    private readonly CachedTexture?[] textures=new CachedTexture?[FloorStrips.MaximumMaterials];
    private Task<byte[]>? pendingGround;
    private readonly Mesh[] batch=new Mesh[128];
    internal const float SnowHeight=SnowVisibility.Height;
    internal static readonly Color32 SnowReceiver=new Color32(255,255,255,254);
    private Transform? snowTransform;
    private readonly Transform[] poses=new Transform[128];
    private Transform[]? snowPoses;
    private int batchCount;
    private ulong visibleGroundMask,snowGroundMask;
    private bool bareWinterGround;

    private void SetWinterGroundTint(bool bare)
    {
        if(bare==bareWinterGround)return;
        bareWinterGround=bare;
        if(season!=3||FloorStrips.Read(data,4)!=2)return;
        // The neutral floor shares one texture. Recolor its winter grass slot
        // in place so a live toggle never rebuilds the landscape or its cache.
        uint grass=0;
        if(bare){
            var spring=File.ReadAllBytes(ContentPaths.Asset("floor-spring.bin"));
            FloorStrips.Validate(spring);
            grass=FloorStrips.Tint(spring,FloorStrips.Read(spring,24+TerrainTiles.Grass*20));
        }
        for(int slot=0;slot<slots;slot++)if(SnowMaterial(slot)){
            uint tint=bare?grass:FloorStrips.Tint(data,slot);
            materials[slot].Color=new Color32((byte)(tint>>24),(byte)(tint>>16),(byte)(tint>>8));
        }
        MaterialRevision++;
    }
    private long geometryRevision;
    internal long GeometryRevision=>geometryRevision;
    internal bool Ready=>!resetting&&cliffVisibilityBuilt==UseCliffVisibility(legacy)&&!floorTexturesSuspended&&snowMaskReady&&snowEdgeReady&&(legacy?stream.Presentable:archive?.InitialReady??false);
    internal bool ArchiveReady=>archive?.Ready??false;
    internal bool CacheSuspended=>archive?.CacheSuspended??false;
    internal int CacheResidencyError=>archive?.ResidencyError??0;
    internal int WarmQueued=>archive?.WarmQueued??0;
    internal int WarmLateSelections=>archive?.WarmLateSelections??0;
    internal int WarmEvictions=>archive?.WarmEvictions??0;
    private bool resetting;
    internal bool SuspendOutdoorCache()
    {
        waterBump.Suspend();
        if(!legacy&&archive!=null&&!archive.Suspend())return false;
        SuspendFloorTextures();return SuspendSnowMask();
    }
    internal int LoadingRemaining=>legacy?stream.MissingWanted:archive?.Remaining??TerrainArchivePlan.Count;
    internal int LoadingTotal=>legacy?stream.WantedCount:TerrainArchivePlan.Count;
    internal int MissingVisible=>legacy?stream.MissingVisible:Ready?0:1;
    internal int UrgentStages {get;private set;}
    internal bool FreezeMotion,RecreateMeshes=false;
    internal CylinderRows Rows=>stream.CylinderRows;
    private byte[] data=new byte[0];
    private int season=-1,forced,slots,cachedTerrainVersion=-1;
    private Town? cachedTown;
    private GroundRingRenderer? groundRing;
    private bool disposed;
    internal int SharedFlatMaterial {get;private set;}=-1;
    internal bool GroundRingActive=>SharedFlatMaterial>=0;
    // Candidate stays opt-in until the agreed Dolphin image regression gate.
    // Keep the requested debug setting separate from the resident mesh mode:
    // a section may be partway through baking when the player toggles it.
    internal bool CliffVisibilityRequested {get;set;}
    private bool cliffVisibilityBuilt;
    private bool UseCliffVisibility(bool streamed)=>CliffVisibilityRequested&&streamed&&!RecreateMeshes;
    internal bool CliffBatchSplitEnabled=>cliffVisibilityBuilt;
    // Last submitted view, not accumulated over split-AA parts or Prepare.
    // These are potential/passed legacy wall and independently managed lip
    // batches only; combined cap/lip fallback and archives are excluded.
    internal CliffDrawCounts SoilDraws,LipDraws;
    internal int SplitLipExtraDraws;
    internal int CliffCulledTriangles=>SoilDraws.BoundsTriangles+SoilDraws.FacingTriangles+
        LipDraws.BoundsTriangles+LipDraws.FacingTriangles;
    internal struct CliffDrawCounts
    {
        internal int Batches,Triangles,BoundsBatches,BoundsTriangles,FacingBatches,FacingTriangles;
        internal void Count(int triangles,CliffCullResult result)
        {
            Batches++;Triangles+=triangles;
            if(result==CliffCullResult.Bounds){BoundsBatches++;BoundsTriangles+=triangles;}
            else if(result==CliffCullResult.Facing){FacingBatches++;FacingTriangles+=triangles;}
        }
        internal string ProfileText()=>Batches+" "+Triangles+" "+BoundsBatches+" "+BoundsTriangles+" "+FacingBatches+" "+FacingTriangles;
    }
    internal bool GroundRingUploaded=>groundRing?.Uploaded??false;
    internal int VisibleTriangles,RejectedQuads;
    internal int BuiltThisFrame {get;private set;}
    internal int MaterialRevision {get;private set;}
    internal int SeasonOverride=-1;
    internal bool GroundMipmaps=true;
    internal int GroundMipDistance;
    internal bool ShowGroundMipBands {get=>mipBands.Enabled;set=>mipBands.Enabled=value;}
    internal int RenderSeason=>season;
    internal int SeasonAt(int month,int preview)=>TerrainTiles.Season(month,preview>=0?preview:forced);
    internal int BaseGroundSlot(GameState state,int x,int z)=>FloorStrips.BaseAt(state,data,x,z,0);
    internal int GroundSlot(GameState state,int x,int z)=>FloorStrips.BaseAt(state,data,x,z,0);
    internal Material GroundMaterial(int slot)=>mipBands.Select(slot,materials[slot]);
    internal bool SnowMaterial(int slot)=>(snowGroundMask&(1UL<<slot))!=0;
    internal static bool SnowTile(Town town,int x,int z)=>SnowWear.Covers(town,x,z);
    internal TerrainRenderer()
    {
        gallery=new TerrainWalls(soil);
        shadows=new ObjectShadows();
        var cfg=File.ReadAllBytes(ContentPaths.Asset("terrain.cfg"));if(cfg.Length!=4)throw new IOException("Invalid floor season config");forced=FloorStrips.Read(cfg,0);if(forced< -1||forced>3)throw new IOException("Invalid floor season");
        for(int i=0;i<materials.Length;i++)materials[i]=new Material{Cull=CullMode.Back,Lighting=LightingMode.Unlit};
        for(int i=0;i<poses.Length;i++)poses[i]=ScrollTransform;
    }
    public void Dispose()
    {
        if(disposed)return;
        if(GraphicsDevice.Default.IsFrameActive)throw new InvalidOperationException("Dispose terrain after EndFrame");
        // Finish any byte-only read before the discarded session loses its
        // final root. Model/texture creation never runs in this read's worker.
        if(pendingGround!=null){try{pendingGround.GetAwaiter().GetResult();}catch(Exception){if(!pendingGround.IsCompleted)throw;}pendingGround=null;}
        if(pendingFloor!=null){try{pendingFloor.GetAwaiter().GetResult();}catch(Exception){if(!pendingFloor.IsCompleted)throw;}pendingFloor=null;}
        CancelFloorReservations();
        // Session teardown is a blocking lifetime boundary, unlike ordinary
        // frame pumping. Drain only this archive's outstanding DMA ticket.
        while(archive!=null&&!archive.TryDispose()){}
        archive=null;
        for(int i=0;i<sections.Length;i++){sections[i]?.Dispose();sections[i]=null;}
        groundRing?.Dispose();groundRing=null;gallery.Dispose();oceanWaves.Dispose();
        Array.Clear(batch,0,batch.Length);batchCount=0;
        // Cloud/water effects borrow texture bindings, so retire them before
        // releasing the cache leases supplying their ground art.
        ReleasePaths();materials[TownPaths.Material].Texture=null;paths.Dispose();mipBands.Dispose();
        waterBump.Dispose();waterMaterial.Dispose();soil.Dispose();
        for(int i=0;i<textures.Length;i++)if(textures[i]!=null){TextureCache.Release(textures[i]!);textures[i]=null;}
        for(int i=0;i<materials.Length;i++){materials[i].Texture=null;materials[i].SecondaryTexture=null;}
        if(cachedTown!=null)ReleaseSnowMask(cachedTown);
        snowTransform=null;snowPoses=null;snowVisibility=null;snowCompleted=null;
        data=new byte[0];cachedTown=null;stream.Reset();disposed=true;
    }
    internal void Prepare(GameState state,int room,int month,VillagerShadows movingShadows,long deadline,bool cliffPreview=false)
    {
        // A previous coverage proof cannot authorize skipping this frame's
        // base while new masks, resources or diagnostic modes are pending.
        snowBaseCullReady=false;
        archiveState=state;
        if(archive!=null)archive.Memory=Memory;
        BuiltThisFrame=UrgentStages=0;
        waterMaterial.PrepareRoughOcean();
        // Only rough ocean needs the small dynamic wave patch.
        oceanWaves.Prepare(state,waterMaterial.RoughOcean,
            cliffPreview,waterMaterial.OceanTint(1));
        int next=SeasonAt(month,SeasonOverride);bool changed=next!=season;
        if((next!=3||state.Town.Traffic.SnowSuppressed)&&snowTransform!=null){
            if(!RetireWinterResources(state.Town)){snowMaskReady=false;return;}
        }
        if(changed){
            string name="floor-"+TerrainTiles.SeasonName(next);
            BeginFloorSeason(File.ReadAllBytes(ContentPaths.Asset(name+".bin")),next);
            if(FloorStrips.Read(data,4)==2)waterMaterial.SetTerrainTint(FloorStrips.Tint(data,FloorStrips.Read(data,24+TerrainTiles.Water*20)));
            snowGroundMask=0;
            if(next==3){
                // Geometry tags distinguish grass from pads sharing its tint.
                int grass=20+TerrainTiles.Grass*20;
                for(int variant=0;variant<FloorStrips.Read(data,grass);variant++)
                    snowGroundMask|=1UL<<FloorStrips.Read(data,grass+4+variant*4);
            }
        }
        SetWinterGroundTint(next==3&&state.Town.Traffic.SnowSuppressed);
        if(FloorGeometryChanged&&!floorGeometryRetired){
            // An old season's cache must not hold the headroom needed for the
            // new season's essential floor pages. Keep the rebuild pending
            // across byte-read frames, without creating the new cache yet.
            resetting=true;
            for(int i=0;i<sections.Length;i++){sections[i]?.Dispose();sections[i]=null;}
            stream.Reset();groundRing?.Dispose();groundRing=null;
            floorGeometryRetired=true;
        }
        if(FloorGeometryChanged){
            if(cachedTown!=null&&!ReleaseSnowMask(cachedTown))return;
            // Ordinary resets keep main's reusable cache. A denied essential
            // floor load may require that MEM1 back before the replacement bake.
            if(archive!=null&&Memory?.UnderPressure==true){
                if(!archive.TryDispose())return;archive=null;
            }
        }
        if(floorTexturesSuspended&&!RestoreFloorTextures(deadline))return;
        var traffic=state.Town.Traffic;
        traffic.UpdateSnow(season==3,!traffic.SnowSuppressed);
        if(traffic.Winter){
            if(snowTransform==null){
                float raised=(CylinderWorld.Radius+SnowHeight)/CylinderWorld.Radius;
                snowTransform=new Transform{Parent=ScrollTransform,LocalScale=new Vector3(1,raised,raised),LocalPosition=new Vector3(0,SnowHeight,0)};
                snowPoses=new Transform[poses.Length];for(int i=0;i<snowPoses.Length;i++)snowPoses[i]=snowTransform;
                snowVisibility=new SnowGroundVisibility();snowCompleted=CompleteSnowTicket;
            }
        }
        bool drawSnow=room==0&&traffic.Winter&&!mipBands.Enabled;
        if(!drawSnow&&(snowMaskPrepared||snowEdges!=null||snowEdgeRenderer!=null))snowMaskReady=ReleaseSnowMask(state.Town);
        if(cachedTown!=null&&cachedTown!=state.Town&&!ReleaseSnowMask(cachedTown)){
            snowMaskReady=false;
            return;
        }
        bool upgraded=AdvanceGroundTexture();
        // The completed task and package arrays are out of the upgrade frame.
        if(upgraded)AnimalTown.GameCube.NativeTexturePages.Collect();
        if(changed||upgraded){
            for(int source=0;source<textures.Length;source++)if(textures[source]!=null){
                var texture=textures[source]!.Pages[0];
                var wrap=FloorStrips.Read(data,4)==2&&source==0?TextureWrapMode.Repeat:TextureWrapMode.Mirror;
                texture.ConfigureSampler(wrap,wrap,TextureMinFilter.Linear,TextureMagFilter.Linear,0);
            }
        }
        // The cliff gallery draws its own meshes over either terrain path.
        // Toggling it must not replace the ground ring with a terrain archive.
        int flat=FloorStrips.Read(data,4)==2?FloorStrips.Read(data,24):-1;
        if(flat>=0&&FloorStrips.TextureSlot(data,flat)!=0)flat=-1;
        bool nextLegacy=RecreateMeshes||flat>=0;
        bool nextCliffVisibility=UseCliffVisibility(nextLegacy);
        bool invalid=resetting||legacy!=nextLegacy||FloorGeometryChanged||cachedTown!=state.Town||cachedTerrainVersion!=state.Town.TerrainVersion||flat!=SharedFlatMaterial||cliffVisibilityBuilt!=nextCliffVisibility;
        SharedFlatMaterial=flat;
        if(flat<0){groundRing?.Dispose();groundRing=null;}
        if(invalid){
            waterBump.Suspend();
            resetting=true;
            if(archive!=null){
                if(!legacy&&!nextLegacy){if(!archive.TryReset())return;}
                else{if(!archive.TryDispose())return;archive=null;}
            }
            for(int i=0;i<sections.Length;i++){sections[i]?.Dispose();sections[i]=null;}
            // Invalidate both complete sections and in-flight builders before
            // changing the bake policy. Ready remains false until the new
            // stream is presentable; switching off restores combined batches.
            stream.Reset();legacy=nextLegacy;cliffVisibilityBuilt=nextCliffVisibility;
            if(!legacy&&archive==null){archive=new TerrainArchive{Memory=Memory,Regional=true};archive.Reset();}
            if(cachedTown!=state.Town)ReleasePaths();
            cachedTown=state.Town;cachedTerrainVersion=state.Town.TerrainVersion;
            floorGeometrySeason=season;
            resetting=false;
        }
        if(GroundRingActive){if(groundRing==null)groundRing=new GroundRingRenderer();groundRing.Prepare(state,data,flat,invalid,SnowMaterial(flat));}
        var scroll=CylinderWorld.Scroll(0,state.Z);
        ScrollTransform.LocalPosition=new Vector3(0,scroll.Y,scroll.Z);
        ScrollTransform.LocalRotation=new Quaternion(scroll.HalfSin,0,0,scroll.HalfCos);
        if(!legacy){
            // Initial preparation may spend 12ms. Movement builds only nearby
            // regions under bounded grants, without uploading scratch meshes.
            archive!.WarmPrefetch=WarmTerrainPrefetch;
            PrepareArchive(state,deadline);
            if(drawSnow&&archive.Presentable){
                if(!PrepareSnowEdges(state,200)){snowEdgeReady=false;return;}
                snowEdgeReady=true;
                archive.GroundBounds(snowGroundMask,out int minZ,out int maxZ);
                snowMaskReady=PrepareSnowMask(state.Town,state.X,state.Z,minZ,maxZ);
                ArmSnowBaseCulling(state,cliffPreview);
            }
            shadows.Prepare(state);
            int work=0;while(work<8&&Clock.Timestamp<deadline){if(!movingShadows.Advance())break;work++;}
            while(work<8&&Clock.Timestamp<deadline){if(!shadows.Advance())break;work++;}
            gallery.PrepareGallery(state,this,cliffPreview);
            VisibleTriangles=gallery.Triangles+archive.Triangles+oceanWaves.Triangles;visibleGroundMask=archive.GroundMask;RejectedQuads=0;
            PreparePaths(state);
            return;
        }
        int steps=0;long selectAt=FrameProfile.Start();stream.Prepare(state.X,state.Z);
        shadows.Prepare(state);cliffs.Prepare(state.Town);
        FrameProfile.DetailEnd(0,selectAt);
        // Landscape readiness takes priority. Moving shadows use spare stages
        // after terrain. Masks publish first so an indivisible terrain stage
        // cannot consume their reservation. New receivers publish next frame.
        while(steps<8&&(steps==0||Clock.Timestamp<deadline)){
            if(!AdvanceSection(state))break;steps++;
        }
        // A brief CPU stall must not replace established travel with a loading
        // panel or a hole. Reserve enough stages for the currently missing
        // visible jobs: each has at most eleven stages, including uploads. A fixed
        // sixteen-stage cutoff could leave a hole after a starved diagonal turn.
        int repairs=stream.RepairStages;
        while(stream.Presentable&&stream.MissingVisible>0&&UrgentStages<repairs){if(!AdvanceSection(state))break;UrgentStages++;}
        while(steps<8&&Clock.Timestamp<deadline){if(!movingShadows.Advance())break;steps++;}
        while(steps<8&&Clock.Timestamp<deadline){if(!cliffs.Advance())break;steps++;}
        while(steps<8&&Clock.Timestamp<deadline){if(!shadows.Advance())break;steps++;}
        gallery.PrepareGallery(state,this,cliffPreview);
        VisibleTriangles=gallery.Triangles+oceanWaves.Triangles;RejectedQuads=0;visibleGroundMask=0;
        int snowMinZ=Town.Height,snowMaxZ=0;
        for(int i=0;i<stream.Count;i++)if(stream.Visible[i]){
            var section=sections[i]!;VisibleTriangles+=section.Triangles;
            visibleGroundMask|=section.GroundMask|section.Walls.GroundMask|section.Walls.LipMask;
            if(drawSnow&&(section.GroundMask&snowGroundMask)!=0&&stream.X[i]<Town.Width&&stream.X[i]+TerrainStream.Width>0){
                snowMinZ=Math.Min(snowMinZ,stream.Z[i]);
                snowMaxZ=Math.Max(snowMaxZ,stream.Z[i]+TerrainStream.Height);
            }
        }
        if(drawSnow&&stream.Presentable){
            if(!PrepareSnowEdges(state)){snowEdgeReady=false;return;}
            snowEdgeReady=true;
            if(GroundRingActive&&SnowMaterial(SharedFlatMaterial)){
                int ringMinZ=(int)Math.Floor(state.Z)-GroundRingPlan.Ahead;
                snowMinZ=Math.Min(snowMinZ,ringMinZ);
                snowMaxZ=Math.Max(snowMaxZ,ringMinZ+GroundRingPlan.Rows);
            }
            snowMaskReady=PrepareSnowMask(state.Town,state.X,state.Z,snowMinZ,snowMaxZ);
            ArmSnowBaseCulling(state,cliffPreview);
        }
        if(GroundRingActive){
            // Null proof restores all base indices immediately on a mask
            // change/failure or when the diagnostic/season disables culling.
            groundRing!.PrepareCoverage(snowBaseCullReady?snowVisibility:null,
                drawSnow&&snowEdgeReady&&snowMaskReady&&SnowMaterial(SharedFlatMaterial));
            // VisibleTriangles counts one geometry pass, not both snow and
            // base submissions. The GPU profile counts the actual draws.
            VisibleTriangles+=groundRing.SnowTriangles;
        }
        PreparePaths(state);
    }
    private void ArmSnowBaseCulling(GameState state,bool cliffPreview)
    {
        if(cliffPreview||RecreateMeshes||mipBands.Enabled||!snowMaskReady||!snowEdgeReady||
            snowTransform==null||snowPoses==null||snowEdges==null||snowVisibility==null)return;
        snowVisibility.Prepare(state.Town,snowEdges);
        snowRingX=(int)Math.Floor(state.X)-GroundRingPlan.Columns/2;
        snowRingZ=(int)Math.Floor(state.Z)-GroundRingPlan.Ahead;
        snowBaseCullReady=true;
    }
    private bool HideStreamBase(int x,int z)
    {
        if(!snowBaseCullReady||!snowMaskReady||!snowEdgeReady||mipBands.Enabled||snowVisibility==null)return false;
        // If a non-ring material borders the rolling ring, the snow used as
        // its occluder must also exist in the actual drawn ring window.
        const int halo=SnowGroundVisibility.Halo;
        if(GroundRingActive&&(x<snowRingX+halo||z<snowRingZ+halo||
            x+TerrainStream.Width+halo>snowRingX+GroundRingPlan.Columns||
            z+TerrainStream.Height+halo>snowRingZ+GroundRingPlan.Rows))return false;
        return snowVisibility.CoveredStreamCell(x,z);
    }
    private bool pathWasReady;
    private static readonly byte[] noPaths=new byte[0];
    private void ClearPathBindings(){for(int i=0;i<slots;i++)materials[i].SecondaryTexture=null;}
    private ulong PathMaterials()
    {
        ulong mask=0;
        for(int surface=0;surface<TerrainTiles.SurfaceCount;surface++){
            bool eligible=surface==TerrainTiles.Grass||surface==TerrainTiles.Dirt;
            for(int i=0;i<FloorStrips.Read(data,280)&&!eligible;i++){int p=FloorStrips.Records+i*28;int required=FloorStrips.Read(data,p+4);if(FloorStrips.Read(data,p)==surface&&(required==TerrainTiles.Grass||required==TerrainTiles.Dirt))eligible=true;}
            if(eligible){int at=20+surface*20;for(int v=0;v<FloorStrips.Read(data,at);v++)mask|=1UL<<FloorStrips.Read(data,at+4+v*4);}
        }
        return mask;
    }
    private void PreparePaths(GameState state)
    {
        bool demand=!legacy?archive!.HasPaths(state.Town):false;
        if(legacy)for(int i=0;i<stream.Count&&!demand;i++)if(stream.Visible[i]&&state.Town.Paths.Any(stream.X[i],stream.Z[i],TerrainStream.Width,TerrainStream.Height))demand=true;
        ClearPathBindings();if(!demand)mipBands.Forget(paths.Page);
        paths.Prepare(demand,materials[TownPaths.Material],null);
        bool ready=demand&&paths.Page!=null;
        if(NativePaths.Prepare(state.Town.Paths.Packed,state.Town.Traffic.Visits,ready?1:0,state.Town.Paths.Revision,state.Town.Traffic.OpacityRevision)!=1)throw new InvalidOperationException("Path mask native budget");
        if(ready){ulong mask=PathMaterials();if(!pathWasReady)DebugOverlay.WriteLine("PATH BLEND READY slots "+mask+" cells "+state.Town.Paths.Count);for(int i=0;i<slots;i++)if((mask&(1UL<<i))!=0){materials[i].SecondaryTexture=paths.Page;materials[i].SecondarySampler=materials[TownPaths.Material].Sampler;}}
        pathWasReady=ready;
        mipBands.Prepare(materials,slots,TownPaths.Material,GroundMipmaps,GroundMipDistance);
    }
    internal void ReleasePaths()
    {
        pathWasReady=false;
        ClearPathBindings();mipBands.Forget(paths.Page);
        if(NativePaths.Prepare(noPaths,noPaths,0,0,0)!=1)throw new InvalidOperationException("Path mask release failed");
        paths.Prepare(false,materials[TownPaths.Material],null);
    }
    internal void WarmCliffs(Town town,long deadline)
    {
        cliffs.Prepare(town);int steps=0;
        while(steps<8&&Clock.Timestamp<deadline){if(!cliffs.Advance())break;steps++;}
    }
    private bool AdvanceSection(GameState state)
    {
        if(stream.BuildSlot<0)return false;
        int building=stream.BuildSlot;long at=FrameProfile.Start();bool publishing=stream.InProgress(building)&&sections[building]!.Publishing;
        if(!stream.InProgress(building)){
            stream.Hold();if(sections[building]==null)sections[building]=new TerrainSection(soil,waterMaterial);
            else FrameProfile.RecycledSections++;
            sections[building]!.Begin(state,stream.X[building],stream.Z[building],Rows);
        }
        bool complete=sections[building]!.Advance(state,this,staging,data);geometryRevision++;BuiltThisFrame++;
        FrameProfile.DetailEnd(publishing?2:1,at);
        if(complete){at=FrameProfile.Start();stream.Complete();stream.Prepare(state.X,state.Z);FrameProfile.DetailEnd(0,at);}
        return true;
    }
    internal void AnimateShadows(double seconds,int month,int sunlight)=>clouds.Animate(seconds,TerrainTiles.Season(month,SeasonOverride>=0?SeasonOverride:forced),sunlight);
    internal bool CloudsEnabled=>clouds.Enabled;
    internal bool SetCloudsEnabled(bool enabled)=>clouds.SetEnabled(enabled);
    internal bool RoughOcean {get=>waterMaterial.RoughOcean;set=>waterMaterial.RoughOcean=value;}
    internal void Animate(double seconds)
    {
        long at=FrameProfile.Start();
        if(!FreezeMotion){waterMaterial.Animate(seconds);waterBump.Animate(seconds);oceanWaves.Update(seconds);}
        FrameProfile.DetailEnd(3,at);
    }
    internal void PrepareWaterOptics(float focusZ,int sunlight,int environmentRgb,bool outdoors,float playerHeight=0,int snowDarkness=11,int snowRimStrength=100,int snowRimSpread=100)
    {
        // The player is upright at focusZ in the already scrolled cylinder.
        // Publish scalars without another terrain/edge pass or staging array;
        // the native angular response ignores the retained camera arguments.
        if(snowTransform!=null&&!mipBands.Enabled&&outdoors)
            NativeShadows.SnowView((int)(focusZ*1000),(int)((CylinderWorld.CameraHeight+playerHeight)*1000),
                (int)(CylinderWorld.Radius*1000),(int)(CylinderWorld.CameraBack*1000),(int)(SnowHeight*1000),(int)(TerrainElevation.Height*1000),snowDarkness,snowRimStrength,snowRimSpread);
        bool visible=false;
        if(outdoors&&Ready){
            if(!legacy)visible=archive!.First(104)>=0;
            else for(int i=0;i<stream.Count;i++)
                if(stream.Visible[i]&&sections[i]!.Water.SurfaceMesh!=null){visible=true;break;}
        }
        // Freeze only holds wave time. View/capture validity and lighting must
        // still follow this frame, including inspection and split-AA parts.
        waterBump.Memory=Memory;
        var device=GraphicsDevice.Default;
        waterBump.Prepare(focusZ,sunlight,environmentRgb,visible,device.Width,device.Height);
    }
    // Called before essential residency pumps, including while Draw is loading.
    internal bool ReclaimWaterOptics()=>waterBump.ReclaimForPressure();
    private bool PrepareSnowEdges(GameState state,int guardBudgetUs=0)
    {
        if(snowEdges==null){
            int ticket=0,bytes=Town.Cells*2+TerrainArchivePlan.Count+512;
            if(!ReserveSnowMemory(bytes,Clock.Timestamp,out ticket))return false;
            try{snowEdges=new SnowEdges();CompleteSnowTicket(ticket);ticket=0;}
            catch(OutOfMemoryException){Memory?.AllocationFailed(bytes,Clock.Timestamp);return false;}
            finally{if(ticket!=0)Memory?.Cancel(ticket);}
        }
        long edgeAt=FrameProfile.Start();
        snowEdges.Prepare(state,data,snowGroundMask);
        FrameProfile.SlowUpdate("snow_edges",edgeAt);
        snowEdgeRenderer??=new SnowEdgeRenderer();snowEdgeRenderer.Begin();
        if(!legacy){
            for(int slot=0;slot<slots;slot++)if(SnowMaterial(slot))for(int i=archive!.First(slot);i>=0;i=archive.Next(i))if(archive.IsGroundStrip(i)){
                int section=archive.Section(i);
                if(snowEdges.EdgeRegions[section]!=0)snowEdgeRenderer.Include(TerrainArchivePlan.X(section),TerrainArchivePlan.Z(section),TerrainArchivePlan.Height);
            }
        }else for(int i=0;i<stream.Count;i++)if(stream.Visible[i])snowEdgeRenderer.Include(stream.X[i],stream.Z[i],TerrainStream.Height);
        int guardPages=0;
        if(!legacy&&archive!.Regional)for(int i=0;i<archive.GuardCount&&guardPages<SnowEdgeRenderer.GuardPages;i++){
            int section=archive.GuardSection(i);if(archive.DrawableRegion(section)||snowEdges.EdgeRegions[section]==0)continue;
            snowEdgeRenderer.Include(TerrainArchivePlan.X(section),TerrainArchivePlan.Z(section),TerrainArchivePlan.Height,false,i+1);guardPages++;
        }
        bool ready=snowEdgeRenderer.Prepare(state,snowEdges,Memory,snowCompleted!,long.MaxValue,guardBudgetUs,ReconcileMemory);snowHasEdges=snowEdgeRenderer.HasGeometry;return ready;
    }
    private void Add(Renderer renderer,Material material,Mesh? mesh,bool snow=false)
    {
        if(mesh==null)return;batch[batchCount++]=mesh;
        if(batchCount==batch.Length)Flush(renderer,material,snow);
    }
    private void Flush(Renderer renderer,Material material,bool snow=false)
    {if(batchCount==0)return;renderer.DrawMeshes(batch,snow?snowPoses!:poses,material,0,batchCount);batchCount=0;}
    private void AddArchive(Renderer renderer,Material material,int kind,bool snow=false)
    {
        for(int i=archive!.First(kind);i>=0;i=archive.Next(i)){
            bool strip=archive.IsGroundStrip(i);
            if(snow&&!strip)continue;
            // Only level, uninterrupted snow pages may omit their hidden base.
            // Caps, walls, mixed terrain, paths and diagnostic passes remain.
            if(!snow&&strip&&snowBaseCullReady&&snowMaskReady&&snowEdgeReady&&!mipBands.Enabled&&
                snowVisibility!=null&&SnowMaterial(kind)&&snowVisibility.Covered(archive.Section(i)))continue;
            Add(renderer,material,archive.Mesh(i),snow);
        }
        Flush(renderer,material,snow);
    }
    // The bed, rocks and sea are ordinary depth-writing geometry. Inland
    // water is submitted separately after every opaque world object so its
    // tint overlays submerged geometry without hiding bridge decks or banks.
    private void DrawArchiveWaterOpaque(Renderer renderer)
    {
        AddArchive(renderer,waterMaterial.BedMaterial,108);
        if(waterBump.CaptureReady){
            // The capture deliberately excludes dry rock caps, land, bridges
            // and actors. Full rocks are drawn normally after the copy.
            waterBump.Scope(1);
            try{AddArchive(renderer,waterMaterial.RockMaterial,109);}
            finally{waterBump.Scope(0);}
            waterBump.Capture();
        }
        AddArchive(renderer,waterMaterial.RockMaterial,109);
        AddArchive(renderer,waterMaterial.OceanSurface,107);
        oceanWaves.Draw(renderer,waterMaterial.OceanSurface,ScrollTransform);
    }
    private void DrawLegacyWaterOpaque(Renderer renderer)
    {
        for(int i=0;i<stream.Count;i++)if(stream.Visible[i])Add(renderer,waterMaterial.BedMaterial,sections[i]!.Water.Bed.BedMesh);
        Flush(renderer,waterMaterial.BedMaterial);
        if(waterBump.CaptureReady){
            waterBump.Scope(1);
            try{
                for(int i=0;i<stream.Count;i++)if(stream.Visible[i])Add(renderer,waterMaterial.RockMaterial,sections[i]!.Water.Bed.RocksMesh);
                Flush(renderer,waterMaterial.RockMaterial);
            }finally{waterBump.Scope(0);}
            waterBump.Capture();
        }
        for(int i=0;i<stream.Count;i++)if(stream.Visible[i])Add(renderer,waterMaterial.RockMaterial,sections[i]!.Water.Bed.RocksMesh);
        Flush(renderer,waterMaterial.RockMaterial);
        for(int i=0;i<stream.Count;i++)if(stream.Visible[i])Add(renderer,waterMaterial.OceanSurface,sections[i]!.Water.OceanMesh);
        Flush(renderer,waterMaterial.OceanSurface);
        oceanWaves.Draw(renderer,waterMaterial.OceanSurface,ScrollTransform);
    }
    internal void DrawWater(Renderer renderer)
    {
        NativeShadows.Scope(legacy?3:0);
        waterBump.Scope(2);
        try{
            if(!legacy)AddArchive(renderer,waterMaterial.Surface,104);
            else{
                for(int i=0;i<stream.Count;i++)if(stream.Visible[i])Add(renderer,waterMaterial.Surface,sections[i]!.Water.SurfaceMesh);
                Flush(renderer,waterMaterial.Surface);
            }
        }finally{waterBump.Scope(0);NativeShadows.Scope(0);}
        if(!legacy)AddArchive(renderer,waterMaterial.Foam,105);
        else{
            for(int i=0;i<stream.Count;i++)if(stream.Visible[i])Add(renderer,waterMaterial.Foam,sections[i]!.Water.FoamMesh);
            Flush(renderer,waterMaterial.Foam);
        }
    }

    private void DrawGround(Renderer renderer,bool snow,CliffVisibility view=default)
    {
        for(int drawSlot=0;drawSlot<=slots;drawSlot++){
            int slot=drawSlot==slots?TownPaths.Material:drawSlot;
            ulong mask=1UL<<slot;
            if((visibleGroundMask&mask)==0||(snow&&!SnowMaterial(slot)))continue;
            if(!legacy){AddArchive(renderer,GroundMaterial(slot),slot,snow);continue;}
            for(int i=0;i<stream.Count;i++)if(stream.Visible[i]){
                var section=sections[i]!;
                if((section.GroundMask&mask)!=0&&(snow||!SnowMaterial(slot)||!HideStreamBase(stream.X[i],stream.Z[i])))
                    Add(renderer,GroundMaterial(slot),section.GroundMesh(slot),snow);
                if(!snow&&(section.Walls.GroundMask&mask)!=0)Add(renderer,GroundMaterial(slot),section.Walls.GroundMesh(slot));
                // Keep cap and lip submissions adjacent under the existing
                // material/shadow scope. Never cull the caps with the lips.
                if(!snow&&(section.Walls.LipMask&mask)!=0){
                    var lip=section.Walls.LipMesh(slot);
                    if(lip!=null){
                        CliffCullResult result=section.Walls.LipCull(slot,view);
                        LipDraws.Count(section.Walls.LipTriangles(slot),result);
                        if(result==CliffCullResult.Visible){
                            if((section.Walls.GroundMask&mask)!=0)SplitLipExtraDraws++;
                            Add(renderer,GroundMaterial(slot),lip);
                        }
                    }
                }
            }
            Flush(renderer,GroundMaterial(slot),snow);
        }
    }

    internal void Draw(Renderer renderer,Transform parent,int room,CliffVisibility view=default)
    {
        SoilDraws=LipDraws=default;SplitLipExtraDraws=0;
        if(room!=0||!CliffBatchSplitEnabled||mipBands.Enabled||!Ready)view=default;
        waterBump.Begin();
        if(legacy){
            DrawLegacyWaterOpaque(renderer);
            for(int i=0;i<stream.Count;i++)if(stream.Visible[i]){
                var walls=sections[i]!.Walls;
                var mesh=walls.SoilMesh;
                if(mesh==null)continue;
                CliffCullResult result=walls.SoilCull(view);
                SoilDraws.Count(walls.SoilTriangles,result);
                if(result==CliffCullResult.Visible)Add(renderer,soil.Material,mesh);
            }
            Flush(renderer,soil.Material);
        }else{
            DrawArchiveWaterOpaque(renderer);
            AddArchive(renderer,soil.Material,106);
        }
        NativeShadows.Scope(mipBands.Enabled?6:1);
        try{
            if(GroundRingActive)groundRing!.Draw(renderer,GroundMaterial(SharedFlatMaterial),ScrollTransform,
                !snowBaseCullReady||!snowMaskReady||!snowEdgeReady||mipBands.Enabled);
            DrawGround(renderer,false,view);
            if(snowTransform!=null&&!mipBands.Enabled&&(visibleGroundMask&snowGroundMask)!=0){
                NativeShadows.Scope(4);
                DrawGround(renderer,true);
            }
            if(snowTransform!=null&&!mipBands.Enabled&&GroundRingActive&&SnowMaterial(SharedFlatMaterial)){
                NativeShadows.Scope(5); // The ring spans multiple detailed shadow pages.
                groundRing!.Draw(renderer,GroundMaterial(SharedFlatMaterial),snowTransform!,true);
            }
            if(snowTransform!=null&&!mipBands.Enabled&&snowEdgeReady&&snowEdgeRenderer!=null){NativeShadows.Scope(7);snowEdgeRenderer.Draw(renderer,ScrollTransform);}
        }finally{NativeShadows.Scope(0);}
        gallery.Draw(renderer,ScrollTransform,this);
    }
}
