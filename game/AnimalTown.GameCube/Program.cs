using System;
using System.IO;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Memory;
using Dolphin.Diagnostics;
using Dolphin.Timing;
using Dolphin.Audio;
using Hypercube;

internal static class Program
{
    // Keep the GX layout fixed across title returns, even if a menu changes
    // the setting before the first town loads.
    private static int bootPreloadKiB;
    private static int Main()
    {
        RuntimeOptions.Service=FrameProfile.Service;
        AnimalTown.Jobs.JobMemory.ReclaimTemporaryText=ReclaimJobText;
        DebugOverlay.PerformanceVisible=false;
        DebugOverlay.WriteLine("AnimalTown "+BuildInfo.Version);
        ContentBootstrap.Initialize();
        if(NativeRenderProbe.Indexed(1)!=1||NativeRenderProbe.Batch(1)!=1)
            throw new InvalidOperationException("GX indexed and batched rendering required");
        RuntimeOptions.Load();
        VillagerTints.Load();
        SaveCards.Initialize();
        var config=DevConfigStorage.Load();
        bootPreloadKiB=config.TexturePreloadKiB;
        NativeMemory.SetMem1(config.Mem1Enabled);
        DevConfigStorage.ApplyGlobal(config);
        var options=UserOptionsStorage.Load();VideoOptions.Load(options);
        StartupSplash.Run();
        while(true){
            bool start=TitleScreen.Run(config,options,out var selectedTown,out bool saveConfig);
#if ANIMALTOWN_ONLINE_PLAY
            if(TitleScreen.RestoreRequested)CloudRestore.Run();
            else
#endif
            if(start)RunTown(config,selectedTown,saveConfig);
            else return 0;
            // The entire prior town frame must unwind, including its session,
            // before title resources or a second full mailbox are loaded.
            LoadingScreen.Finish();TextureCache.TrimUnused();
            AnimalTown.GameCube.NativeTexturePages.Collect();
        }
    }
    private static void RunTown(DevConfig config,StartupTown? selectedTown,bool saveConfig)
    {
        DebugOverlay.WriteLine("ANIMALTOWN TOWN LOAD BEGIN");
        FrameProfile.Checkpoint(1);
        var session=TownSession.Load(selectedTown);LoadingScreen.Finish();
        if(session==null)return;
        if(saveConfig&&!session.Damaged)LoadingScreen.Save(()=>DevConfigStorage.Save(config));
#if ANIMALTOWN_ONLINE_PAIRING
        if(TitleScreen.LinkRequested){
            if(!session.State.Town.Jobs.Initialized){
                TownDataStorage.Status="Open the town and use Save & Quit before linking.";
                return;
            }
            OnlinePairing.Run(session);
            return;
        }
#endif
        DebugOverlay.WriteLine("ANIMALTOWN TOWN LOAD READY");
        FrameProfile.Checkpoint(2);
        try{
#if ANIMALTOWN_ONLINE_PLAY
            DebugOverlay.WriteLine("ANIMALTOWN ONLINE RECOVERY BEGIN");
            if(!OnlinePlay.Recover(config,session))return;
            DebugOverlay.WriteLine("ANIMALTOWN ONLINE RECOVERY READY");
#else
            if(session.OnlineRecoveryRequired){
                var recoveryFont=UiFont.FromSystem();
                try{while(true){LoadingScreen.Draw("Keep this home card.\nFinish the online return using an online-enabled build.\nA / B: return to title",recoveryFont);RuntimeOptions.Wait();Controller.Update();var recoveryPad=Controller.GetState(0);if(recoveryPad.A.WasPressed||recoveryPad.B.WasPressed)return;}}
                finally{LoadingScreen.Finish();recoveryFont.Release();}
            }
#endif
            DebugOverlay.WriteLine("ANIMALTOWN PROFILE PICKER BEGIN");
            if(!ProfilePicker.Run(session,config))return;
            session.State.Town.Traffic.ResetSnowForTownEntry();
            if(session.Draft!=null&&!OnboardingFlow.Run(config,session))return;
            while(true){
                int action=RunSession(config,session);
                if(session.NpcVisitCheckpointPending)session.CommitNpcVisitCheckpoint();
                if(action==TownGame.NpcVisitCheckpointRestart)continue;
#if ANIMALTOWN_ONLINE_PAIRING
                if(action==TownGame.OnlinePairingRestart){
#if ANIMALTOWN_ONLINE_PLAY
                    if(!OnlinePlay.Run(config,session))break;
                    if(session.Flight.Phase==FlightPhase.Cruise)LoadingScreen.BeginFlight(session.Flight.Direction);
#else
                    OnlinePairing.Run(session);
#endif
                    continue;
                }
#endif
                if(action!=TownGame.TravelRestart&&action!=TownGame.TravelQuit)break;
                if(session.Flight.Phase==FlightPhase.Cruise)LoadingScreen.BeginFlight(session.Flight.Direction);
                if(!session.CompleteTravel()&&!OfflineTravelRecovery.Run(session,session.TravelError))break;
                if(action==TownGame.TravelQuit&&!session.State.Visiting)break;
            }
        }finally{session.DiscardDraft();}
    }
    private static void ReclaimJobText()=>AnimalTown.GameCube.NativeTexturePages.Collect();
    internal static int RunSession(DevConfig config,TownSession session)
    {
        LoadingScreen.Draw();TextureCache.TrimUnused();
        AnimalTown.GameCube.NativeTexturePages.Collect();
        var clock=new TownClock();clock.Update(NativeCalendar.ReadClock());
        session.RefreshVisitors((clock.CivilDay+10957L)*86400+clock.MinuteOfDay*60+NativeCalendar.ReadSecond());
        DebugOverlay.WriteLine("ANIMALTOWN TITLE RELEASED native bytes "+GraphicsDevice.Default.NativeBytes);
        DebugOverlay.WriteLine("ANIMALTOWN GAME START");
        DebugOverlay.WriteLine("ANIMALTOWN ARAM INIT BEGIN");
        if(!Aram.Initialize(2*1024*1024))throw new InvalidOperationException("Audio ARAM reservation failed");
        DebugOverlay.WriteLine("ANIMALTOWN ARAM INIT READY");
        LoadingScreen.Pulse();
        DebugOverlay.WriteLine("ANIMALTOWN GAME CONSTRUCT BEGIN");
        FrameProfile.Checkpoint(3);using var game=new TownGame(config,session);FrameProfile.Checkpoint(4);
        DebugOverlay.WriteLine("ANIMALTOWN GAME CONSTRUCT READY");
        AnimalTown.GameCube.NativeTexturePages.Collect();
        try{
            TownMusic.Start(clock.TownDay);
#if ANIMALTOWN_TMEM_GAME
            game.PinTownTextures(bootPreloadKiB);
#endif
            long previous=Clock.Timestamp;double accumulator=0;
            while(true)
            {
#if ANIMALTOWN_ONLINE_PLAY
                if(session.Online!=null)NativeFrame.OnlineProbe(1);
#endif
                FrameProfile.Begin();long loading=FrameProfile.Start();game.AdvanceLoading();FrameProfile.End(2,loading);
                game.AdvanceResidency();
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
                game.RecordMemoryContext();
#endif
                long simulation=FrameProfile.Start();
                long now=Clock.Timestamp;game.ObserveTextureFrame(now,now-previous);
                accumulator+=(now-previous)/1000000.0;previous=now;if(accumulator>.1334)accumulator=.1334;
#if ANIMALTOWN_ONLINE_PLAY
                if(session.Online!=null)NativeFrame.OnlineProbe(2);
#endif
                Controller.Update();var pad=Controller.GetState(0);game.Input(pad);if(FrameProfile.InputConsumed)pad=default;
#if ANIMALTOWN_ONLINE_PLAY
                if(session.Online!=null)NativeFrame.OnlineProbe(3);
                long onlineAt=FrameProfile.BeginOnline();
                try{game.OnlineFrame(pad);}finally{FrameProfile.EndOnline(onlineAt);}
                if(session.Online!=null)NativeFrame.OnlineProbe(4);
                if(session.Online!=null&&(!session.Online.Connected||session.Online.ReturnRequested||session.Online.ControlRequested!=0))return TownGame.OnlinePairingRestart;
#endif
#if ANIMALTOWN_ONLINE_PAIRING
                if(game.OnlinePairingRequested)return TownGame.OnlinePairingRestart;
#endif
                if(game.TravelRestartRequested)return game.ExitToTitle?TownGame.TravelQuit:TownGame.TravelRestart;
                if(game.ExitToTitle)return OnboardingFlow.ToTitle;
                if(session.NpcVisitCheckpointPending)return TownGame.NpcVisitCheckpointRestart;
                if(game.NextSetup!=0)return game.NextSetup;
                // Setup and preview scopes have returned before gameplay starts.
                // Their disposed views/snapshots cannot remain stack roots here.
                game.ReleaseIntro();
                while(accumulator>=1.0/30){
                    if(game.Saving)game.StepSaveAnimation();
                    else if(!game.StepHelipadFlight())game.Step(pad);
                    if(game.TravelRestartRequested)return TownGame.TravelRestart;
                    accumulator-=1.0/30;
                }
#if ANIMALTOWN_ONLINE_PLAY
                if(session.Online!=null)NativeFrame.OnlineProbe(5);
#endif
                FrameProfile.End(0,simulation);game.Draw();
#if ANIMALTOWN_ONLINE_PLAY
                if(session.Online!=null)NativeFrame.OnlineProbe(6);
#endif
                game.AdvanceResidency(afterDraw:true);
#if ANIMALTOWN_ONLINE_PLAY
                if(session.Online!=null)NativeFrame.OnlineProbe(7);
#endif
                long delay=FrameProfile.Start();RuntimeOptions.Wait();FrameProfile.End(13,delay);game.RecordFrame();
#if ANIMALTOWN_ONLINE_PLAY
                if(session.Online!=null)NativeFrame.OnlineProbe(8);
#endif
            }
        }catch(Exception error){DebugOverlay.WriteLine("ANIMALTOWN SESSION FAILED "+error.Message);throw;}
        finally{TownMusic.Stop();FrameProfile.CancelFrame();}
    }
}

internal sealed partial class TownGame : IDisposable,Hypercube.GameCube.IFrameScene
{
    private GameState state;
    private readonly TownSession session;
    private bool releaseIntro,disposed;
    internal int NextSetup {get;private set;}
    internal bool ExitToTitle {get;private set;}
    private readonly ModelResidency modelResidency=new ModelResidency();
    private readonly VisualMemoryCoordinator visualMemory=new VisualMemoryCoordinator();
    private readonly WorldObjectCandidates objectCandidates=new WorldObjectCandidates();
    private readonly VillagerModelLod modelLod;
    private readonly StartupModelAdmission startupAdmission;
    private bool trimmedForPressure;
    private bool modelSceneReady=true,terrainExitReady=true,snowExitReady,outdoorModelLookahead;
    private int requestedUv=-1;
    private readonly VisualResidencyBudget residencyBudget=new VisualResidencyBudget();
    private float residencyX=float.NaN,residencyZ;
    private int residencySpace=-1,residencyFailures;
    private long playerStillSince,spaceChangedAt;
    private readonly TownClock townClock=new TownClock();
    private readonly FloatingClockHud clockHud;
    private HudFade clockFade;
    private bool playerRunning;
    private readonly TownLights townLights=new TownLights();
    private readonly DevConfig debugConfig;
    private readonly RenderDebugOptions renderDebug=new RenderDebugOptions();
    private readonly VillagerAttentionRenderer attention=new VillagerAttentionRenderer();
    private readonly FallLeafWake foliage=new FallLeafWake();
    private readonly RainRenderer rain=new RainRenderer();
    private readonly VisitEdgeRenderer visitEdges=new VisitEdgeRenderer();
    private readonly ActorFrameVisibility actorVisibility=new ActorFrameVisibility();
    private readonly AnimationFrameClock animationClock=new AnimationFrameClock(BuildingWorld.Actors);
    private readonly bool[] hasIdleClip=new bool[VillagerSpecies.Count];
    private readonly bool[] visualOverrides=new bool[BuildingWorld.Actors],visualIdle=new bool[BuildingWorld.Actors],visualAnimated=new bool[BuildingWorld.Actors];
    private readonly bool[] restartClips=new bool[BuildingWorld.Actors];
    private readonly int[] appliedClips=new int[BuildingWorld.Actors];
    private float desiredPlayerSpeed=1.05f,appliedPlayerSpeed=1.05f;
    private readonly VillagerJourney villagers=new VillagerJourney();
    private readonly InteriorCamera indoorCamera=new InteriorCamera();
    private readonly Camera indoorView=new Camera(CylinderWorld.CameraFieldOfView,0,.1f,64);
    private readonly BuildingRenderer buildings;
    private readonly ShopInterior shopInterior=new ShopInterior();
    private readonly FurnitureModels furnitureModels=new FurnitureModels();
    private int room {get=>state.Space;set=>state.Space=value;}
    private readonly bool[] villagersMoving=new bool[Town.NpcActorCount];
    private readonly GraphicsDevice device=GraphicsDevice.Default;
    private readonly Renderer renderer=new Renderer(GraphicsDevice.Default,128);
    private readonly Camera camera=new Camera(CylinderWorld.CameraFieldOfView,0,CylinderWorld.Near,CylinderWorld.Far);
    private bool observedCamera;
    private int observedRoom;
    private float observedPlayerX,observedPlayerZ,observedEyeX,observedEyeY,observedEyeZ,observedTargetX,observedTargetY,observedTargetZ;
    private uint observedNpcDraw,observedPendingNpcDraw,observedRemoteDraw;
    private readonly Draw2D ui;
    private readonly UiFont font,strongFont;
    private readonly UiAtlasBacking headings=new UiAtlasBacking();
    private UiFont headingFont=null!;
    private readonly PocketIcons itemIcons=new PocketIcons();
    private readonly Transform worldRoot=new Transform(),transform=new Transform(),identity=new Transform();
    private readonly TerrainRenderer terrain;
    private readonly VillagerShadows villagerShadows;
    private readonly int[] visibleTrees=new int[LowPolyTrees.Capacity];
    private readonly LowPolyTrees trees;
    private readonly DroppedItemRenderer droppedItems=new DroppedItemRenderer();
    private readonly UiShapes uiShapes=new UiShapes();
    private readonly MapBackground mapBackground=new MapBackground();
    private readonly RunningMinimap runningMinimap=new RunningMinimap();
    private readonly MenuNavigation menuNavigation=new MenuNavigation();
    private readonly DaylightLocationMenu daylightMenu=new DaylightLocationMenu();
    private readonly BuildingPrompt buildingPrompt=new BuildingPrompt();
    private readonly WrappedText dialogueText=new WrappedText(41),itemTitleText=new WrappedText(14),saveStatusText=new WrappedText(48);
    private string wrappedDialogue="";
    private int actionWidthItem=-1,actionWidthRoom=-1,actionWidthCount=-1;
    private string actionWidthTitle="";
    private float actionWidth,actionRotateOffset;
    private readonly RenderQueue actorQueue=new RenderQueue(BuildingWorld.Actors,BuildingWorld.Actors);
    private readonly Transform[] modelPoses=new Transform[16];
    private readonly BoxBatch boxes;
    private int modelUsed,loadingIndex,startupWaitingSpecies=-1;
    private Task<Model>? loadingModel;
    private bool resourcesReady,loadingFailed,loadingBuildingsStarted,loadingBuildingsReady,loadingTerrainStarted,loadingTerrainReady;
    private string loadingLabel="Preparing town assets";
    private float cachedPlayerHeight;
    private float profiledX=float.NaN,profiledZ;
    private string profileNativeLabel="",profileShadowLabel="";
    private int profileLabelFrames=30;

    private readonly Material plain=new Material{Cull=CullMode.Back,Lighting=LightingMode.Unlit};
    private readonly Model[] models=new Model[VillagerSpecies.Count];
    private readonly ModelInstance?[] actors=new ModelInstance?[BuildingWorld.Actors];
    private readonly string[] modelNames=VillagerSpecies.Models;
    private readonly Mesh cube;
    private readonly byte[] banner,icon;
    private readonly Sound? syllable;
    private readonly DialogueVoice dialogueVoice;
    private readonly SaveIndicator saveIndicator=new SaveIndicator();
    private MenuCardSave? pendingSave;
    private int saveFrames;
    private long saveStarted,saveEnded;
    internal bool Saving=>pendingSave!=null;
    private string screen="world",message="",speaker="AnimalTown",saveStatus="Not saved";
    private bool returnToMenu;
    private int returnMenuTab,returnMenuSelection;
    partial void RetireSnowResources()
    {
        rain.RetireSnow();
        if(!terrain.RetireWinterResources(state.Town))throw new InvalidOperationException("Seasonal snow release failed");
        AnimalTown.GameCube.NativeTexturePages.Collect();
    }
    private int selected,slot,rotation,tick,day,month,menuTab,faceX,faceZ=-1,typeAt,voiceTick;
    private int moveClip=-1;
    private long sessionStart;
    private float facingYaw=3.1415927f;
    private bool loaded,relocate,damagedSave;
    // Keep the cursor on the starter plot's safe doorway landing, including
    // the southern town edge. Larger gardens retain the existing view offset.
    internal static int PlotCursorDepth(GameState state)=>Math.Min(6,state.HomePlotHeight(state.ActiveProfile));
    private int PlotX=>(int)state.X-3;
    private int PlotZ=>(int)state.Z-PlotCursorDepth(state);
    private static readonly string[] plotSizeHelp={"Your home and garden need 7 x 5 tiles.","Your home and garden need 9 x 7 tiles.","Your home and garden need 11 x 9 tiles.","Your home and garden need 13 x 11 tiles.","Your home and garden need 15 x 13 tiles."};
    private bool CanChoosePlot(out string reason)
    {
        if(!state.CanPlaceHouse(PlotX,PlotZ,out reason))return false;
        if(relocate&&!godMode&&state.Wallet<50000){reason="Save up 50,000 before moving your home.";return false;}
        reason="A lovely spot! Trees in the way will be cleared.";return true;
    }
    private static readonly bool batchedDrawing=true;
    private bool godMode=false; // TownGame lifetime only; never written to saves or DevConfig.
    private int uvDebug;
    private bool cliffPreview;
    private int waterInspection;
    private int buildingInspection;
    private const int SettingsTab=5,TestingTab=6;
    // Stable IDs keep hidden/retired controls out of both debug menus.
    private const int SeasonPreviewOption=18,TimePreviewOption=39;
    private const int ProfilingModeOption=41,ExportProfileOption=42,VillagerVisualOption=44,CloudsOption=45,VillagerMipOption=49,VillagerTintOption=51;
    private const int TextureFreeTreesOption=52,TextureFreeBuildingsOption=53,CliffVisibilityOption=55;
    private bool villagerLodTint;
    private const int SnowDarknessOption=46,SnowRimStrengthOption=47,SnowRimSpreadOption=48,SnowEnabledOption=50;
    private bool debugConfigDirty,textureFreeTreesSaved=true,textureFreeBuildingsSaved=true,cliffVisibilitySaved=true;
    private static readonly int[] testingOptions={0,2,3,11,16,17,SnowEnabledOption,35,SeasonPreviewOption,TimePreviewOption,19,SnowDarknessOption,SnowRimStrengthOption,SnowRimSpreadOption,21,DevConfig.TexturePreloadOption,22,23,34,CliffVisibilityOption,36,37,38,31,32,ProfilingModeOption,ExportProfileOption,VillagerVisualOption,CloudsOption,VillagerMipOption,VillagerTintOption,TextureFreeTreesOption,TextureFreeBuildingsOption,AttentionFovOption,DevConfig.Mem1Option};
    private readonly int[] cloudMemory=new int[NativeMemory.SnapshotLength];
    private void SetClouds(bool enabled)
    {
        int before=NativeMemory.Read(cloudMemory)==1?cloudMemory[0]:-1;
        if(!terrain.SetCloudsEnabled(enabled)){saveStatus="Cloud change unavailable: not enough memory.";return;}
        int after=NativeMemory.Read(cloudMemory)==1?cloudMemory[0]:-1;
        visualMemory.Sample(Clock.Timestamp,true);
        DebugOverlay.WriteLine("ANIMALTOWN CLOUDS enabled "+(terrain.CloudsEnabled?1:0)+" cloud_bytes "+NativeShadows.Stats(18)+" before_free "+before+" after_free "+after+" libc_free "+cloudMemory[1]+" arena_free "+cloudMemory[2]+" failures "+cloudMemory[3]+" winter "+(state.Town.Traffic.Winter?1:0)+" minimum_free "+visualMemory.MinimumFreeBytes+" samples "+visualMemory.MemorySamples+" pressure "+(visualMemory.Pressure.UnderPressure?1:0));
    }
    private static readonly string[] groundMipLabels={"0","1"};
    private static int TestingOption(int row)=>testingOptions[row];
    private static readonly string[] tabs=HeadingAtlas.Tabs;
    internal TownGame(DevConfig config,TownSession session)
    {
        this.session=session;releaseIntro=session.Draft==null;
        // Font batches contain at most 128 quads / 768 vertices. Canvas fills
        // flush automatically; retained panel geometry has its own native mesh.
        ui=new Draw2D(device,new Draw2DOptions{Width=640,Height=480,VertexCapacity=1024,SpriteCapacity=UiFont.BatchCapacity});
        font=UiFont.FromSystem();strongFont=font;clockHud=new FloatingClockHud(font);cube=Cube();
        boxes=new BoxBatch(renderer,cube);for(int i=0;i<modelPoses.Length;i++)modelPoses[i]=new Transform{Parent=worldRoot};
        for(int i=0;i<appliedClips.Length;i++)appliedClips[i]=-2;
        LoadingScreen.Pulse();
        transform.Parent=worldRoot;identity.Parent=worldRoot;
        banner=File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3"));icon=File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3"));
        DebugOverlay.WriteLine("ANIMALTOWN GAME UI READY");
        sessionStart=Clock.Timestamp;
        state=session.State;
        ReadCalendar();
        debugConfig=config;
        loaded=session.Loaded;damagedSave=session.Damaged;saveStatus=session.Status;day=Math.Max(day,state.Town.Day);month=Math.Max(month,state.Town.Month);
        BuildingCatalog.Configure(File.ReadAllBytes(ContentPaths.Asset("buildings.bin")));
        LoadingScreen.Pulse();
        screen=session.Draft!=null?"plot":"world";
        if(session.ResumeNpcVisitSaveMenu){screen="menu";menuTab=SettingsTab;selected=0;session.ResumeNpcVisitSaveMenu=false;}
        if(session.Draft!=null&&!session.PreviewStarted){
            DebugOverlay.WriteLine("ANIMALTOWN INITIAL PLOT BEGIN");
            FindStartingPlot();session.PreviewStarted=true;
            DebugOverlay.WriteLine("ANIMALTOWN INITIAL PLOT READY");
        }
        facingYaw=state.Facing;
        PlayerMovement.Target((float)Math.Sin(facingYaw),(float)Math.Cos(facingYaw),out faceX,out faceZ);
        InitializeJobs();
        currentRelease=new AnimalTown.Jobs.ReleasePost(BuildInfo.Version,BuildInfo.ReleaseSummary,BuildInfo.ReleaseNoticeMarkdown);
        priorReleases=BuildInfo.ReleaseHistory;
        releaseNoticeUnseen=currentRelease.Summary.Length!=0&&JobsLive&&!state.Visiting&&
            !state.Town.Jobs.HasSeenReleaseNote(currentRelease.Version);
        if(session.Draft==null&&!state.IsOnlineProjection){
            state.Rollover(day,month);
            kobanDuty.Tick(state,false,false);
        }
        if(room==0&&state.HousePlaced&&!state.CanWalk(state.X,state.Z,0))state.MoveToHouseEntrance();
        DebugOverlay.WriteLine("ANIMALTOWN WORLD RENDERERS BEGIN");
        buildings=new BuildingRenderer(worldRoot,actorVisibility.Occlusion){
            InteriorView=indoorCamera,
            Plans=new BuildingMemoryCatalog(File.ReadAllBytes(ContentPaths.Asset(BuildingMemoryCatalog.FileName)))
        };
        buildings.SetTextureFree(config.TextureFreeBuildings);
        trees=new LowPolyTrees(worldRoot);terrain=new TerrainRenderer{GroundTexture64=UserOptionsStorage.Current.GroundTexture64,CliffVisibilityRequested=config.EnableCliffVisibility};
        villagerShadows=new VillagerShadows(state.IsOnlineProjection?2:1);
        trees.SetTextureFree(config.TextureFreeTrees);
        buildings.Memory=visualMemory.Pressure;modelResidency.Memory=visualMemory.Pressure;
        trees.Memory=visualMemory.Pressure;droppedItems.Memory=visualMemory.Pressure;
        terrain.Memory=visualMemory.Pressure;
        terrain.ReconcileMemory=visualMemory.ReconcileCompleted;
        modelLod=new VillagerModelLod(models,actors,modelResidency){Memory=visualMemory.Pressure};
        modelTextures.Memory=visualMemory.Pressure;
        startupAdmission=new StartupModelAdmission(visualMemory.Pressure);
        DebugOverlay.WriteLine("ANIMALTOWN WORLD RENDERERS READY");
        if(NativeShadows.Init(GroundShadow.Atlas(),VillagerShadowPatch.Texture(),CloudShadowPattern.Texture())!=1)throw new InvalidOperationException("Shadow union native budget");
        uvDebug=config.Values[2]|config.Values[3]<<1;
        weather.RainEnabled=config.Values[16]!=0;weather.RoughOceanWhenRaining=config.Values[17]!=0;
        renderDebug.SetSeason(config.Values[SeasonPreviewOption]-1);
        renderDebug.ForceAttention=config.Values[19]!=0;
        renderDebug.GroundMipmaps=config.Values[22]!=0;for(int i=0;i<config.Values[23];i++)renderDebug.AdjustGroundMipDistance(1);
        renderDebug.ShowGroundMipBands=config.Values[DevConfig.GroundMipBandsIndex]!=0;
        ApplySnowSettings();
        terrain.FreezeMotion=config.Values[24]!=0;terrain.RecreateMeshes=config.Values[25]!=0;
        DebugOverlay.WriteLine("ANIMALTOWN GAME AUDIO BEGIN");
        syllable=LoadSyllable();
        dialogueVoice=new DialogueVoice(syllable);
        DebugOverlay.WriteLine("ANIMALTOWN GAME AUDIO READY");
    }
    private static Sound? LoadSyllable()
    {
        var pcm=new byte[512];
        for(int i=0;i<pcm.Length;i++)pcm[i]=(byte)(128+(i%24<12?25:-25)*(pcm.Length-i)/pcm.Length);
        try{
            var clip=AramSound.TryCreatePcm8(pcm,16000);
            if(clip!=null){
                clip.Volume=.12f;
                DebugOverlay.WriteLine("ANIMALTOWN DIALOGUE DIRECT DSP bytes "+clip.LengthBytes+" native "+clip.NativeBytes);
            }
            return clip;
        }catch(System.IO.IOException){return null;}
        catch(InvalidOperationException){return null;}
    }
    private void FindStartingPlot()
    {
        var draft=session.Draft!;int best=int.MaxValue,bx=15,bz=35;
        int width=state.HomePlotWidth(state.ActiveProfile),height=state.HomePlotHeight(state.ActiveProfile),depth=PlotCursorDepth(state);
        for(int z=1;z<=Town.Height-height;z++)for(int x=1;x<=Town.Width-width;x++){
            int distance=(x-15)*(x-15)+(z-35)*(z-35);
            if(distance>=best||!draft.CanPlaceHome(x,z,out _)||!state.CanWalk(x+3.5f,z+depth+.5f,0))continue;
            // Favor an unobstructed first view without removing garden trees.
            for(int i=0;i<state.Town.GroundCount;i++){
                var g=state.Town.Ground[i];
                if(IsTree(g)&&Math.Abs(g.X+.5f-(x+3.5f))<3&&g.Z+.5f>z+depth&&g.Z+.5f<z+depth+6)distance+=10000;
            }
            if(distance<best){best=distance;bx=x;bz=z;}
        }
        if(best<int.MaxValue){state.X=bx+3.5f;state.Z=bz+depth+.5f;}
    }
    private void OnboardingInput(ControllerState p)
    {
        // Do not load setup imagery beside the resident town. RunSession
        // disposes this renderer and unwinds before the next view is created.
        if(p.B.WasPressed){NextSetup=OnboardingFlow.ToLook;return;}
        if(p.A.WasPressed&&session.Draft!.PlaceHome(PlotX,PlotZ)){
            state.Facing=facingYaw;NextSetup=OnboardingFlow.ToReview;
        }
    }
    internal void ReleaseIntro()
    {
        if(!releaseIntro||!resourcesReady||room==0&&!terrain.Ready)return;
        if(session.Flight.Phase==FlightPhase.Cruise){
            if(!LoadingScreen.FlightFinished())return;
            session.Flight.Land();
            DebugOverlay.WriteLine("ANIMALTOWN FLIGHT LAND "+state.Town.Seed);
        }
        LoadingScreen.Finish();
        TextureCache.TrimUnused();AnimalTown.GameCube.NativeTexturePages.Collect();
        if(session.Draft!=null||OnboardingUi.LiveViews!=0||
           TextureCache.SourceBytesContaining(ContentPaths.Asset("picker-"))!=0||
           TextureCache.SourceBytesContaining(ContentPaths.Asset("wordmark.dndtex"))!=0)
            throw new InvalidOperationException("Onboarding resources survived gameplay transition");
        releaseIntro=false;
        DebugOverlay.WriteLine("ANIMALTOWN ONBOARDING RELEASED native bytes "+device.NativeBytes);
    }
    public void Dispose()
    {
        if(disposed)return;
        if(device.IsFrameActive)throw new InvalidOperationException("Dispose the town after EndFrame");
        disposed=true;
        // An exceptional frame must not abandon the card or dispose state
        // while the worker is still using it. Normal exits finish via Input.
        if(pendingSave!=null){
            while(!pendingSave.Completed)NativeFrame.Service();
            FinishSave(resume:false);
        }
        SaveCards.WaitForMaintenance();
#if ANIMALTOWN_ONLINE_PLAY
        townHealth?.Dispose();
        if(session.Online!=null)NativeFrame.OnlineProbe(50);
#endif
        LoadingScreen.Finish();ReleaseChatEntry();ReleaseLetterEntry();CloseMailbox();ClearChatPresentation();
        dialogueVoice.Stop();syllable?.Dispose();
        Model? unadopted=null;
        loadingCancellation?.Cancel();
        while(loadingModel!=null&&!loadingModel.IsCompleted)NativeFrame.Service();
        if(loadingModel!=null){try{unadopted=loadingModel.GetAwaiter().GetResult();}catch(Exception){if(!loadingModel.IsCompleted)throw;}loadingModel=null;}
        loadingCancellation?.Dispose();loadingCancellation=null;
        modelTextures.Dispose();
        modelLod.Dispose();
#if ANIMALTOWN_ONLINE_PLAY
        if(session.Online!=null)NativeFrame.OnlineProbe(51);
#endif
        modelResidency.Stop();
#if ANIMALTOWN_ONLINE_PLAY
        if(session.Online!=null)NativeFrame.OnlineProbe(52);
#endif
#if ANIMALTOWN_ONLINE_PLAY
        DisposeOnlineActors();NativeFrame.OnlineProbe(53);
#endif
        for(int i=0;i<actors.Length;i++){actors[i]?.Dispose();actors[i]=null;}
        ReleaseKobanOfficer();
        ReleaseShopkeeper();
        visualSwap?.Dispose();visualSwap=null;
        if(unadopted!=null&&Array.IndexOf(models,unadopted)<0)unadopted.Dispose();
        for(int i=0;i<models.Length;i++){models[i]?.Dispose();models[i]=null!;}
        startupAdmission.Cancel();
        jobScene.Dispose();attention.Dispose();rain.Dispose();foliage.Dispose();trees.Dispose();droppedItems.Dispose();shopInterior.Dispose();furnitureModels.Dispose();buildings.Dispose();terrain.Dispose();fences.Dispose();helipad.Dispose();
        saveIndicator.Dispose();clockHud.Dispose();uiShapes.Dispose();mapBackground.Dispose();cube.Dispose();ui.Dispose();
        font.Release();
        headingFont?.Release();
        itemIcons.Dispose();
        headings.Dispose();
        NativeRenderProbe.Uv(0);
        NativeWorldDiagnostics.PrepareEdges(0);
        if(NativeShadows.Shutdown()!=1)throw new InvalidOperationException("Shadow shutdown failed");
        TextureCache.TrimUnused();
#if ANIMALTOWN_ONLINE_PLAY
        if(session.Online!=null)NativeFrame.OnlineProbe(54);
#endif
    }
    internal void AdvanceLoading()
    {
        if(resourcesReady||loadingFailed)return;
        try{
            visualMemory.Sample(Clock.Timestamp);
            if(room==0)terrain.WarmCliffs(state.Town,Clock.Timestamp+1000);
            if(!loadingTerrainReady){
                if(!loadingTerrainStarted){loadingTerrainStarted=true;DebugOverlay.WriteLine("ANIMALTOWN STARTUP TERRAIN BEGIN");}
                loadingLabel="Preparing landscape";
                if(room==0&&!PrepareStartupTerrain())return;
                // The helper has returned and its scratch-building frames have
                // unwound. Collect now; the next frame starts the compact kit.
                AnimalTown.GameCube.NativeTexturePages.Collect();
                loadingTerrainReady=true;
                DebugOverlay.WriteLine("ANIMALTOWN STARTUP TERRAIN READY native bytes "+device.NativeBytes);
                return;
            }
            if(room!=0&&!terrain.SuspendOutdoorCache())return;
            if(!loadingBuildingsReady){
                // Admit the compact kit before large species packages occupy MEM1.
                if(!loadingBuildingsStarted){loadingBuildingsStarted=true;DebugOverlay.WriteLine("ANIMALTOWN BUILDINGS LOAD BEGIN");}
                ConfigureBuildingDemand();
                ReclaimBuildingMemory();
                bool complete=buildings.AdvanceLoading(state,villagers.Doors);loadingLabel=buildings.LoadingLabel;if(!complete)return;
                buildings.Begin(villagers.Doors);
                for(int actor=0;actor<BuildingWorld.Actors;actor++){
                    if(actor>0&&!state.NpcPresent(actor-1))continue;
                    var location=BuildingWorld.Location(state,actor);if(location.Space.IsTown)continue;int building=BuildingWorld.Building(location.Space.Value);
                    if(!buildings.Ready(state.BuildingTypes[building])){BuildingWorld.Entrance(state,building,out float rx,out float rz);BuildingWorld.SetLocation(state,actor,new ActorLocation(0,rx,rz+1,0));saveStatus="A home is unavailable; its occupants are outside.";}
                }
                loadingBuildingsReady=true;
                DebugOverlay.WriteLine("ANIMALTOWN BUILDINGS LOAD READY");
                return;
            }
            if(!AuditSceneryOnly)
            {
                PrepareActorDemand();modelResidency.Require(state,villagers.Doors,Clock.Timestamp,uvDebug!=0||requestedUv>=0);
                // Ordinary outdoor NPCs finish behind the live world, including
                // the first view. Rooms and inspectors still wait for all actors.
                if(!ForegroundVillagersReady){
                    PumpVillagerAssets(Clock.Timestamp+2000);
                    if(!ForegroundVillagersReady)return;
                }
                if(!PrepareStartupResidency())return;
                if(actors[0]==null)throw new InvalidOperationException("Selected player model was not prepared");
                if(uvDebug!=0&&!modelResidency.AllReady)return;
                // UV regions require the fully loaded model set. Enabling them in
                // the constructor would leave an empty cache and hide the actors.
                if(uvDebug!=0&&NativeRenderProbe.Uv(uvDebug)!=uvDebug){uvDebug=0;saveStatus="UV preview unavailable: not enough memory.";}
            }
            // Home selection needs its heading on the first frame. Finish
            // that synchronous disc read before background models can seek
            // on the same drive, then account for the font in their budget.
            if(screen=="plot"){
                PrepareMenuTextures(Clock.Timestamp);
                visualMemory.Sample(Clock.Timestamp,true);
            }
            resourcesReady=true;
            DebugOverlay.WriteLine("BUILDINGS READY native bytes "+buildings.ResidentBytes);
            int populationMask=1<<state.Species,populationActors=1;
            for(int npc=0;npc<Town.NpcActorCount;npc++)if(state.NpcPresent(npc)){populationMask|=1<<state.NpcSpecies(npc);populationActors++;}
            DebugOverlay.WriteLine("ANIMALTOWN MODEL POPULATION mask "+populationMask+" actors "+populationActors);
            DebugOverlay.WriteLine("ANIMALTOWN READY "+BuildInfo.Version+" native bytes "+device.NativeBytes);
        }catch(Exception error){loadingFailed=true;loadingLabel="Could not load town assets. Restart with a valid disc.";DebugOverlay.WriteLine("ANIMALTOWN ASSET LOAD FAILED "+error.Message+" required species "+modelResidency.RequiredSpeciesCount);}
    }
    private int StartupInstanceCount(int species,int actorMask=-1)
    {
        if(actorMask<0)actorMask=modelResidency.RequiredActors;
        int count=species==state.Species?1:0;
        for(int npc=0;npc<Town.NpcActorCount;npc++)if((actorMask&(1<<(npc+1)))!=0&&state.NpcPresent(npc)&&state.NpcSpecies(npc)==species)count++;
        return count;
    }
    private bool AdoptStartupModel(int species)
    {
        Model? model=null;var staged=new ModelInstance?[Town.NpcActorCount];ModelInstance? player=null;
        try{
            model=loadingModel!.GetAwaiter().GetResult();loadingModel=null;
            startupAdmission.Validate(model);
            if(species==state.Species)VillagerEyes.Prepare(VillagerSpecies.Appearance(species),model);
            ModelStartup.RetainSelected(state.Species,species,model);
            for(int npc=0;npc<Town.NpcActorCount;npc++)if((loadingActors&modelResidency.ImminentInstanceActors&(1<<(npc+1)))!=0&&state.NpcPresent(npc)&&state.NpcSpecies(npc)==species)
                staged[npc]=model.CreateInstance(ModelMemoryPlan.MaximumInstanceBytes);
            player=ModelStartup.ReservePlayer(state.Species,species,model);
        }catch(Exception error){
            for(int npc=0;npc<staged.Length;npc++)staged[npc]?.Dispose();
            player?.Dispose();model?.Dispose();loadingModel=null;
            if(!startupAdmission.Fail(error,Clock.Timestamp))throw;
            DebugOverlay.WriteLine("ANIMALTOWN STARTUP MODEL RETRY "+species+": "+error.Message);return false;
        }
        // Publish a complete shared-species cohort before releasing admission.
        modelResidency.Register(species,model,Clock.Timestamp);models[species]=model;
        int instanceBytes=player?.NativeBytes??0;
        for(int npc=0;npc<staged.Length;npc++)if(staged[npc]!=null){actors[npc+1]?.Dispose();actors[npc+1]=staged[npc];instanceBytes+=staged[npc]!.NativeBytes;restartClips[npc+1]=true;appliedClips[npc+1]=-2;}
        if(player!=null)actors[0]=player;
        modelResidency.RecordWarmPeak(species,instanceBytes);startupAdmission.Complete();
        hasIdleClip[species]=model.TryGetAnimation("Idle",out _);
        for(int npc=0;npc<staged.Length;npc++)if(staged[npc]!=null){
            attention.Register(npc,staged[npc]!);
            if(model.TryGetAnimation("Walking",out _))animationClock.Step(npc+1,0,false);
        }
        if(player!=null){
            moveClip=-1;animationClock.Reset(0);appliedClips[0]=-2;
            DebugOverlay.WriteLine("ANIMALTOWN PLAYER MODEL READY "+species+" "+modelNames[species]);
        }
        return true;
    }
    private bool PrepareStartupResidency(int nextLoadPeak=0)
    {
        long now=Clock.Timestamp;
        return modelResidency.PrepareStartup(state,villagers.Doors,loadingIndex,now,now+1000,
            uvDebug!=0||requestedUv>=0,nextLoadPeak);
    }
    private bool PrepareStartupTerrain(long deadline=0)
    {
        // Called only for an outdoor view or an explicitly requested exit.
        UpdateWeather();terrain.RoughOcean=weather.RoughOcean(0);terrain.SeasonOverride=renderDebug.SeasonOverride;
        terrain.GroundMipmaps=renderDebug.GroundMipmaps;terrain.GroundMipDistance=renderDebug.GroundMipDistance;terrain.ShowGroundMipBands=renderDebug.ShowGroundMipBands;
        // Indoor actors have height zero; this selects the outdoor town cache.
        RenderView.Prepare(state.X,state.Z,TerrainElevation.At(state.Town,state.X,state.Z));
        terrain.BakeWorkDeadline=deadline;
        try{terrain.Prepare(state,0,month,villagerShadows,deadline>0?deadline:Clock.Timestamp+2000,cliffPreview);}
        finally{terrain.BakeWorkDeadline=0;}
        return terrain.Ready;
    }
    private void ReclaimBuildingMemory()
    {
        if(buildings.BlockedBytes>0&&terrain.ReclaimGrowth())visualMemory.Sample(Clock.Timestamp,true);
    }
    private bool buildingRecovery;
    private string? waitStage;
    private int waitBytes,waitAvailableKiB;
    private long blockedSince=-1,lastBlocked,refreshWaitText;
    private string? waitText;
    private void DrawLoading(string? stage=null,bool landscape=false)
    {
        FrameProfile.SceneState(landscape?2:1);
        var memory=visualMemory.Pressure;
        long now=Clock.Timestamp;
        bool buildingStage=stage=="Loading buildings"||stage==null&&loadingBuildingsStarted&&!loadingBuildingsReady;
        buildingRecovery=buildingStage&&!loadingFailed&&!Saving&&buildings.TimedOut(now);
        if(buildingRecovery){
            string action="B: title (unsaved play lost)";
#if ANIMALTOWN_ONLINE_PLAY
            if(session.Online!=null)action="B: leave online play";
#endif
            if(waitText==null||waitBytes!=-1||waitStage!=buildings.LoadingLabel){
                waitStage=buildings.LoadingLabel;waitBytes=-1;
                waitText="Low memory. Retrying.\n"+waitStage+"\n"+action;
            }
            LoadingScreen.Draw(waitText,font);
            return;
        }
        int blocked=buildingStage?buildings.BlockedBytes:memory.BlockedBytes(now);
        string label=buildingStage?buildings.LoadingLabel:stage??loadingLabel;
        if(!loadingFailed&&blocked>0){
            // Brief gaps between allocator backoff and the next retry should
            // not restart the delay on every failed attempt.
            if(blockedSince<0||now-lastBlocked>500000)blockedSince=now;
            lastBlocked=now;
            if(now-blockedSince>=1500000){
                int availableKiB=memory.SpendableBytes/1024;
                if(waitText==null||waitStage!=label||waitBytes!=blocked||now>=refreshWaitText&&waitAvailableKiB!=availableKiB){
                    waitAvailableKiB=availableKiB;
                    waitStage=label;waitBytes=blocked;
                    refreshWaitText=now+1000000;
                    waitText="Waiting for memory\n"+label+"\nNeed "+(1+(blocked-1)/1024)+" KiB / "+availableKiB+" KiB available";
                    DebugOverlay.WriteLine("ANIMALTOWN MEMORY WAIT "+label+" need "+blocked+" available "+memory.SpendableBytes+" reserved "+memory.ReservedBytes);
                    if(stage=="Loading villagers"){
                        DebugOverlay.WriteLine("ANIMALTOWN VILLAGER WAIT room "+room+" crossing "+villagers.Doors.Busy(0)+
                            " playerReady "+ActorAssetsReady(0)+" file "+loadingSpecies+" transfer "+modelResidency.PendingSpecies+" required "+modelResidency.RequiredActors);
                        for(int i=0;i<models.Length;i++)if(modelResidency.Required(i)&&!modelResidency.Ready(i))
                            DebugOverlay.WriteLine("ANIMALTOWN MISSING MODEL "+modelNames[i]+" rank "+modelResidency.Priority(i)+" restore peak "+modelResidency.RestorePeak(i));
                    }
                }
                LoadingScreen.Draw(waitText,font);
                return;
            }
        }else if(now-lastBlocked>500000){blockedSince=-1;waitText=null;}
#if ANIMALTOWN_ONLINE_PLAY
        if(reviewUi!=null){reviewUi.DrawReviewLoading();return;}
#endif
        if(loadingFailed)LoadingScreen.Draw("Could not load town assets.\n"+(session.Draft!=null||session.Flight.Active?"B: return to the title.":"Restart with a valid disc."),font);
        else LoadingScreen.Draw();
    }
    private bool AuditSceneryOnly
    {
        get
        {
#if ANIMALTOWN_ONLINE_PLAY
            // The read-only audit camera renders the attendant and scenery without actor packages.
            return auditOfficerAttempted || reviewUi?.PhotographingPostcard == true;
#else
            return false;
#endif
        }
    }
    // Two opportunities per presented frame overlap DMA with drawing.
    // Executable work shares one millisecond after demand/sampling. All actual
    // preparation, including that bookkeeping, is charged to preparation telemetry.
    internal void AdvanceResidency(bool afterDraw=false)
    {
        if(!resourcesReady)return;
        long at=Clock.Timestamp;
        bool exiting=villagers.Doors.PlayerExiting;
        // Reclaim before sampling headroom and admitting outdoor scenery.
        if(exiting&&!AuditSceneryOnly)modelTextures.ResetForExit(at);
#if ANIMALTOWN_ONLINE_PLAY
        if(!afterDraw)PrepareOnlineActors(at,false);
#endif
        if(!afterDraw){
            RefreshResidencyDemand(at);
            PrepareKobanOfficer(at);
            PrepareShopkeeper(at);
        }
        // Draw publishes one final camera mask; both residency opportunities
        // consume it instead of repeating visibility collection.
        visualMemory.Sample(at);
        if(!afterDraw){
            ReclaimBuildingMemory();
            if(buildings.TimedOut(at)&&villagers.Doors.Busy(0)&&!villagers.Doors.Actors[0].Committed){
                villagers.Doors.Cancel(0);exiting=false;
                ConfigureBuildingDemand();
                buildings.PrepareDemand(state,villagers.Doors,at,true);
                RefreshResidencyDemand(at);
            }
        }
        if(terrain.ReclaimWaterOptics())visualMemory.Sample(Clock.Timestamp,true);
        long deadline=residencyBudget.Begin(afterDraw);
        var crossing=villagers.Doors.Actors[0];
        snowExitReady=false;
        visualMemory.Prepare(state,villagers.Doors,room==0||exiting||outdoorModelLookahead,
            trees,droppedItems,buildings,at,deadline);
        if(visualMemory.Pressure.UnderPressure){
            if(!trimmedForPressure){uiShapes.Trim();if(screen!="map"&&!(room==0&&runningMinimap.Opacity>0))mapBackground.Dispose();trimmedForPressure=true;visualMemory.Sample(Clock.Timestamp,true);}
        }else trimmedForPressure=false;
        if(room==0||exiting||outdoorModelLookahead){
            // Required building adoption above can complete a reservation
            // before startup/exit terrain requests its essential snow owners.
            visualMemory.ReconcileCompleted();
            float x=state.X,z=state.Z;
            if(room!=0){if(exiting){x=crossing.Destination.X;z=crossing.Destination.Z;}else BuildingWorld.Entrance(state,BuildingWorld.Building(room),out x,out z);}
            if(!Saving&&(room==0||exiting)&&waterInspection!=0){
                float savedX=state.X,savedZ=state.Z;
                try{state.X=x;state.Z=z;WaterInspection.Focus(state,waterInspection);x=state.X;z=state.Z;}
                finally{state.X=savedX;state.Z=savedZ;}
            }
            int allowance=Math.Min(500,residencyBudget.Remaining);
            if(!Saving&&exiting&&!terrain.ArchiveReady){
                float savedX=state.X,savedZ=state.Z;
                try{state.X=x;state.Z=z;terrainExitReady=PrepareStartupTerrain(deadline);}
                finally{state.X=savedX;state.Z=savedZ;}
            }else terrainExitReady=terrain.PrepareOutdoorResidency(x,z,Clock.Timestamp+allowance,room!=0,afterDraw&&room==0);
            if(room!=0&&exiting&&terrainExitReady&&state.Town.Traffic.Winter&&!renderDebug.ShowGroundMipBands)
                snowExitReady=terrain.PrepareSnowForExit(state.Town,x,z);
        }else if(!villagers.Doors.Busy(0)&&at-spaceChangedAt>=2000000){
            terrainExitReady=terrain.SuspendOutdoorCache()&&!terrain.CacheSuspended;
        }
        if(afterDraw&&room!=0&&state.Town.Traffic.Winter&&!villagers.Doors.Busy(0))terrain.ReleaseSnowMask(state.Town);
        // The rolling outdoor renderer can present a complete view without an archive.
        bool terrainReady=terrain.ArchiveReady||(room==0&&terrain.Ready);
        bool allowDemotion=session.Draft==null&&(terrainReady||visualMemory.Pressure.UnderPressure)&&(room==0||at-playerStillSince>=ModelResidency.IdleDelayUs)&&
            !villagers.Doors.Busy(0)&&requestedUv<0&&uvDebug==0;
        // Required scenery wins over an NPC that may appear after restoration.
        // Share the same grant, but offer exterior guards their opportunity
        // before an indivisible model step can consume the remaining credit.
        visualMemory.PrepareOptionalBuildings(state,villagers.Doors,buildings,Clock.Timestamp,deadline,
            !terrainExitReady||!SceneVillagersReady);
        if(!AuditSceneryOnly)
        {
            try{PumpVillagerAssets(deadline);}
            catch(Exception error){loadingFailed=true;resourcesReady=false;loadingLabel="Could not load town assets. Restart with a valid disc.";DebugOverlay.WriteLine("ANIMALTOWN ASSET LOAD FAILED "+error.Message);return;}
            modelResidency.Pump(at,allowDemotion,deadline);
            modelLod.Pump(Clock.Timestamp,deadline);
            PumpVillagerVisuals(deadline);
        }
        int changedActors=modelLod.ConsumeChangedActors();
#if ANIMALTOWN_ONLINE_PLAY
        PrepareOnlineActors(Clock.Timestamp,true);
#endif
        for(int actor=1;actor<actors.Length;actor++)if((changedActors&(1<<actor))!=0){restartClips[actor]=true;appliedClips[actor]=-2;if(actors[actor]!=null)attention.Register(actor-1,actors[actor]!);}
        if(!AuditSceneryOnly&&!exiting)PumpVillagerTextures(deadline,NeededVillagersReady&&loadingModel==null&&
            modelResidency.PendingSpecies<0&&modelLod.PendingSpecies<0&&!(visualSwap?.Loading??false)&&!buildings.RequiredWorkPending&&
            (room!=0||terrainExitReady)&&!villagers.Doors.Busy(0)&&uvDebug==0&&requestedUv<0);
        residencyBudget.End();
        if(modelResidency.Failures!=residencyFailures){residencyFailures=modelResidency.Failures;TextureCache.TrimUnused();}
        if(requestedUv>=0&&modelResidency.AllReady&&modelLod.FullReady&&(visualSwap?.FullReady??true)){int next=requestedUv;requestedUv=-1;ApplyUv(next);}
        modelSceneReady=room==0||buildings.ReadyForSpace(state,room)&&RoomVillagersReady;
        UpdatePortalReadiness();
        FrameProfile.Add(2,Clock.Timestamp-at);
    }
    private void RefreshResidencyDemand(long now)
    {
        if(state.X!=residencyX||state.Z!=residencyZ||room!=residencySpace){
            playerStillSince=now;residencyX=state.X;residencyZ=state.Z;
            if(room!=residencySpace){
                // Release the previous view before sampling headroom, even when
                // the new scene still needs a loading frame before DrawScene.
                if(TownShop.IsShop(residencySpace)&&!TownShop.IsShop(room))shopInterior.Dispose();
                if(room!=0&&screen!="map")mapBackground.Dispose();
                spaceChangedAt=now;residencySpace=room;
            }
        }
        // Outdoor resources are requested by an explicit crossing, never proximity.
        outdoorModelLookahead=false;
        modelResidency.RequireForView(state,villagers.Doors,now,waterInspection,uvDebug!=0||requestedUv>=0,outdoorModelLookahead?0:-1);
        modelLod.Paused=uvDebug!=0||loadingModel!=null&&modelResidency.Priority(loadingSpecies)==0||!modelResidency.ReadyForScene;
        modelLod.Require(state,actorVisibility,uvDebug!=0||requestedUv>=0,villagers.Doors);
        RequireVillagerVisuals();
        modelSceneReady=room==0||buildings.ReadyForSpace(state,room)&&RoomVillagersReady;
        UpdatePortalReadiness();
    }
    private void ConfigureBuildingDemand()
    {
        buildings.TerrainOcclusion=room==0&&terrain.Ready;
        buildings.PreviewRequired=session.Draft!=null;
    }
    private void UpdatePortalReadiness()
    {
        var doors=villagers.Doors;
        for(int actor=0;actor<BuildingWorld.Actors;actor++){
            if(!doors.Busy(actor)||actor>0&&!state.NpcPresent(actor-1)){doors.ResourcesReady[actor]=true;continue;}
            var crossing=doors.Actors[actor];
            if(actor==0)doors.ResourcesReady[actor]=NeededVillagersReady&&buildings.ReadyForSpace(state,crossing.Destination.Space.Value)&&
                buildings.ReadyForSpace(state,room)&&modelLod.FullForSpace(state,doors,crossing.Destination.Space.Value)&&
                modelLod.FullForSpace(state,doors,room)&&VillagerVisualsFullForSpace(crossing.Destination.Space.Value)&&
                VillagerVisualsFullForSpace(room)&&(!crossing.Destination.Space.IsTown||terrainExitReady&&(room==0||!state.Town.Traffic.Winter||renderDebug.ShowGroundMipBands||snowExitReady));
            else doors.ResourcesReady[actor]=(modelResidency.RequiredActors&(1<<actor))==0||ActorAssetsReady(actor);
        }
    }
    private void ApplyUv(int next)
    {
        if(NativeRenderProbe.Uv(next)==next)uvDebug=next;
        else Say("UV display","Not enough memory to prepare UV regions. The current view is unchanged.");
    }
    // Gameplay saves require this explicit menu action. The profile picker's
    // separately confirmed Delete action also commits, via TownSession.
    private void SaveFromMenu(bool quit=false,Action? afterTravelSave=null)
    {
        if(Saving)return;
        if(!SaveCards.Enabled)saveStatus="Saving is disabled for this session. Restart to choose a card.";
        else if(damagedSave)saveStatus="Damaged saves preserved. Use another card.";
        else{
            state.Facing=facingYaw;
            try{
                pendingSave=new MenuCardSave(state,banner,icon,quit,afterTravelSave);
                saveFrames=0;saveStarted=Clock.Timestamp;saveEnded=0;
                screen="saving";
                return;
            }catch(Exception error){SaveFailed(error,"start",afterTravelSave!=null);}
        }
        if(afterTravelSave!=null&&!quit){travelStatus=saveStatus;screen="travel-menu";}
    }

    private void SaveFailed(Exception error,string phase,bool travel)
    {
        string detail=error.Message??"Native save error (no message)";
        if(detail.Length>64)detail=detail.Substring(0,61)+"...";
        saveStatus=phase=="close"?"Could not close the memory card. Try saving again.":
            (travel?"Trip save failed: ":"Save failed: ")+detail;
        DebugOverlay.WriteLine("SAVE ERROR: "+phase+" (code "+NativeCalendar.CardError()+"): "+detail);
    }

    private void FinishSave(bool resume=true)
    {
        var save=pendingSave!;
        if(!save.Completed)return;
        pendingSave=null;saveEnded=Clock.Timestamp;
        screen=save.AfterTravelSave!=null&&!save.Quit?"travel-menu":"menu";
        try{saveStatus=save.Finish(saveFrames);}
        catch(Exception error){
            SaveFailed(error,save.Phase,save.AfterTravelSave!=null);
            if(save.AfterTravelSave!=null&&!save.Quit)travelStatus=saveStatus;
            return;
        }
        // ARAM transfers and card maintenance share one background worker.
        // Restore Settings first so the first frame back never waits behind
        // card maintenance. Quit, travel and disposal skip this menu.
        try{
            if(resume&&!save.Quit&&save.AfterTravelSave==null)PrepareMenuTextures(Clock.Timestamp);
        }finally{save.QueueMaintenance(banner,icon);}
        if(!resume)return;
        ExitToTitle=save.Quit;
        if(save.AfterTravelSave!=null)save.AfterTravelSave();
        // The separate NPC visit check uses the application-only card manager.
        else session.QueueNpcVisitCheckpoint(JobNow,banner,icon,save.Quit);
    }

    // Consume the normal 30 Hz ticks without changing any saved fields or
    // accumulating a burst of gameplay updates when the card finishes.
    internal void StepSaveAnimation()
    {
        for(int i=0;i<actors.Length;i++)animationClock.Step(i,animationClock.Clip(i),true);
    }
    private void Say(string name,string text){ClearChatPresentation();if(!jobWritingDialogue)ResetJobConversation();dialogueVoice.Begin();voiceTick=0;returnToMenu=screen=="menu"&&(menuTab==SettingsTab||menuTab==TestingTab||godMode&&menuTab==2);if(returnToMenu){returnMenuTab=menuTab;returnMenuSelection=selected;}speaker=name;message=text;wrappedDialogue=dialogueText.Get(text);typeAt=0;screen="dialogue";}
    private bool Press(ControllerState p)=>p.A.WasPressed;
    private bool EditingSettings=>SettingsOpen||screen=="menu"&&menuTab==TestingTab||
        screen==VillagerVisualScreen||screen==DaylightLocationMenu.Screen||
        screen=="dialogue"&&returnToMenu&&(returnMenuTab==SettingsTab||returnMenuTab==TestingTab);
    internal void Input(ControllerState p)
    {
        long stamp=Clock.Timestamp;
        keyboard.Poll((int)Math.Clamp((stamp-lastKeyboard)/1000,0L,100L));lastKeyboard=stamp;
        string previousScreen=screen;
        if(!keyboard.Connected)physicalDraft=null;
        bool editing=EditingSettings;
        HandleInput(p);
        if(previousScreen!=screen){keyboard.Input.CancelRepeat();recall=-1;}
        bool nowEditing=EditingSettings;
        if(editing!=nowEditing){
            // The SDK panel covers the lower rows of the settings lists.
            // Pause sampling here and start a fresh window back in gameplay.
            if(!nowEditing&&!Saving)SaveMenuSettings();
            DebugOverlay.PerformanceVisible=!nowEditing&&debugConfig.SdkPerformanceOverlay;
        }
    }
    private void HandleInput(ControllerState p)
    {
        if(Saving){FinishSave();return;}
        if(buildingRecovery&&buildings.TimedOut(Clock.Timestamp)){
            if(p.B.WasPressed){
#if ANIMALTOWN_ONLINE_PLAY
                if(session.Online!=null){session.Online.ReturnRequested=true;return;}
#endif
                if(session.Flight.Active)session.Flight.Cancel();
                ExitToTitle=true;
            }
            return;
        }
        // Input can open and close a UI between 30 Hz movement ticks.
        if(screen!="world"&&screen!="plot"||p.L.IsHeld&&p.R.IsHeld||villagers.Doors.Busy(0))walkingTicks=0;
        if(FrameProfile.Controls(p))
        {
            debugConfig.SelectProfilingMode(FrameProfile.Mode);
            return;
        }
#if ANIMALTOWN_ONLINE_PLAY
        if(session.Online!=null){
            if(!session.Flight.Active)OnlineInput(p);
            return;
        }
        if(session.PostcardDeparture!=null)
        {
            if(loadingFailed)TravelRestartRequested=true;
            return;
        }
#endif
        if(session.Flight.Active){if(loadingFailed&&p.B.WasPressed){session.Flight.Cancel();ExitToTitle=true;}return;}
        if(!resourcesReady||!modelSceneReady||room==0&&!terrain.Ready){walkingTicks=0;if(loadingFailed&&session.Draft!=null&&p.B.WasPressed)ExitToTitle=true;return;}
        if(room!=0&&screen=="world"&&!villagers.Doors.Busy(0)&&
           (state.Owned[Catalog.Bedroll]==0||state.Owned[Catalog.BraidedRug]==0||
            state.Owned[Catalog.CampCrate]==0||state.Owned[Catalog.CampLantern]==0))state.FurnishStarterTent();
        if(DebugMenuSettings.Read(p)){
            if(!DebugMenuSettings.Visible){
                if(screen==VillagerVisualScreen){screen="menu";menuTab=SettingsTab;selected=0;}
                ClearChatAttention();
                if(menuTab==TestingTab){menuTab=SettingsTab;selected=0;}
                if(returnToMenu&&returnMenuTab==TestingTab){returnMenuTab=SettingsTab;returnMenuSelection=0;}
                if(menuTab==SettingsTab)selected=Math.Min(selected,DaylightSettingsRow);
            }
            return;
        }
        if(session.Draft!=null){OnboardingInput(p);return;}
        if(screen=="decorate"){DecorationInput(p);return;}
        if(screen==VillagerVisualScreen){VillagerVisualInput(p);return;}
        bool chord=p.L.IsHeld&&p.R.IsHeld;
        if(chord&&p.Y.WasPressed){TraceJobView();return;}
        if(screen=="quick-chat"){QuickInput(p,false);return;}
        if(screen==ChatEntry.Screen){ChatInput(p);return;}
        if(TravelInput(p)||MailUiInput(p)||JobInput(p))return;
        if(AaStudy.Input(p))return;
        if(chord&&p.Z.IsHeld&&p.DPadDown.WasPressed){terrain.FreezeMotion=!terrain.FreezeMotion;return;}
        if(chord&&p.Z.IsHeld&&p.X.WasPressed){terrain.RecreateMeshes=!terrain.RecreateMeshes;return;}
        // These scene shortcuts are used by the automated emulator captures.
        if(chord&&p.A.WasPressed&&p.CStick.Y<-.8f&&screen=="world"){InspectShop();return;}
        if(chord&&p.A.WasPressed&&screen=="world"){InspectBuilding();return;}
        if(chord&&p.B.WasPressed){RuntimeOptions.ToggleFramePacing();return;}
        if(chord&&p.DPadUp.WasPressed&&room==0){cliffPreview=!cliffPreview;return;}
        if(chord&&p.DPadLeft.WasPressed&&room==0&&screen=="world"){waterInspection=(waterInspection+1)%6;return;}
        if(waterInspection!=0&&screen=="world"&&!p.Start.WasPressed){if(p.B.WasPressed)waterInspection=0;return;}
        if(chord&&p.Start.WasPressed){InspectTerrain();return;}
        bool navigating=screen==DaylightLocationMenu.Screen||screen=="save-quit"||screen=="menu"||screen=="item"||screen=="sell"||screen=="shop"||screen=="store"||screen=="post"||screen=="mail"||screen=="lost"||ShopScreen;
        int direction=menuNavigation.Read(screen,screen=="menu"?menuTab:-1,p.Stick.X,p.Stick.Y,(int)p.PressedButtons,Clock.Timestamp,navigating&&!chord);
        bool up=direction==MenuNavigation.Up,down=direction==MenuNavigation.Down,left=direction==MenuNavigation.Left,right=direction==MenuNavigation.Right;
        bool seasonFocused=TestingFocused(SeasonPreviewOption),timeFocused=TestingFocused(TimePreviewOption);
        if(!seasonFocused)renderDebug.CancelSeasonSelection();
        if(!timeFocused)renderDebug.CancelTimeSelection();
        if(!chord){
            if(TestingFocused(DevConfig.TexturePreloadOption)&&(left||right)){AdjustTexturePreload(right?1:-1);return;}
            if(TestingFocused(DevConfig.Mem1Option)&&(left||right)){ToggleMem1();return;}
            if(TestingFocused(AttentionFovOption)&&(left||right)){gaze.SetDegrees(gaze.Degrees+(right?1:-1));return;}
            if(TestingFocused(VillagerMipOption)&&(left||right)){AdjustVillagerMip(right?1:-1);return;}
            if(TestingFocused(CloudsOption)&&(left||right)){SetClouds(right);return;}
            if(seasonFocused&&(left||right)){renderDebug.AdjustSeason(right?1:-1);return;}
            if(timeFocused){
                if(left||right){renderDebug.AdjustTime(right?1:-1,townClock.MinuteOfDay);return;}
                if(p.X.WasPressed){renderDebug.SelectLiveTime();return;}
            }
        }
        if(screen=="menu"&&menuTab==TestingTab&&TestingOption(selected)==23&&!chord){
            if(left||right){renderDebug.AdjustGroundMipDistance(right?1:-1);return;}
            if(p.X.WasPressed){renderDebug.ResetGroundMipDistance();return;}
        }
        if(!chord&&(TestingFocused(SnowDarknessOption)||TestingFocused(SnowRimStrengthOption)||TestingFocused(SnowRimSpreadOption))){
            int row=TestingFocused(SnowDarknessOption)?DevConfig.SnowDarknessIndex:TestingFocused(SnowRimStrengthOption)?DevConfig.SnowRimStrengthIndex:DevConfig.SnowRimSpreadIndex;
            if(left||right){debugConfig.Adjust(row,right?1:-1);debugConfigDirty=true;ApplySnowSettings();return;}
            if(p.A.WasPressed){debugConfig.Reset(row);debugConfigDirty=true;ApplySnowSettings();return;}
        }
        if(p.L.IsHeld&&p.R.IsHeld&&p.Z.WasPressed){FrameProfile.Enabled=!FrameProfile.OverlayVisible;debugConfig.SelectProfilingMode(FrameProfile.Mode);return;}
        if(p.L.IsHeld&&p.R.IsHeld)return;
        if(screen==DaylightLocationMenu.Screen){
            if(p.B.WasPressed||p.Start.WasPressed){screen="menu";return;}
            daylightMenu.Move(direction);
            if(Press(p)){
                state.Town.DaylightLocation=daylightMenu.Location;
                UpdateDaylight();
                screen="menu";
            }
            return;
        }
        if(screen=="save-quit"){SaveQuitInput(p,direction);return;}
        if(ShopInput(p,direction))return;
        if(screen=="dialogue")
        { if(Press(p)||p.B.WasPressed){dialogueVoice.Stop();if(typeAt<message.Length)typeAt=message.Length;else if(!NextChatPage()){ClearChatPresentation();screen=returnToMenu?"menu":"world";if(returnToMenu){menuTab=returnMenuTab;selected=returnMenuSelection;}}}return; }
        if(screen=="plot")
        {
            if(Press(p)&&CanChoosePlot(out _)&&state.PlaceHouse(PlotX,PlotZ,relocate,godMode)){
                bool moved=relocate;relocate=false;
                Say("Hearth",moved?"Your home has moved, along with your garden furniture.":"Your home is ready! Visit the store for your first job.");
            }
            if(p.B.WasPressed&&state.HousePlaced){relocate=false;screen="world";}return;
        }
        if(screen=="world"&&villagers.Doors.Busy(0))return;
        if(screen=="world"&&!chord&&physicalDraft==null&&p.DPadDown.WasPressed&&decor.Begin(state,faceX,faceZ)){
            indoorCamera.Decorate(true);
            screen="decorate";
            return;
        }
        if(screen=="world"&&!p.Start.WasPressed&&PhysicalChatInput())return;
        if(screen=="world"&&!chord&&p.R.WasPressed){OpenChat();return;}
        if(p.Start.WasPressed){OpenSettings();return;}
        if(p.Y.WasPressed){screen=screen=="map"?"world":"map";return;}
        if(p.B.WasPressed&&screen=="item"){screen="menu";menuTab=0;selected=slot;return;}
        if(p.B.WasPressed&&screen!="world"){screen="world";return;}
        if(screen=="lost"&&p.X.WasPressed){
            int index=LostIndex(selected),id=state.Town.LostAndFound.RecoveryIdAt(index);
            bool restored=CanCollectLost&&TownItemActions.RestoreRecovery(state,state,TownItemActor.ForActivePlayer(state),id);
            Say(kobanDuty.Officer.Name,state.Visiting?"Lost property stays with this town's residents.":restored?"The visitor's removal has been undone.":id==0?"This item has no visitor removal to undo.":"The original spot is occupied. The item is still safe here.");return;
        }
        if(p.X.WasPressed){screen=screen=="menu"?"world":"menu";selected=0;menuTab=0;return;}
        if(screen=="map")return;
        if(screen=="world")
        {
            if(p.Z.WasPressed){for(int i=0;i<state.Capacity;i++)if(Catalog.Has(state.Pockets[i],ItemFlags.Tool)){state.Use(i,4,0,0);break;}}
            if(p.B.WasPressed&&PickUpFacingItem())return;
            if(Press(p))Interact();
            return;
        }
        if(screen=="item")
        {
            int item=state.Pockets[slot],actionCount=PocketMenu.Count(state,slot,room);
            selected=Math.Max(0,Math.Min(selected,actionCount-1));
            if(down)selected=(selected+1)%actionCount;if(up)selected=(selected+actionCount-1)%actionCount;
            if(Press(p))
            {
                PocketAction action=PocketMenu.At(state,slot,room,selected);
                if(action==PocketAction.WriteLetter||action==PocketAction.AttachToLetter){OpenPocketLetter(action);return;}
                if(action==PocketAction.Read){Say("Letter","Thank you for being a part of our town!");return;}
                if(action==PocketAction.Quit){screen="menu";menuTab=0;selected=slot;return;}
                int tx=(int)state.X+faceX,tz=(int)state.Z+faceZ;
                bool ok=PocketMenu.Perform(state,slot,action,tx,tz,rotation,room,out string failureReason);
                if(ok&&action==PocketAction.Wear&&state.Tutorial==0&&state.Shirt==Catalog.WorkShirt)state.CreditTutorial(0);
                if(ok&&action==PocketAction.Plant&&state.Tutorial==1)state.CreditTutorial(1);
                if(action==PocketAction.OpenMoneyBag){int amount=Catalog.MoneyValue(item);Say("Wallet",ok?UiFont.Money(amount)+" added. Wallet: "+UiFont.Money(state.Wallet)+".":"No room for "+UiFont.Money(amount)+". Wallet limit: "+UiFont.Money(GameState.WalletLimit)+".");}
                else Say("Backpack",ok?"Done!":failureReason.Length!=0?failureReason:"That action is not possible here.");
            }
            return;
        }
        bool backpack=screen=="sell"||(screen=="menu"&&menuTab==0);
        if(backpack)
        {
            if(down)selected=(selected+5)%state.Capacity;if(up)selected=(selected+state.Capacity-5)%state.Capacity;
            if(right)selected=(selected+1)%state.Capacity;if(left)selected=(selected+state.Capacity-1)%state.Capacity;
            if(screen=="menu"&&p.R.WasPressed){menuTab=1;selected=0;return;}if(screen=="menu"&&p.L.WasPressed){menuTab=MenuTabCount-1;selected=0;return;}
            if(Press(p)&&state.Pockets[selected]!=0){if(screen=="sell"){if(CanSellFromPockets(selected))Say("Hearth",state.Sell(selected)?"Thank you! Acorns added to your wallet.":"Your wallet is full.");}else{slot=selected;screen="item";selected=rotation=0;}}return;
        }
        int count=screen=="shop"?TownShop.CabinetCount:screen=="post"?7:screen=="store"?StoreMenuCount:screen=="mail"?Math.Max(1,state.MailCount):screen=="lost"?Math.Max(1,LostCount()):TabCount();
        if(down)selected=(selected+1)%count;if(up)selected=(selected+count-1)%count;
        if(screen=="menu"&&(p.R.WasPressed||right)){menuTab=(menuTab+1)%MenuTabCount;selected=0;}
        if(screen=="menu"&&(p.L.WasPressed||left)){menuTab=(menuTab+MenuTabCount-1)%MenuTabCount;selected=0;}
        if(!Press(p))return;
        if(screen=="shop"){Say("Hearth",state.BuyCabinet(selected,godMode)?"Thank you! Cabinet essentials are always in stock.":"You need enough acorns and a free pocket.");return;}
        if(screen=="store"){StoreAction();return;}
        if(screen=="post"){PostAction();return;}
        if(screen=="mail")
        { if(selected<state.MailCount&&state.Mail[selected]>0&&state.Receive(state.Mail[selected])){if(JobsLive)state.ResidentJobs.RemoveMailboxSlot(selected);else{for(int i=selected;i<state.MailCount-1;i++)state.Mail[i]=state.Mail[i+1];state.MailCount--;}Say("Mailbox","Delivery collected.");}return; }
        if(screen=="lost")
        {
            int index=LostIndex(selected);
            Say(kobanDuty.Officer.Name,state.Visiting?"Only a villager who lives in this town may collect lost property.":
                index<0?"There are no lost items today.":CanCollectLost&&state.ClaimLost(index,state.ActiveProfile)?
                "Recovered!":"Make room in your pockets and speak to me again.");
            return;
        }
        if(screen=="menu")MenuAction();
    }
    private bool FoliageScene=>room==0&&session.Draft==null&&waterInspection==0&&!cliffPreview;
    private double RenderSeconds=>(Clock.Timestamp-sessionStart)/1000000.0;
    private float FoliageSeconds()=>(float)RenderSeconds;
    partial void RecordFallFootstep(float beforeX,float beforeZ)
    {
        if(screen=="world"&&FoliageScene&&terrain.SeasonAt(month,renderDebug.SeasonOverride)==2)
            foliage.TrackStep(state.Town,beforeX,beforeZ,state.X,state.Z,FoliageSeconds());
    }
    private void PrepareFoliage(int tint)
    {
        int season=terrain.RenderSeason;
        bool bloom=season==0&&townClock.CherryBlossomsBloom;
        if(!FoliageScene||(!bloom&&season!=2)){foliage.Dispose();return;}
        if(villagers.Doors.Busy(0)){foliage.Clear();return;}
        float seconds=FoliageSeconds();
        if(bloom)foliage.TrackPetals(state.Town,state.X,state.Z,cachedPlayerHeight,seconds);
        else foliage.SetPetalMode(false);
        foliage.Prepare(state.Z,seconds,tint);
    }
    private int MenuTabCount=>DebugMenuSettings.Visible?tabs.Length:tabs.Length-1;
    private int TabCount()=>menuTab==0?state.Capacity:menuTab==1?(JobsLive?1:7):menuTab==2?Catalog.EntryCount:menuTab==3?7:menuTab==4?7:menuTab==TestingTab?testingOptions.Length:SettingsCount;
    private int LostCount()=>state.Town.LostAndFound.Count;
    private int LostIndex(int n)=>state.Town.LostAndFound.IndexAt(n);
    private void StoreAction()
    {
        if(selected==8&&StoredShopCount>0){screen="shop-stored";selected=0;return;}
        if(selected==7){Say("Hearth",state.UpgradeBackpack(godMode)?"A bigger backpack! You can carry "+state.Capacity+" items now.":state.BackpackTier==2?"Your backpack already holds 30 items.":"The next backpack costs "+UiFont.Money(state.BackpackUpgradePrice)+".");return;}
        if(selected==0){screen="shop";selected=0;return;}
        if(selected==1&&JobsLive&&state.Tutorial==3){Say("Hearth",state.ResidentJobs.OpeningReturn()?"Good work! Use this paper to write a letter at town hall.":"Collect the parcel from "+state.Town.Residents[4].Name+" first.");return;}
        if(selected==1){int i=state.Find(18);if(state.Tutorial==3&&i>=0){state.Pockets[i]=0;state.CreditTutorial(3);state.Receive(Catalog.WritingPaper);Say("Hearth","Good work! Use this paper to write a letter at town hall.");return;}screen="sell";selected=0;return;}
        if(selected==2){Say("Hearth",TutorialText());return;}
        if(selected==3){Say("Hearth",state.Expand(false,day,godMode)?"Your house expansion arrives after 06:00.":godMode?"No expansion is available yet.":"Pay off your debt before expanding.");return;}
        if(selected==4){Say("Hearth",state.Expand(true,day,out string reason,godMode)?"Your garden expands after 06:00.":reason);return;}
        if(selected==5){Say("Hearth",RepayLoan()?"Thank you for your repayment!":"No repayment is possible.");return;}
        if(state.Tutorial<7){Say("Hearth",TutorialText());return;}
        ActivateTownWork(AnimalTown.Jobs.WorkKind.Order);
    }
    private string TutorialText()
    { string[] text={"Welcome! Wear the work shirt in your pockets.","Plant your flower seed near the store.","Deliver the parcel to a villager.","Collect "+state.Town.Residents[4].Name+"'s parcel and return it to this counter.","Write a letter at town hall.","Introduce yourself to your neighbours.","Post a message on the notice board near the town gate.","Your part-time job is complete. Your debt is "+UiFont.Money(18000)+"."};return text[state.Tutorial]; }
    private void PostAction()
    {
        if(selected==0){Say("Fern",state.Deposit(Math.Min(1000,state.Wallet))?"Deposit complete.":"No acorns to deposit.");return;}
        if(selected==1){Say("Fern",state.Withdraw((int)Math.Min(1000,state.Savings))?"Withdrawal complete.":"No room in wallet, or insufficient savings.");return;}
        if(selected==2){Say("Fern",RepayLoan()?"Loan repayment complete.":"No payment is possible.");return;}
        if(selected==3){Say("Fern","Lost property is kept at the koban. Speak to the officer on duty to collect it.");return;}
        if(selected==4){OpenMailbox();return;}
        if(selected==5&&JobsLive){OpenLetterComposer();return;}
        if(selected==5){if(state.Tutorial==4){state.CreditTutorial(4);if(state.MailCount<128)state.Mail[state.MailCount++]=-19;}Say("Fern","Your letter has been sent. A reply will arrive tomorrow.");return;}
        if(JobsLive){OpenTravel();return;}
        Say("Gate","Complete your town introduction to use the Gate.");
    }
    private void MenuAction()
    {
        if(menuTab==0){slot=selected;screen="item";selected=0;return;}
        if(menuTab==1){if(JobsLive){jobNpc=-1;OpenJobLog();return;}Say("Jobs",selected==0?TutorialText():state.Town.Residents[selected-1].Name+": "+(state.Town.Residents[selected-1].Request==0?"No request":"Bring "+Catalog.Items[state.Town.Residents[selected-1].Request].Name));return;}
        if(menuTab==2&&state.Visiting){Say("Catalog","Place catalogue orders when you return home.");return;}
        if(menuTab==2){Say("Catalog",godMode?state.Receive(Catalog.EntryAt(selected))?"Added to your pockets for free.":"Your pockets are full.":state.Order(Catalog.EntryAt(selected))?"Ordered! Check your mailbox after the next rollover.":"Only previously owned store items can be ordered.");return;}
        if(menuTab==3&&state.Visiting){Say("Home","Your home is waiting in your own town.");return;}
        if(menuTab==3)
        {
            if(selected==0){state.Roof=(state.Roof+1)%12;Say("Home","Roof palette selected.");}
            if(selected==1){state.Exterior=(state.Exterior+1)%5;Say("Home","Exterior palette selected.");}
            if(selected==2){state.Fence=(state.Fence+1)%6;Say("Home","Fence style selected.");}
            if(selected==3){state.Mailbox=(state.Mailbox+1)%6;Say("Home","Mailbox selected.");}
            if(selected==4){if(room!=0){Say("Home","Step outside before relocating your home.");return;}relocate=true;screen="plot";}
            if(selected==5){Say("Home",state.Expand(false,day,godMode)?"Construction ordered.":godMode?"No expansion is available yet.":"Pay off your loan first.");}
            if(selected==6){Say("Home",state.Expand(true,day,out string reason,godMode)?"Garden construction ordered.":reason);}return;
        }
        if(menuTab==4){PostAction();return;}
        if(menuTab==TestingTab){TestingAction();return;}
        if(menuTab==SettingsTab)SettingsAction();
    }
    private bool RepayLoan()=>state.Repay((int)Math.Min(state.Debt,godMode?int.MaxValue:state.Wallet),godMode);
    private void TestingAction()
    {
        clockHud.Trim();uiShapes.Trim();
        switch(TestingOption(selected)){
            case 31:godMode=!godMode;break;
            case 32:
                int added=state.GiveMoney(10000,godMode);
                Say("God mode",!godMode?"Enable God mode to give yourself acorns.":added==0?"Your wallet is full.":"Added "+UiFont.Money(added)+". Wallet: "+UiFont.Money(state.Wallet)+".");break;
            case 0:FrameProfile.Enabled=!FrameProfile.OverlayVisible;debugConfig.SelectProfilingMode(FrameProfile.Mode);break;
            case ProfilingModeOption:FrameProfile.SetMode((FrameProfile.Mode+1)%4);debugConfig.SelectProfilingMode(FrameProfile.Mode);if(FrameProfile.Status.StartsWith("Capture refused"))Say("Profiling",FrameProfile.Status);break;
            case ExportProfileOption:FrameProfile.DumpCapture();debugConfig.SelectProfilingMode(FrameProfile.Mode);break;
            case VillagerVisualOption:OpenVillagerVisuals();break;
            case AttentionFovOption:gaze.SetDegrees(VillagerGaze.DefaultDegrees);break;
            case VillagerMipOption:AdjustVillagerMip(1);break;
            case DevConfig.TexturePreloadOption:AdjustTexturePreload(1);break;
            case DevConfig.Mem1Option:ToggleMem1();break;
            case VillagerTintOption:
                villagerLodTint=NativeModelTextures.Tint(villagerLodTint?0:1)!=0;
                break;
            case TextureFreeTreesOption:
                debugConfig.TextureFreeTrees=!debugConfig.TextureFreeTrees;
                trees.SetTextureFree(debugConfig.TextureFreeTrees);
                textureFreeTreesSaved=false;debugConfigDirty=true;
                SaveMenuSettings();
                break;
            case TextureFreeBuildingsOption:
                debugConfig.TextureFreeBuildings=!debugConfig.TextureFreeBuildings;
                textureFreeBuildingsSaved=false;debugConfigDirty=true;
                SaveMenuSettings();
                buildings.SetTextureFree(debugConfig.TextureFreeBuildings);
                break;
            case CliffVisibilityOption:
                debugConfig.EnableCliffVisibility=!debugConfig.EnableCliffVisibility;
                cliffVisibilitySaved=false;debugConfigDirty=true;
                SaveMenuSettings();
                // Do not begin terrain resource rebuilds while the card write is drawing its save indicator.
                terrain.CliffVisibilityRequested=debugConfig.EnableCliffVisibility;
                break;
            case CloudsOption:SetClouds(!terrain.CloudsEnabled);break;
            case 2:case 3:
                int next=uvDebug^(TestingOption(selected)==2?1:2);
                if(modelResidency.AllReady&&modelLod.FullReady&&(visualSwap?.FullReady??true))ApplyUv(next);else requestedUv=next;
                break;
            case 11:RuntimeOptions.ToggleFramePacing();break;
            case 16:weather.RainEnabled=!weather.RainEnabled;break;
            case SnowEnabledOption:
                debugConfig.Adjust(DevConfig.SnowEnabledIndex,1);debugConfigDirty=true;ApplySnowSettings();break;
            case 35:if(weather.SnowAllowed)weather.SnowEnabled=!weather.SnowEnabled;break;
            case 17:weather.RoughOceanWhenRaining=!weather.RoughOceanWhenRaining;break;
            case SeasonPreviewOption:renderDebug.ApplySeason();break;
            case TimePreviewOption:renderDebug.ApplyTime();UpdateDaylight();break;
            case 19:renderDebug.ForceAttention=!renderDebug.ForceAttention;break;
            case DevConfig.SdkPerformanceIndex:
                debugConfig.Adjust(DevConfig.SdkPerformanceIndex,1);
                break;
            case 22:renderDebug.GroundMipmaps=!renderDebug.GroundMipmaps;break;
            case 23:renderDebug.AdjustGroundMipDistance(1);break;
            case 34:renderDebug.ShowGroundMipBands=!renderDebug.ShowGroundMipBands;break;
            case 36:renderDebug.ShowWorldRim=!renderDebug.ShowWorldRim;break;
            case 37:renderDebug.ShowObstructedEdges=!renderDebug.ShowObstructedEdges;break;
            case 38:renderDebug.ShowVisitEdges=!renderDebug.ShowVisitEdges;break;
        }
    }
    private static string OnOff(bool value)=>value?"On":"Off";
    private void ToggleMem1()
    {
        debugConfig.Adjust(DevConfig.Mem1Option,1);
        NativeMemory.SetMem1(debugConfig.Mem1Enabled);
        debugConfigDirty=true;
    }
    private void AdjustTexturePreload(int direction)
    {
        debugConfig.Adjust(DevConfig.TexturePreloadOption,direction);
        debugConfigDirty=true;
    }
    private bool TestingFocused(int option)=>screen=="menu"&&menuTab==TestingTab&&TestingOption(selected)==option;
    private void ApplySnowSettings()
    {
        weather.SnowAllowed=debugConfig.SnowEnabled;
        renderDebug.SnowDarkness=debugConfig.Values[DevConfig.SnowDarknessIndex];
        renderDebug.SnowRimStrength=debugConfig.Values[DevConfig.SnowRimStrengthIndex];
        renderDebug.SnowRimSpread=debugConfig.Values[DevConfig.SnowRimSpreadIndex];
    }
    private void SaveMenuSettings()
    {
        if(!debugConfigDirty)return;
        bool saved=false;
        saveIndicator.Run(()=>saved=DevConfigStorage.Save(debugConfig),Draw);
        if(saved){debugConfigDirty=false;textureFreeTreesSaved=true;textureFreeBuildingsSaved=true;cliffVisibilitySaved=true;}
    }
    private static string PreviewSeasonName(int season)=>season<0?"Auto":TerrainTiles.SeasonName(season);
    private static string PreviewTimeName(int minute)=>minute<0?"Live":TownClock.FormatTime(minute);
    private string TestingLabel(int row)
    {
        switch(TestingOption(row)){
            case 31:return "God mode: "+OnOff(godMode)+" (session)";
            case 32:return "Give "+UiFont.Money(10000)+(godMode?"":" (God mode required)");
            case 0:return "Performance display: "+OnOff(FrameProfile.OverlayVisible);
            case ProfilingModeOption:return "Profiling: "+DevConfig.ProfilingLabel(FrameProfile.Mode)+" (session)";
            case ExportProfileOption:return "Export profiling capture to debug log";
            case VillagerVisualOption:return "Villager visuals (session)";
            case VillagerTintOption:return "Villager LOD tint: "+OnOff(villagerLodTint)+" (session)";
            case TextureFreeTreesOption:return "Texture-free trees: "+OnOff(debugConfig.TextureFreeTrees)+(textureFreeTreesSaved?" (saved)":" (session)");
            case TextureFreeBuildingsOption:return "Texture-free buildings: "+OnOff(debugConfig.TextureFreeBuildings)+(textureFreeBuildingsSaved?" (saved)":" (session)");
            case AttentionFovOption:return "Villager attention FOV   < "+gaze.Degrees+" deg each side >";
            case VillagerMipOption:return "Villager mip limit   < "+villagerMipLimit+" px >";
            case CloudsOption:return "Clouds: "+OnOff(terrain.CloudsEnabled)+" (session)";
            case 2:return "UV island colors: "+OnOff((uvDebug&1)!=0);
            case 3:return "UV island outlines: "+OnOff((uvDebug&2)!=0);
            case 11:return "Frame pacing: "+((RuntimeOptions.Mode&1)!=0?"Uncapped":"Yield");
            case 16:return "Rain preview: "+OnOff(weather.RainEnabled);
            case SnowEnabledOption:return "Snow: "+OnOff(weather.SnowAllowed);
            case 35:return weather.SnowAllowed?"Winter snowfall: "+OnOff(weather.SnowEnabled)+" (session)":"Winter snowfall: Inactive (snow off)";
            case 17:return "Rough ocean in rain: "+OnOff(weather.RoughOceanWhenRaining);
            case SeasonPreviewOption:
                string season=PreviewSeasonName(renderDebug.SeasonOverride);
                return "Season preview: "+(row==selected?"< "+PreviewSeasonName(renderDebug.SeasonSelection)+" >   Active: "+season:season);
            case TimePreviewOption:
                string time=PreviewTimeName(renderDebug.TimeOverride);
                return "Time preview: "+(row==selected?"< "+PreviewTimeName(renderDebug.TimeSelection)+" >   Active: "+time:time);
            case 19:return "Villager attention bubbles: "+OnOff(renderDebug.ForceAttention);
            case SnowDarknessOption:return "Snow darkness: "+renderDebug.SnowDarkness+"%";
            case SnowRimStrengthOption:return "Snow rim strength: "+(renderDebug.SnowRimStrength*25)+"%";
            case SnowRimSpreadOption:return "Snow rim spread: "+(renderDebug.SnowRimSpread*25)+"%";
            case DevConfig.SdkPerformanceIndex:return "SDK performance overlay: "+OnOff(debugConfig.SdkPerformanceOverlay)+" (session)";
            case DevConfig.TexturePreloadOption:return debugConfig.TexturePreloadLabel;
            case DevConfig.Mem1Option:return debugConfig.Mem1Label;
            case 22:return "Ground mipmaps: "+OnOff(renderDebug.GroundMipmaps);
            case 23:return "Ground mip switch: "+RenderDebugOptions.GroundMipDistanceLabel(renderDebug.GroundMipDistance);
            case 34:return "Ground mip bands: "+OnOff(renderDebug.ShowGroundMipBands);
            case CliffVisibilityOption:return "Cliff culling: "+OnOff(debugConfig.EnableCliffVisibility)+(cliffVisibilitySaved?" (saved)":" (session)");
            case 36:return "World rim: "+OnOff(renderDebug.ShowWorldRim)+" (session)";
            case 37:return "Obstructed object edges: "+OnOff(renderDebug.ShowObstructedEdges);
            case 38:return "Tile visit edges: "+OnOff(renderDebug.ShowVisitEdges);
            default:throw new InvalidOperationException("Unknown debug option");
        }
    }
    private void Interact()
    {
        if(JobsLive&&room==0&&Math.Abs(state.X-43)<2&&Math.Abs(state.Z-13)<2){OpenNoticeBoard();return;}
        int x=(int)state.X,z=(int)state.Z,tx=x+faceX,tz=z+faceZ;
        if(villagers.Doors.Busy(0)||TryOpenPostcardPinboard())return;
        int door=villagers.Doors.Nearby(state,0,facingYaw);
        if(door>=0){if(TryReadOvernightNotice(door))return;if(!buildings.Ready(state.BuildingTypes[door])){Say("Home","This home is unavailable right now.");return;}if(!villagers.Doors.Request(state,0,door))Say("Door","Please wait for the doorway to clear.");return;}
        if(room!=0){
            if(TownShop.IsShop(room)&&OpenShopFixture())return;
            if(TalkToOfficer())return;
            if(TalkNearby())return;
            if(room==25){screen="post";selected=0;return;}
            return;
        }
        if(HelipadSite.AtGate(x,z)&&JobsLive){OpenTravel();return;}
        if(HelipadSite.AtGate(x,z)){Say("Gate","Complete your town introduction to visit another town.");return;}
        if(TalkToOfficer()||TalkNearby())return;
        if(JobsLive&&state.Tool==Catalog.Shovel)for(int i=0;i<AnimalTown.Jobs.OfflineJobLedger.WorldCapacity;i++){var o=state.Town.Jobs.WorldObject(i);float dx=o.X-state.X,dz=o.Z-state.Z;if(o.Kind==AnimalTown.Jobs.JobWorldKind.Snowman&&dx*dx+dz*dz<2.25f){state.ResidentJobs.DestroyWorldObject(i);Say("Snow","The snowman crumbles back into the snow.");return;}}
        if(state.Pickup(tx,tz)||state.Pickup(x,z)){Say(state.Visiting?"Koban":"Backpack",state.Visiting?"The item is safe in this town's lost and found.":"Picked up!");return;}
        int ground=state.Town.FindGround(tx,tz);
        if(ground>=0)
        {
            var g=state.Town.Ground[ground];
            if(g.Kind==3){
                if(state.Tool==Catalog.Axe){Say("Tree",TownItemActions.Chop(state,ground)?"The removed tree is kept at the koban for replanting.":"There is no room to store the tree safely.");}
                else if(TownItemActions.Harvest(state,ground))Say("Tree",state.Visiting?"The fruit is kept at the koban for this town's residents.":"Ripe fruit drops into your pockets!");
                return;
            }
            if(g.Kind==1&&state.Tool==Catalog.Shovel)
            {
                if((state.HostedCommerceLocked||state.Visiting)&&g.IsHostedFind)
                {Say("Digging","Collect this shared find while playing in the online town.");return;}
                bool hole=g.IsHole;
                if(TownItemActions.Dig(state,ground))
                {Say("Digging",hole?"You filled the hole.":state.Visiting?"The find is kept at this town's koban.":"You found something!");return;}
            }
            if(g.Kind==2&&state.Tool==Catalog.Shovel&&TownItemActions.RemoveGround(state,state,TownItemActor.ForActivePlayer(state),ground)){Say("Koban","The removed plant is safe in lost and found.");return;}
        }
        if(state.Tool==Catalog.FishingRod&&(WaterSurface.IsWater(state.Town,tx,tz)||WaterSurface.IsWater(state.Town,tx+1,tz)))
        { Say("Fishing",TownItemActions.Catch(state,14)?state.Visiting?"A river fish! It is kept at this town's koban.":"A river fish!":state.Visiting?"Lost and found is full.":"Your pockets are full.");return; }
        if(state.Tool==Catalog.BugNet){
            // Keep successful bug catches; misses are silent like all other
            // empty-space interactions.
            if(tick%3==0&&TownItemActions.Catch(state,15))Say("Bug net",state.Visiting?"A butterfly! It is kept at this town's koban.":"Caught a butterfly!");
            return;
        }
        if(state.Tool==Catalog.Shovel&&state.Town.AddGround(16,tx,tz,1,day)){Say("Digging","A spot for something buried.");return;}
        // Nothing in reach. Do not interrupt movement with an idle dialogue.
    }
    private void UpdateAnimationFrame()
    {
        long start=FrameProfile.Start();
        for(int i=0;i<actors.Length;i++){
            bool visible=actorVisibility.Visible[i];float seconds=animationClock.Consume(i,visible,actorVisibility.AnimationStride[i]);
            // Clip controls can reskin too. Defer every native animation call,
            // including Stop/Play/speed changes, until this actor can be drawn.
            if(!visible)continue;
            var instance=actors[i]!;
            VillagerEyes.Register(state.ActorAppearance(i),instance);
            int clip=animationClock.Clip(i);
            if(restartClips[i]||appliedClips[i]!=clip){
                restartClips[i]=false;
                string name=clip==IdleClip?"Idle":clip==1?"Running":"Walking";
                if(clip<0)instance.Animator.Stop();
                else if(instance.Model.TryGetAnimation(name,out _)){
                    float speed=i==0&&clip!=IdleClip?desiredPlayerSpeed:1;
                    instance.Animator.Play(name,true);instance.Animator.SetSpeed(speed);
                    if(i==0)appliedPlayerSpeed=speed;
                }
                appliedClips[i]=clip;
            }
            if(i==0&&clip>=0&&clip!=IdleClip&&appliedPlayerSpeed!=desiredPlayerSpeed){instance.Animator.SetSpeed(desiredPlayerSpeed);appliedPlayerSpeed=desiredPlayerSpeed;}
            if(seconds>0){instance.Update(seconds);FrameProfile.AnimationUpdates++;}
        }
        FrameProfile.End(1,start);
    }
    private Vector3 SurfacePoint(float x,float z,float height=0)
    { if(room!=0)return new Vector3(x,height,z);var p=CylinderWorld.Surface(z,state.Z,height+TerrainElevation.At(state.Town,x,z));return new Vector3(x,p.Y,p.Z); }
    private Quaternion SurfaceRotation(float z,float yaw=0)
    {
        float halfPitch=room==0?(z-state.Z)/CylinderWorld.Radius*.5f:0;
        float sx=(float)Math.Sin(halfPitch),cx=(float)Math.Cos(halfPitch),sy=(float)Math.Sin(yaw*.5f),cy=(float)Math.Cos(yaw*.5f);
        return new Quaternion(sx*cy,cx*sy,sx*sy,cx*cy);
    }
    private static Mesh Cube()
    {
        float[] p={0,0,0,1,0,0,1,1,0,0,1,0,0,0,1,1,0,1,1,1,1,0,1,1};
        int[] ids={0,2,1,0,3,2,4,5,6,4,6,7,0,4,7,0,7,3,1,2,6,1,6,5,3,7,6,3,6,2,0,1,5,0,5,4};
        // GX front faces use the same winding as the terrain triangles.
        var v=new VertexPositionColor[36];for(int i=0;i<36;i++){int a=ids[i%3==0?i:i%3==1?i+1:i-1]*3;v[i]=new VertexPositionColor(new Vector3(p[a],p[a+1],p[a+2]),Color32.White);}return Mesh.Create(v);
    }
    private void Box(float x,float y,float z,float w,float h,float d,Color32 color)
    {
        var origin=SurfacePoint(x,z,y);var pose=room==0?CylinderWorld.Surface(z,state.Z):new CylinderPose(0,z,1,0,0);
        // Bound the actual rigidly rotated box, rather than a different point
        // on the curved ground half a box-depth farther along the cylinder.
        var center=new Vector3(x+w*.5f,origin.Y+h*.5f*pose.UpY-d*.5f*pose.UpZ,origin.Z+h*.5f*pose.UpZ+d*.5f*pose.UpY);
        float radius=(float)Math.Sqrt(w*w+h*h+d*d)*.5f+.05f;
        if(!drawingDecor&&(!(room==0?RenderView.Sphere(center.X,center.Y,center.Z,radius,state.X,state.Z,cachedPlayerHeight):indoorCamera.Sphere(center.X,center.Y,center.Z,radius,BuildingWorld.Size(state,room)))||(room==0&&!RenderView.AboveHorizon(center.Y,center.Z,radius,state.Z,cachedPlayerHeight)))){FrameProfile.CulledObjects++;return;}
        if(batchedDrawing)boxes.Add(origin,new Vector3(w,h,d),SurfaceRotation(z),color);
        else{transform.LocalPosition=origin;transform.LocalScale=new Vector3(w,h,d);transform.LocalRotation=SurfaceRotation(z);plain.Color=color;renderer.DrawMesh(cube,plain,transform);}
    }
    private bool Visible(float x,float z,float scale)
    {var center=SurfacePoint(x,z,scale*.5f);float radius=scale*1.5f;return room!=0?indoorCamera.Sphere(x,scale*.5f,z,radius,BuildingWorld.Size(state,room)):RenderView.Sphere(center.X,center.Y,center.Z,radius,state.X,state.Z,cachedPlayerHeight)&&RenderView.AboveHorizon(center.Y,center.Z,radius,state.Z,cachedPlayerHeight);}
    private void ModelAt(int actor)
    {
#if ANIMALTOWN_ONLINE_PLAY
        if(reviewUi!=null&&actor==0)return;
#endif
        if(actor==0&&session.Flight.PlayerOnboard)return;
        if(!actorVisibility.Visible[actor]){FrameProfile.CulledObjects++;return;}
        var location=actorVisibility.Locations[actor];float x=location.X,z=location.Z,scale=VillagerCollision.ModelScale,facing=actor==0?facingYaw:location.Yaw,height=0;
        if(actor==0&&session.Flight.PlayerWalking)session.Flight.PlayerPose(state.X,state.Z,out x,out z,out height,out facing);
        var pose=batchedDrawing?modelPoses[modelUsed++]:transform;pose.LocalPosition=SurfacePoint(x,z,height);pose.LocalScale=new Vector3(scale,scale,scale);pose.LocalRotation=SurfaceRotation(z,facing);
        if(batchedDrawing){
            queuedEyeActors[modelUsed-1]=actor;
            actorQueue.Submit(actors[actor]!,pose);
            if(actor>0)observedPendingNpcDraw|=1u<<(actor-1);
        }else{
            NativeShadows.Objects(room==0?1:0);
            try{renderer.DrawModel(actors[actor]!,pose);if(actor>0)observedNpcDraw|=1u<<(actor-1);}
            finally{NativeShadows.Objects(0);}
            DrawEyes(actor,pose,actors[actor]!,state.ActorAppearance(actor));
        }
    }
    private void DrawActors()
    {
        NativeShadows.Objects(room==0?1:0);
        try{actorQueue.Execute(renderer);observedNpcDraw|=observedPendingNpcDraw;}
        finally{observedPendingNpcDraw=0;NativeShadows.Objects(0);}
        // Outdoor NPCs and the player use separate batches. Replay only the
        // poses just submitted, while their transforms are still valid.
        for(int i=0;i<modelUsed;i++){
            int actor=queuedEyeActors[i];
            DrawEyes(actor,modelPoses[i],actors[actor]!,state.ActorAppearance(actor));
        }
        modelUsed=0;
    }
    private void PrepareVillagerShadows()
    {
        villagerShadows.BeginFrame(state.Town);
        NativeShadows.Begin(room,1,room==0?0:BuildingWorld.Size(state,room));
        int size=room==0?0:BuildingWorld.Size(state,room);
        bool mat=room!=0&&BuildingWorld.Definition(state,BuildingWorld.Building(room)).Floor==BuildingCatalog.Cottage.Floor;
        for(int actor=0;actor<BuildingWorld.Actors;actor++){
#if ANIMALTOWN_ONLINE_PLAY
            if(reviewUi!=null&&actor==0)continue;
#endif
            if(actor>0&&(!state.NpcPresent(actor-1)||!modelResidency.Ready(state.NpcSpecies(actor-1))))continue;
            if(BuildingWorld.Location(state,actor).Space.Value!=room||actor==0&&(screen=="decorate"||waterInspection!=0||session.Flight.PlayerOnboard))continue;
            var p=villagers.Doors.VisualLocation(state,actor);
            float x=p.X,z=p.Z;
            if(actor==0&&session.Flight.PlayerWalking)session.Flight.PlayerPose(state.X,state.Z,out x,out z,out _,out _);
            if(Visible(x,z,1.8f))villagerShadows.Set(actor,room,x,z,size,mat);
        }
#if ANIMALTOWN_ONLINE_PLAY
        if(session.Online!=null)PrepareOnlineActorShadows(size,mat);
#endif
        if(ShopkeeperPresent&&Visible(state.Shopkeeper.X,ShopkeeperDuty.Back,VillagerCollision.ModelScale))
            villagerShadows.SetAttendant(room,state.Shopkeeper.X,ShopkeeperDuty.Back,size,mat);
        if(OfficerPresent){
            var v=kobanDuty.Officer;
            if(Visible(v.PosX,v.PosZ,VillagerCollision.ModelScale))
                villagerShadows.Set(BuildingWorld.Actors,room,v.PosX,v.PosZ,size,mat);
        }
    }
    internal void Draw()
    {
        buildingRecovery=false;
        observedCamera=false;observedRoom=room;observedPlayerX=state.X;observedPlayerZ=state.Z;
        observedNpcDraw=observedPendingNpcDraw=observedRemoteDraw=0;rain.ResetDrawObservation();
        if(!resourcesReady||session.Flight.Phase==FlightPhase.Cruise){
            clockFade=default;
            DrawLoading();
            return;
        }
        if(screen=="world"||screen=="plot")clockFade.Update(Clock.Timestamp,room!=0||!playerRunning);
        else clockFade=default;
        // The inspection camera normally borrows the live player position.
        // Never expose temporary coordinates to the save worker.
#if ANIMALTOWN_ONLINE_PLAY
        if(!Saving&&waterInspection==0&&!session.Flight.Active&&session.Online is { } visit&&
            visit.State.Movement.Display(state,Clock.Timestamp,out float displayX,out float displayZ))
        {
            float simulationX=state.X,simulationZ=state.Z;
            try{state.X=displayX;state.Z=displayZ;DrawScene();}
            finally{state.X=simulationX;state.Z=simulationZ;}
            return;
        }
#endif
        if(Saving||waterInspection==0){DrawScene();return;}
        float x=state.X,z=state.Z;
        try{WaterInspection.Focus(state,waterInspection);DrawScene();}
        finally{state.X=x;state.Z=z;}
    }
    private readonly FenceRenderer fences=new FenceRenderer();
    private void DrawScene()
    {
        NativeWaterProbe.Enable(room==0?waterInspection:0);
        // Input/debug camera changes may occur on a frame with no simulation
        // tick. Resolve final drawable residency after the effective view changes.
        // Water inspection uses this focused camera's normal demand; pinning
        // every species can consume the cache needed to restore archived terrain.
        long residencyAt=FrameProfile.Start();
        visualMemory.ReconcileCompleted();
        ConfigureBuildingDemand();buildings.PrepareDemand(state,villagers.Doors,Clock.Timestamp,visualMemory.Pressure.UnderPressure);
        PrepareActorDemand();
        modelResidency.Require(state,villagers.Doors,Clock.Timestamp,uvDebug!=0||requestedUv>=0,outdoorModelLookahead?0:-1);
        modelSceneReady=SceneVillagersReady&&buildings.ReadyForSpace(state,room)&&!buildings.RequiredWorkPending;
        FrameProfile.End(2,residencyAt);
        if(!modelSceneReady){modelResidency.WaitForScene();DrawLoading(!SceneVillagersReady?"Loading villagers":"Loading buildings");return;}
        if(!Saving)UpdateWeather();
        terrain.RoughOcean=weather.RoughOcean(room);terrain.SeasonOverride=renderDebug.SeasonOverride;
        terrain.GroundMipmaps=renderDebug.GroundMipmaps;terrain.GroundMipDistance=renderDebug.GroundMipDistance;terrain.ShowGroundMipBands=renderDebug.ShowGroundMipBands;
        cachedPlayerHeight=PlayerHeight();if(room==0)RenderView.Prepare(state.X,state.Z,cachedPlayerHeight);
        if(room!=0)indoorCamera.Configure(BuildingWorld.Definition(state,BuildingWorld.Building(room)));
        var lighting=daylight.Lighting;
        if(screen==DaylightLocationMenu.Screen)daylightMenu.Prepare(townClock);
        int sunlight=room==0?lighting.Sunlight:255;
        if(room==0)terrain.AnimateShadows(RenderSeconds,month,sunlight);
        int environmentTint=room==0?lighting.Tint:0xffffff;
        int lampStrength=room==0?lighting.Lamps:0;
        townLights.Prepare(state,lampStrength);
        long phase=FrameProfile.Start(),preparationDeadline=Clock.Timestamp+2000;PrepareVillagerShadows();
        long masksAt=FrameProfile.Start();villagerShadows.PrepareMasks(preparationDeadline);FrameProfile.DetailEnd(4,masksAt);
        if(room==0){
            terrain.Prepare(state,room,month,villagerShadows,preparationDeadline,cliffPreview);
            terrain.Animate(RenderSeconds);
        }
        else{terrain.ReleasePaths();int steps=0;while(steps<8&&Clock.Timestamp<preparationDeadline){if(!villagerShadows.Advance())break;steps++;}}
        FrameProfile.End(2,phase);
        if(room==0&&!terrain.Ready){DrawLoading("Preparing landscape",landscape:true);return;}
        NativeWorldDiagnostics.View((int)(state.X*1024),(int)(state.Z*1024),renderDebug.GroundMipmaps?renderDebug.GroundMipRadius:0,room==0&&renderDebug.ShowWorldRim?1:0);
        if(NativeWorldDiagnostics.PrepareEdges(renderDebug.ShowObstructedEdges?1:0)!=1){
            renderDebug.ShowObstructedEdges=false;
            DebugOverlay.WriteLine("Obstructed object edges require available graphics memory");
        }
        visitEdges.Prepare(renderDebug.ShowVisitEdges);
        // Only a drawable scene may evaluate native poses. Shadow receivers
        // use logical positions and can prepare while the landscape loads.
        furnitureModels.Prepare(state,room,decor.FromPocket?decor.Preview.Item:0);
        shopInterior.Prepare(state,room,visualMemory.Pressure);
        objectCandidates.Prepare(state,state.X,state.Z,cachedPlayerHeight,room);
        if(room==0){
            if(!trees.Prepare(terrain.RenderSeason,townClock.CherryBlossomsBloom,objectCandidates.TreeKinds)){DrawLoading("Loading trees");return;}
            fences.Prepare(state);
            if(!droppedItems.Prepare(state,cachedPlayerHeight)){DrawLoading("Loading dropped items");return;}
        }
        PrepareHelipad();
        blockedSince=-1;waitText=null;
        LoadingScreen.Finish();
        if(releaseNoticeUnseen&&screen=="world"&&!session.Flight.Active&&!villagers.Doors.Busy(0)){
            OpenNoticeBoard();
            clockFade=default;
        }
        terrain.PrepareWaterOptics(state.Z,sunlight,environmentTint,room==0,cachedPlayerHeight,renderDebug.SnowDarkness,renderDebug.SnowRimStrength*25,renderDebug.SnowRimSpread*25);
        if((weather.Raining(room)||weather.Snowing(room))&&villagers.Doors.PlayerFade<1)rain.Prepare(state,RenderSeconds,cachedPlayerHeight,weather.Snowing(room));
        else rain.Dispose();
        PrepareFoliage(environmentTint);
        if(AuditSceneryOnly)Array.Clear(actorVisibility.Visible,0,actorVisibility.Visible.Length);
        else for(int actor=1;actor<actors.Length;actor++)if(actorVisibility.Visible[actor]&&!ActorAssetsReady(actor))actorVisibility.Visible[actor]=false;
        modelLod.Require(state,actorVisibility,uvDebug!=0||requestedUv>=0,villagers.Doors);
        RequireVillagerVisuals();
        UpdateAnimationFrame();
        PrepareTints();
        PrepareGaze();
        if((renderDebug.ForceAttention||attendingVillager>=0)&&villagers.Doors.PlayerFade<1)attention.Prepare();
        phase=FrameProfile.Start();
        if(clockFade.Opacity>0){
            var playStatus=ClockPlayStatus.Local;
#if ANIMALTOWN_ONLINE_PLAY
            var visit=session.Online;
            if(visit!=null)playStatus=visit.Connected&&!visit.Recovering?ClockPlayStatus.Online:ClockPlayStatus.Disconnected;
            else if(townHealth?.Reachable==true)playStatus=ClockPlayStatus.Online;
            else if(townHealth?.WasReachable==true)playStatus=ClockPlayStatus.Disconnected;
#endif
            string? location=room==0?null:buildingPrompt.Name(state,BuildingWorld.Building(room));
            clockHud.Prepare(townClock,playStatus,keyboard.Connected,location);
        }
        uiShapes.Prepare(screen,screen=="menu"?menuTab:-1,batchedDrawing&&!visualMemory.Pressure.UnderPressure);
        PrepareMenuTextures(Clock.Timestamp);
        if((batchedDrawing&&screen=="map")||(runningMinimap.Opacity>0&&screen=="world"&&room==0))
            mapBackground.Prepare(state.Town,visualMemory.Pressure);
        modelUsed=0;FrameProfile.End(8,phase);
        if(JobsLive||state.IsOnlineProjection)jobScene.Prepare();
        UiNoise.Prepare();preparedSubmitMicroseconds=0;preparedEnvironmentTint=environmentTint;preparedLampStrength=lampStrength;preparedShadowStrength=sunlight;
        FrameProfile.SceneState(0);
        phase=FrameProfile.Start();Hypercube.GameCube.FrameRenderer.Draw(device,room==0?TownLights.Tint(weather.Raining(room)?new Color32(112,143,151):new Color32(149,198,186),environmentTint):new Color32(32,40,39),this);FrameProfile.End(9,phase+preparedSubmitMicroseconds);
        if(Saving)saveFrames++;
    }
    private uint PocketMask()
    {
        uint wanted=0;
        for(int i=0;i<state.Capacity;i++)wanted|=ItemIconSheet.Mask(state.Pockets[i]);
        return wanted;
    }

    // Resolve demand before either AA pass. Dropping the entire heading font
    // also retires its cached glyph and batch references to the old pages.
    private void PrepareMenuTextures(long now)
    {
        bool pressure=visualMemory.Pressure.UnderPressure;
        // The save indicator only uses the system font. Let go of the menu
        // heading before the card worker needs its peak working space.
        bool needHeading=!Saving&&screen!="world"&&screen!="dialogue";
        uint wanted=0;
        bool backpack=screen=="item"||screen=="menu"&&!SettingsOpen&&(menuTab==0||state.IsOnlineProjection);
        bool pockets=backpack||screen=="sell";
        bool fixedHeading=screen=="menu"||screen=="item"||screen=="map"||screen=="save-quit";
        int pages=needHeading&&fixedHeading?UiFont.MenuPages(headings):0;
        if(pockets){
            wanted=PocketMask();
        }else if(screen=="job-select"){
            for(int i=FirstJobPocket;i<LastJobPocket;i++)wanted|=ItemIconSheet.Mask(state.Pockets[jobPocketRows[i]]);
        }
        bool grid=pockets||screen=="job-select"||decorStock;
        if(decorStock)for(int i=0;i<stockCount;i++)wanted|=ItemIconSheet.Mask(state.Pockets[stockSlots[i]]);
        int iconBytes=itemIcons.Retain(wanted,now,pressure||grid);
        bool release=headings.ShouldRelease(needHeading,now,pressure||Saving);
        if(headingFont!=null&&(release||needHeading&&headingFont.Pages!=pages)){
            headingFont.Release(evict:true);
            headingFont=null!;
        }
        int bytes=iconBytes+(needHeading&&headingFont==null?UiFont.HeadingBytes(pages):0);
        if(bytes!=0){
            visualMemory.Sample(now,true);
            modelTextures.MakeRoomForAtlas(bytes,now);
        }
        if(needHeading&&headingFont==null)headingFont=UiFont.Load("gorditas-bold",headings,pages);
        if(screen=="notice-board"&&ReadingFormattedNotice)PrepareReleaseNoticeLayout();
        if(grid)itemIcons.Load(wanted);
    }
    private bool SceneVillagersReady=>AuditSceneryOnly||ForegroundVillagersReady&&modelLod.FullForSpace(state,villagers.Doors,room)&&VillagerVisualsFullForSpace(room);
    private bool RoomVillagersReady=>AuditSceneryOnly||NeededVillagersReady&&modelLod.FullForSpace(state,villagers.Doors,room)&&VillagerVisualsFullForSpace(room);
    private int preparedEnvironmentTint,preparedLampStrength,preparedShadowStrength,tracedLightingMinute=-1;private long preparedSubmitMicroseconds;
    private CliffVisibility NormalCliffView(float focusX,float focusZ,float focusHeight)
    {
        // This matches the actual outdoor LookAt below and the full standard
        // projection. Unknown cameras, debug/inspection passes and split-AA
        // views retain all geometry admitted by the legacy selector.
        if(!terrain.CliffBatchSplitEnabled||room!=0||screen!="world"||Saving||session.Draft!=null||session.Flight.Active||
            cliffPreview||waterInspection!=0||uvDebug!=0||requestedUv>=0||AaStudy.Active||
            device.FramePartCount!=1||device.Display.Antialiasing||
            terrain.RecreateMeshes||terrain.FreezeMotion||AuditSceneryOnly||
            renderDebug.ShowGroundMipBands||renderDebug.ShowWorldRim||
            renderDebug.ShowObstructedEdges||renderDebug.ShowVisitEdges||
            renderDebug.SeasonOverride>=0||renderDebug.TimeOverride>=0)return default;
#if ANIMALTOWN_ONLINE_PLAY
        if(reviewUi!=null)return default;
#endif
        // RenderView normally tracks VideoOptions.SetAspect. If a different
        // display setup bypassed it, do not use an inferred lens.
        if(RenderView.AspectRatio!=device.Display.AspectRatio)return default;
        return new CliffVisibility(focusX,focusZ,focusHeight);
    }
    private int cliffProfileFrames;
    public void SubmitFramePart()
    {
        int environmentTint=preparedEnvironmentTint,lampStrength=preparedLampStrength;
        modelUsed=0;long submitAt=FrameProfile.Start(),phase=submitAt;
        NativeShadows.Environment(environmentTint,preparedShadowStrength);
        if(room==0&&tracedLightingMinute!=EnvironmentMinute){
            tracedLightingMinute=EnvironmentMinute;
            DebugOverlay.WriteLine("ANIMALTOWN DAYLIGHT minute "+tracedLightingMinute+" shadow "+NativeShadows.Stats(11)+" cloud "+NativeShadows.Stats(12)+" lamp "+NativeShadows.Stats(13)+" bytes "+NativeShadows.Stats(3));
        }
        float eyeHeight=PlayerHeight();
        float eyeX,eyeY,eyeZ,targetX,targetY,targetZ;
        if(room==0&&screen=="decorate"){
            float span=(decor.MaxX-decor.MinX)*.5f;
            targetX=eyeX=(decor.MinX+decor.MaxX)*.25f;targetZ=(decor.MinZ+decor.MaxZ)*.25f;
            targetY=eyeHeight;eyeY=eyeHeight+span;eyeZ=targetZ+span*.43f;
        }else if(room==0){eyeX=state.X;eyeY=CylinderWorld.CameraHeight+eyeHeight;eyeZ=state.Z+CylinderWorld.CameraBack;targetX=state.X;targetY=eyeHeight;targetZ=state.Z-CylinderWorld.CameraAimAhead;}
        else{
            float size=BuildingWorld.Size(state,room);
            eyeX=indoorCamera.EyeX(size);eyeY=indoorCamera.EyeY(size);eyeZ=indoorCamera.EyeZ(size);
            targetX=indoorCamera.TargetX(size);targetY=InteriorCamera.TargetY;targetZ=indoorCamera.TargetZ(size);
        }
        if(room==0)camera.LookAt(new Vector3(eyeX,eyeY,eyeZ),new Vector3(targetX,targetY,targetZ),new Vector3(0,1,0));
        else indoorView.LookAt(new Vector3(eyeX,eyeY,eyeZ),new Vector3(targetX,targetY,targetZ),new Vector3(0,1,0));
#if ANIMALTOWN_ONLINE_PLAY
        if(reviewUi!=null)
        {
            BeginReviewViewport();
            ConfigureReviewCamera(new Vector3(eyeX,eyeY,eyeZ),new Vector3(targetX,targetY,targetZ));
        }
        renderer.Begin3D(reviewUi!=null?reviewCamera!:(room==0?camera:indoorView));
#else
        renderer.Begin3D(room==0?camera:indoorView);
#endif
        observedRoom=room;observedEyeX=eyeX;observedEyeY=eyeY;observedEyeZ=eyeZ;observedTargetX=targetX;observedTargetY=targetY;observedTargetZ=targetZ;observedCamera=true;
        buildings.Begin(villagers.Doors);FrameProfile.End(4,phase);
        phase=FrameProfile.Start();int submissionAt=FrameProfile.SubmissionStart();if(room==0){terrain.Draw(renderer,terrain.ScrollTransform,room,NormalCliffView(state.X,state.Z,eyeHeight));}else if(TownShop.IsShop(room))shopInterior.Draw(renderer,worldRoot,indoorCamera);else buildings.Interior(renderer,state,worldRoot,indoorCamera,villagers.Doors);
        FrameProfile.SubmissionEnd(0,submissionAt);FrameProfile.End(4,phase);phase=FrameProfile.Start();
        if(renderDebug.ShowObstructedEdges)NativeWorldDiagnostics.EdgePass(1);
        if(room==0)
        {
            for(int i=1;i<BuildingWorld.Actors;i++)ModelAt(i);
            if(batchedDrawing)DrawActors();
            for(int i=1;i<BuildingWorld.Actors;i++)DrawJobOutfit(i);
            FrameProfile.End(5,phase);phase=FrameProfile.Start();submissionAt=FrameProfile.SubmissionStart();DrawTrees();FrameProfile.SubmissionEnd(1,submissionAt);FrameProfile.End(6,phase);phase=FrameProfile.Start();
            long groundAt=FrameProfile.Start();
            for(int n=0;n<objectCandidates.GroundCount;n++)
            {
                int i=objectCandidates.GroundIndices[n];
                var g=state.Town.Ground[i];if(g.Kind==0||g.Kind==4)continue;
                float y=0;
                bool buried=state.Town.Traffic.Winter&&!renderDebug.ShowGroundMipBands&&SnowVisibility.Buried(state.Town,g.X+.25f,g.Z+.25f,.5f,.5f,g.Kind==1?.05f:.27f);
                if(!IsTree(g)&&!buried)Box(g.X+.25f,y+.02f,g.Z+.25f,.5f,g.Kind==1?.03f:.25f,.5f,g.Kind==1?new Color32(105,81,54):g.Kind==2?new Color32(242,174,170):new Color32(229,190,82));
            }
            if(batchedDrawing)boxes.Flush();FrameProfile.End(3,groundAt);
            submissionAt=FrameProfile.SubmissionStart();
            NativeShadows.Objects(2);
            try{for(int building=0;building<BuildingWorld.Count;building++)buildings.Exterior(renderer,state,building,villagers.Doors);}
            finally{NativeShadows.Objects(0);}
            DrawOvernightNotices();
            DrawHelipad(environmentTint);
            FrameProfile.SubmissionEnd(2,submissionAt);submissionAt=FrameProfile.SubmissionStart();
            fences.Draw(renderer,state,terrain.ScrollTransform,cachedPlayerHeight);FrameProfile.SubmissionEnd(3,submissionAt);
            groundAt=FrameProfile.Start();droppedItems.Draw(renderer);FrameProfile.End(3,groundAt);
            DrawStreetLights(environmentTint,lampStrength);DrawJobObjects();
        }
        if(room!=0){
            if(shopInterior.Simplified)DrawSimpleShop();
            DrawJobRoomCoverings();
            DrawPostcardPinboard();
            if(!TownShop.IsShop(room)&&!indoorCamera.WallVisible(2)){
                float size=BuildingWorld.Size(state,room),scale=size/4;
                Box(size*.5f-.63f*scale,0,size,.08f,2.23f,.08f,new Color32(133,80,48));
                Box(size*.5f+.55f*scale,0,size,.08f,2.23f,.08f,new Color32(133,80,48));
                Box(size*.5f-.63f*scale,2.15f,size,1.26f*scale,.08f,.08f,new Color32(133,80,48));
            }
            for(int i=1;i<BuildingWorld.Actors;i++)ModelAt(i);
            for(int i=0;i<BuildingWorld.FixtureCount(state,room);i++)if(BuildingWorld.Fixture(state,room,i,out float fx,out float fz,out float fw,out float fd,out float fh)){
                int kind=BuildingWorld.FixtureKind(state,room,i);if(kind==0)continue;
                Box(fx,0,fz,fw,fh,fd,kind==1?new Color32(176,119,81):new Color32(127,85,58));
                if(kind==1){Box(fx+.06f,fh,fz+.06f,fw-.12f,.12f,fd-.12f,new Color32(106,155,144));Box(fx+.1f,fh+.12f,fz+.1f,fw-.2f,.1f,.35f,new Color32(245,231,199));}
            }
            if(TownShop.IsShop(room))DrawShopStock();
        }
        if(screen=="decorate")DrawDecorScene();
        else for(int n=0;n<objectCandidates.PlacementCount;n++)
        {
            int index=objectCandidates.PlacementIndices[n];
#if ANIMALTOWN_ONLINE_PLAY
            if(reviewUi!=null&&!ShowReviewPlacement(index))continue;
#endif
            var q=state.Town.Placed[index];if(q.Room!=room)continue;
            DrawFurniture(q);
        }
        if(batchedDrawing)boxes.Flush();
#if ANIMALTOWN_ONLINE_PLAY
        if(reviewUi!=null)DrawReviewOutlines();
#endif
        FrameProfile.End(7,phase);phase=FrameProfile.Start();
        DrawKobanOfficer();
        DrawShopkeeper();
        if(screen!="decorate")ModelAt(0);
        if(batchedDrawing)DrawActors();
#if ANIMALTOWN_ONLINE_PLAY
        DrawOnlineActors();
#endif
        if(screen!="decorate"&&!session.Flight.Active)DrawJobOutfit(0);if(room!=0)for(int i=1;i<BuildingWorld.Actors;i++)DrawJobOutfit(i);
        FrameProfile.End(5,phase);phase=FrameProfile.Start();
        if(screen=="plot")
        {
            int x=PlotX,z=PlotZ,width=state.HomePlotWidth(state.ActiveProfile),height=state.HomePlotHeight(state.ActiveProfile);
            bool valid=CanChoosePlot(out _);
            var color=valid?new Color32(115,202,114):new Color32(229,116,89);
            for(int i=0;i<width;i++){Box(x+i,.035f,z,.9f,.04f,.9f,color);Box(x+i,.035f,z+height-1,.9f,.04f,.9f,color);}
            for(int i=1;i<height-1;i++){Box(x,.035f,z+i,.9f,.04f,.9f,color);Box(x+width-1,.035f,z+i,.9f,.04f,.9f,color);}
            if(session.Draft!=null)buildings.PreviewHome(renderer,state,x,z);
        }
        if(batchedDrawing)boxes.Flush();
        if(renderDebug.ShowObstructedEdges)NativeWorldDiagnostics.EdgePass(0);
        if(room==0){
            submissionAt=FrameProfile.SubmissionStart();
            terrain.DrawWater(renderer);
            FrameProfile.SubmissionEnd(0,submissionAt);
        }
        if(room==0&&renderDebug.ShowVisitEdges)visitEdges.Draw(renderer,identity,state,terrain.RenderSeason==3&&!renderDebug.ShowGroundMipBands);
        if((renderDebug.ForceAttention||attendingVillager>=0)&&villagers.Doors.PlayerFade<1)attention.Draw(renderer,state,actorVisibility,indoorCamera,cachedPlayerHeight,renderDebug.ForceAttention,attendingVillager);
        submissionAt=FrameProfile.SubmissionStart();
        foliage.Draw(renderer);
        if((weather.Raining(room)||weather.Snowing(room))&&villagers.Doors.PlayerFade<1)rain.Draw(renderer);
        FrameProfile.SubmissionEnd(4,submissionAt);
        renderer.End3D();NativeShadows.Environment(0xffffff,preparedShadowStrength);
#if ANIMALTOWN_ONLINE_PLAY
        if(reviewUi!=null){SubmitReviewUi();return;}
#endif
        ui.Begin();
        submissionAt=FrameProfile.SubmissionStart();
        if(room!=0&&Decoration.Dark(state))DrawRoomLight();
        if(!Saving&&!session.Flight.Active)DrawHud();
        if(saveIndicator.Busy)saveIndicator.Draw(ui,font,aboveControls:true);
#if ANIMALTOWN_ONLINE_PLAY
        else if(OnlineSaving)saveIndicator.Draw(ui,font,aboveControls:screen!="world");
#endif
        else if(Saving||saveEnded!=0){
            long now=Clock.Timestamp;
            float alpha=Math.Min(1f,(now-saveStarted+33333)/160000f);
            if(!Saving)alpha*=1-(now-saveEnded)/200000f;
            if(alpha>0)saveIndicator.Draw(ui,font,opacity:(byte)(alpha*255));
            else saveEnded=0;
        }
        if(FrameProfile.OverlayVisible)ui.Flush();
        FrameProfile.SubmissionEnd(5,submissionAt);FrameProfile.End(8,phase);FrameProfile.Draw(ui);
        float fade=villagers.Doors.PlayerFade;if(fade>0)ui.FillRectangle(new RectF(0,0,640,480),new Color32(12,19,25,(byte)(fade*255)));
        phase=FrameProfile.Start();submissionAt=FrameProfile.SubmissionStart();ui.End();FrameProfile.SubmissionEnd(6,submissionAt);FrameProfile.End(8,phase);
        if(FrameProfile.Enabled)preparedSubmitMicroseconds+=Clock.Timestamp-submitAt;

    }
    private int ProfileScene()=>screen=="map"?10:screen=="menu"&&menuTab==0?1:room!=0?2:screen=="world"?0:3;
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
    internal void RecordMemoryContext()
    {
        if(FrameProfile.Enabled)FrameProfile.MemoryContext(visualMemory.Pressure,buildings.ResidentBytes,Saving?11:ProfileScene(),room);
    }
#endif
    internal void RecordFrame()
    {
        if(!FrameProfile.Enabled)return;
        FrameProfile.TerrainState(terrain.WarmTerrainPrefetch,terrain.WarmQueued);
        int scene=ProfileScene();
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        FrameProfile.MemoryContext(visualMemory.Pressure,buildings.ResidentBytes,Saving?11:scene,room);
#endif
        int drawingScene=batchedDrawing?scene:scene+16;
        if(room==0){if(!terrain.Ready)drawingScene|=32768;if(terrain.MissingVisible>0)drawingScene|=16384;if(terrain.UrgentStages>0)drawingScene|=8192;}
        bool moved=!float.IsNaN(profiledX)&&(state.X!=profiledX||state.Z!=profiledZ);profiledX=state.X;profiledZ=state.Z;
        uint observedWeather=(state.Town.Traffic.Winter?ProfileCapture.WeatherTownWinter:0u)|(observedCamera&&observedRoom==0&&terrain.RenderSeason==3?ProfileCapture.WeatherRenderedWinter:0u)|
            (rain.SnowDrawn?ProfileCapture.WeatherSnowDrawn:0u)|(weather.SnowAllowed&&weather.SnowEnabled?ProfileCapture.WeatherSnowEnabled:0u)|(rain.RainDrawn?ProfileCapture.WeatherRainDrawn:0u)|
            (terrain.Ready?ProfileCapture.WeatherTerrainReady:0u)|(modelSceneReady?ProfileCapture.WeatherModelsReady:0u)|
            (terrain.Ready&&terrain.MissingVisible==0&&terrain.UrgentStages==0?ProfileCapture.WeatherVisibleTerrainComplete:0u);
        int observedKind=!observedCamera?4:screen=="map"?2:screen=="world"?(observedRoom==0?0:1):3;
#if ANIMALTOWN_ONLINE_PLAY
        if(reviewUi!=null)observedKind=5;
#endif
        FrameProfile.Scene(observedRoom,observedKind,observedPlayerX,observedPlayerZ,observedCamera,observedEyeX,observedEyeY,observedEyeZ,observedTargetX,observedTargetY,observedTargetZ,observedWeather,observedNpcDraw,observedRemoteDraw);
#if ANIMALTOWN_ONLINE_PLAY
        FrameProfile.OnlineSceneConnection(session.Online);
#else
        FrameProfile.OfflineSceneConnection();
#endif
        // Preserve the existing capture schema; sparse supplemental counts
        // give a per-material-category breakdown in Counters mode only;
        // USB/debug logging must not introduce outliers in a timed Capture.
        if(FrameProfile.Mode==1&&observedCamera&&observedRoom==0&&++cliffProfileFrames%120==0){
            DebugOverlay.WriteLine("ANIMALTOWN CLIFF CULL soil "+terrain.SoilDraws.ProfileText()+" lip "+terrain.LipDraws.ProfileText()+" split_extra "+terrain.SplitLipExtraDraws);
        }
        FrameProfile.Complete(GpuProfiler.Snapshot().Triangles,room==0?Math.Max(0,terrain.VisibleTriangles-(observedCamera?terrain.CliffCulledTriangles:0)):0,room==0?terrain.RejectedQuads:0,drawingScene+RuntimeOptions.Mode*64,room==0?terrain.BuiltThisFrame:0,moved?(moveClip==1?2:1):0,room==0&&terrain.GroundRingActive,room==0&&terrain.GroundRingUploaded,NativeShadows.Stats(8)>0);
    }
    private void DrawStreetLights(int tint,int strength)
    {
        var metal=new Color32(51,74,65);
        for(int i=0;i<townLights.Count;i++){
            float x=townLights.X[i],z=townLights.Z[i],y=TerrainElevation.At(state.Town,x,z);
            Box(x-.18f,y,z-.18f,.36f,.15f,.36f,metal);
            Box(x-.06f,y+.15f,z-.06f,.12f,1.9f,.12f,metal);
            Box(x-.25f,y+2.03f,z-.25f,.5f,.09f,.5f,metal);
            Box(x-.29f,y+2.52f,z-.29f,.58f,.12f,.58f,metal);
        }
        if(batchedDrawing)boxes.Flush();
        NativeShadows.Environment(0xffffff,preparedShadowStrength);
        try{
            var glass=new Color32((byte)(150+105*strength/255),(byte)(166+55*strength/255),(byte)(146-12*strength/255));
            for(int i=0;i<townLights.Count;i++){
                float x=townLights.X[i],z=townLights.Z[i],y=TerrainElevation.At(state.Town,x,z);
                Box(x-.19f,y+2.12f,z-.19f,.38f,.4f,.38f,glass);
            }
            if(batchedDrawing)boxes.Flush();
        }finally{NativeShadows.Environment(tint,preparedShadowStrength);}
    }
    private bool IsTree(GroundItem g)=>TreeDrawBatch.IsTree(g);
    private void InspectTerrain()
    {
        if(room!=0)return;
        // Prefer a north-facing ramp for existing inspection captures, then
        // accept either tier and every orientation used by the new generator.
        for(int pass=0;pass<2;pass++)for(int z=2;z<Town.Height-2;z+=2)for(int x=2;x<Town.Width-2;x+=2){
            int shape=TerrainElevation.Shape(TerrainElevation.Mode(state.Town,x,z));
            if(shape<2||shape>5||pass==0&&shape!=TerrainElevation.RampNorth)continue;
            int dx=shape==3?1:shape==5?-1:0,dz=shape==4?1:shape==2?-1:0;
            state.X=x+1-dx*1.5f;state.Z=z+1-dz*1.5f;screen="world";facingYaw=shape==2?(float)Math.PI:shape==3?(float)Math.PI*.5f:shape==4?0:-(float)Math.PI*.5f;state.Facing=facingYaw;moveClip=-1;animationClock.Reset(0);return;
        }
    }
    private void InspectBuilding()
    {
        if(villagers.Doors.Busy(0))return;
        if(room!=0){BuildingWorld.InsideDoor(state,room,out state.X,out state.Z);facingYaw=0;return;}
        int building=1+buildingInspection++%6;
        BuildingWorld.Entrance(state,building,out float x,out float z);state.X=x+.85f;state.Z=z+.2f;facingYaw=(float)Math.PI;state.Facing=facingYaw;screen="world";waterInspection=0;cliffPreview=false;
    }
    private void DrawTrees()
    {
        int cursor=0;
        while(cursor<objectCandidates.GroundCount){
            long selectionAt=FrameProfile.Start();
            int count=TreeDrawBatch.Fill(state.Town,objectCandidates,state.X,state.Z,cachedPlayerHeight,visibleTrees,ref cursor);
            FrameProfile.End(15,selectionAt);
            if(count>0)trees.Draw(renderer,state.Town,visibleTrees,count,state.Z);
        }
    }
    private void Text(string text,float x,float y,Color32 c,float scale=1.5f,int visibleCharacters=-1)=>font.Draw(ui,text,x,y,c,scale/1.5f,0,visibleCharacters);
    private void Strong(string text,float x,float y,Color32 c,float scale=1.5f)=>strongFont.Draw(ui,text,x,y,c,scale/1.5f);
    private void Heading(string text,float x,float y,Color32 c,float scale=1)=>headingFont.Draw(ui,text,x,y,c,scale);
    private void ButtonGlyph(string key,float x,float y,float rotation=0)
    {
        bool shoulder=key=="R";float width=shoulder?20:14,radius=shoulder?4:7;
        Color32 fill=TitleArt.ButtonFill(key);
        Rounded(x-1,y-1,width+2,16,radius+1,new Color32(49,72,62));
        Rounded(x,y,width,14,radius,fill);
        if(rotation==0)Strong(key,x+(width-strongFont.Measure(key,1/1.5f))*.5f,y-.25f,Color32.White,1);
        else strongFont.DrawCentered(ui,key,x+width*.5f,y+7,Color32.White,1/1.5f,rotation);
    }
    private void DoorPopover(string label,bool action)
    {
        const float normalScale=1.05f;
        float measured=strongFont.Measure(label,normalScale/1.5f),padding=action?62:32;
        float width=Math.Max(224,Math.Min(584,measured+padding)),left=(640-width)*.5f;
        float scale=normalScale*Math.Min(1,(width-padding)/Math.Max(1,measured));
        Panel(left,320,width,40);
        if(action){
            // Match the controller's round green A key using cached UI shapes.
            Rounded(left+12,328,24,24,12,new Color32(53,105,84));
            Strong("A",left+24-strongFont.Measure("A",normalScale/1.5f)*.5f,328,Color32.White,normalScale);
        }
        Strong(label,left+(action?48:16),328,new Color32(49,72,62),scale);
    }
    private void Panel(float x,float y,float w,float h)
    {UiNoise.Begin(); float radius=Math.Min(30,h*.5f);if(batchedDrawing&&uiShapes.DrawPanel(ui,x,y,w,h,radius)){UiNoise.End();return;}Bulged(x+4,y+5,w,h,radius,new Color32(49,72,62,130),false);Bulged(x,y,w,h,radius,new Color32(255,245,221),false); UiNoise.End();}
    private void Bulged(float x,float y,float w,float h,float radius,Color32 color,bool cache=true)
    {UiNoise.Begin();
        if(cache&&batchedDrawing&&uiShapes.Draw(ui,x,y,w,h,radius,true,color)){UiNoise.End();return;}
        Rounded(x,y,w,h,radius,color,false);if(h<=radius*2+1){UiNoise.End();return;}
        float start=y+radius,span=h-2*radius;
        for(int side=0;side<2;side++)
        {
            float edge=side==0?x:x+w,direction=side==0?-1:1;
            for(int i=0;i<20;i++)
            {float a=i/20f,b=(i+1)/20f;ui.FillTriangle(new Vector2(edge-direction*2,y+h*.5f),new Vector2(edge+direction*9*(float)Math.Sin(a*3.1415927f),start+a*span),new Vector2(edge+direction*9*(float)Math.Sin(b*3.1415927f),start+b*span),color);}
        }
    UiNoise.End();}
    private void Rounded(float x,float y,float w,float h,float radius,Color32 color,bool cache=true)
    {UiNoise.Begin();
        if(cache&&batchedDrawing&&uiShapes.Draw(ui,x,y,w,h,radius,false,color)){UiNoise.End();return;}
        ui.FillRectangle(new RectF(x+radius,y,w-2*radius,h),color);
        ui.FillRectangle(new RectF(x,y+radius,radius,h-2*radius),color);
        ui.FillRectangle(new RectF(x+w-radius,y+radius,radius,h-2*radius),color);
        // Ten segments per quarter circle, batched with the rest of the bubble.
        for(int corner=0;corner<4;corner++)
        {
            float cx=x+(corner==0||corner==3?radius:w-radius),cy=y+(corner<2?radius:h-radius);
            float start=corner==0?3.1415927f:corner==1?4.712389f:corner==2?0:1.5707964f;
            for(int i=0;i<10;i++){float a=start+i*.15707964f,b=a+.15707964f;ui.FillTriangle(new Vector2(cx,cy),new Vector2(cx+radius*(float)Math.Cos(a),cy+radius*(float)Math.Sin(a)),new Vector2(cx+radius*(float)Math.Cos(b),cy+radius*(float)Math.Sin(b)),color);}
        }
    UiNoise.End();}
    private void SpeechBubble()
    {
        Rounded(36,329,576,108,30,new Color32(48,65,58,130));
        Rounded(32,324,576,108,30,new Color32(255,245,221));
        UiNoise.Begin();ui.FillTriangle(new Vector2(112,428),new Vector2(142,428),new Vector2(118,446),new Color32(255,245,221));UiNoise.End();
        float nameWidth=Math.Max(180,Math.Min(504,strongFont.Measure(speaker,1.35f/1.5f)+28));
        Rounded(44,295,nameWidth+8,46,23,TitleArt.Cream);
        Rounded(48,299,nameWidth,38,19,TitleArt.Leaf);
        Strong(speaker,62,306,new Color32(255,245,221),1.35f);Text(wrappedDialogue,57,344,new Color32(49,72,62),1.4f,typeAt);
        if(chatSpeech!=null){ButtonGlyph("A",500,448);Text(typeAt<message.Length?"Show all":chatPage+1<chatSpeech.Count?"Next":"Close",522,444,new Color32(49,72,62),1.1f);}
        else if(speaker==OvernightNoticeTitle){ButtonGlyph("A",501,402);Text("Close",523,400,TitleArt.Ink,1.1f);}
    }
    private void DrawGroundMipLegend(Color32 ink)
    {
        Panel(384,24,224,94);
        Strong("Ground mip levels",400,34,ink,1);
        for(int level=0;level<GroundMipPalette.Levels;level++){
            uint rgba=GroundMipPalette.Color(level);float x=400+28*level;
            ui.FillRectangle(new RectF(x,57,20,12),new Color32((byte)(rgba>>24),(byte)(rgba>>16),(byte)(rgba>>8)));
            Text(groundMipLabels[level],x+7,70,ink,.9f);
        }
        Text(renderDebug.GroundMipmaps?"Pink line: "+renderDebug.GroundMipRadius+" tiles from player":"Mipmaps disabled",400,94,ink,.75f);
    }
    private void DrawHud()
    {
        if(screen=="decorate"){DrawDecorating();return;}
        if(screen=="world"&&physicalDraft==null&&Decoration.Available(state)&&!villagers.Doors.Busy(0))DecorBadge();
        var ink=new Color32(49,72,62);
        if(screen=="quick-chat"){DrawQuick(ink);return;}
        if(screen=="world")DrawCues(ink);
        if(screen==ChatEntry.Screen){DrawChat(ink);return;}
        if(screen=="world"&&physicalDraft!=null){DrawPhysicalDraft();return;}
        if(screen=="plot"){
            CanChoosePlot(out string reason);
            Panel(150,24,340,42);Heading(relocate?"Move your little corner":"Find your little corner",168,31,ink,1.05f);
            Panel(28,355,584,101);
            Rounded(41,339,110,34,17,TitleArt.Cream);
            Rounded(44,342,104,28,14,TitleArt.Leaf);
            Strong("Hearth",58,346,new Color32(255,245,221),1.1f);
            Text(reason,48,372,ink,1.13f);
            Text(session.Draft!=null?"Start with 7 x 5 tiles. Expand when there is room.":plotSizeHelp[state.HomeReservedGardenTier(state.ActiveProfile)],48,402,ink,1);
            Text("Stick move   A choose spot   B back",48,430,ink,1.05f);return;
        }
        if(FrameProfile.OverlayVisible&&!AaStudy.Active){
            if(++profileLabelFrames>=30){profileLabelFrames=0;profileNativeLabel="Native: "+NativeShadows.Stats(9)+" slots / "+NativeShadows.Stats(10)/1024+" KiB";profileShadowLabel=(room==0&&terrain.GroundRingActive?"Ring / ":"")+"Shadows: "+NativeShadows.Stats(0)+" pages / "+NativeShadows.Stats(2)+" updated";}
            Text("GX indexed / batched",420,397,ink,.8f);
            Text(profileNativeLabel,420,408,ink,.55f);
            Text(profileShadowLabel,420,419,ink,.55f);
        }
        if(screen=="world"&&room!=0&&!TownShop.IsShop(room)){
            Panel(430,399,185,34);
            Text("C-stick turn view / L recenter",445,406,ink,.95f);
        }
        if(screen=="world"){
            int door=villagers.Doors.Nearby(state,0,facingYaw);
#if ANIMALTOWN_ONLINE_PLAY
            if(OnlineHelicopterInReach())DoorPopover("Fly home",true);
            else
#endif
            if(PostcardPinboardInReach())DoorPopover("Travel postcards",true);
            else if(door>=0||villagers.Doors.Busy(0)){
                bool action=!villagers.Doors.Busy(0);
                string label=action?room==0?state.ResidentOnOvernightTrip(door-1)?"Read notice":buildingPrompt.Enter(state,door):"Exit":villagers.Doors.Actors[0].Phase==DoorPhase.Waiting?"Waiting at door":"Through the doorway";
                DoorPopover(label,action);
            }else if(OfficerInReach)DoorPopover("Browse lost property",true);
        }
        if(clockFade.Opacity>0)clockHud.Draw(ui,clockFade.Opacity);
#if ANIMALTOWN_ONLINE_PLAY
        if(DrawOnlineUi(ink))return;
#endif
        if(TownShop.IsShop(room)&&screen=="world")DrawShopHint(ink);
        if(DrawShopPanel(ink))return;
        if(DrawTravelUi(ink)||DrawMailUi(ink)||DrawJobUi(ink))return;
        if(screen=="dialogue")
        { SpeechBubble();return; }
        if(screen=="map"){DrawMap();return;}
        if(SettingsOpen){DrawSettings();return;}
        if(screen=="save-quit"){
            ui.FillRectangle(new RectF(0,0,640,480),new Color32(19,37,24,96));
            Panel(99,130,442,212);
            Heading(HeadingAtlas.SaveQuit,127,152,ink);
            Text("Save your progress and return to the title screen.",127,190,ink,1.1f);
            for(int i=0;i<2;i++){
                float y=233+i*27;
                string label=i==0?"Keep playing":"Save & Quit";
                if(selected==i){Rounded(115,y,410,25,12,new Color32(221,231,188));Strong("> "+label,127,y,ink,1.2f);}
                else Text("  "+label,127,y,ink,1.2f);
            }
            SaveMenuButtons(308,"Back");
            return;
        }
        if(screen==DaylightLocationMenu.Screen){daylightMenu.Draw(ui,font,headingFont,batchedDrawing?uiShapes:null);return;}
        if(screen==VillagerVisualScreen){DrawVillagerVisuals(ink);return;}
        if(screen=="world"){if(room==0&&runningMinimap.Opacity>0&&mapBackground.Ready)DrawMinimap();if(room==0&&renderDebug.ShowGroundMipBands)DrawGroundMipLegend(ink);return;}
        if((screen=="menu"&&menuTab==0)||screen=="item"){DrawBackpack();return;}
        Panel(45,75,550,350);string title=screen=="menu"?tabs[menuTab]:screen=="post"?"Town hall":screen=="mail"?"Mailbox":"Koban / Lost and Found";
        Heading(title,68,91,ink);
        int total=screen=="menu"?TabCount():screen=="mail"?Math.Max(1,state.MailCount):screen=="lost"?Math.Max(1,LostCount()):7;
        bool compact=screen=="menu"&&menuTab==TestingTab;int page=screen=="mail"?MailboxPages.PageSize:compact?9:8,step=screen=="mail"?22:compact?24:29;float rowScale=screen=="mail"?1.1f:compact?1.2f:1.4f;int first=selected/page*page;
        for(int i=first;i<Math.Min(total,first+page);i++){float y=131+(i-first)*step;if(i==selected){Rounded(57,y,520,step-2,(step-2)*.5f,new Color32(221,231,188));Strong("> "+RowLabel(i),68,y,ink,rowScale);}else Text("  "+RowLabel(i),68,y,ink,rowScale);}
        if(screen=="mail")
        {
            if(state.MailCount>0)Text((first+1)+"-"+Math.Min(total,first+page)+" of "+total,460,100,ink,.9f);
            if(mailPageStatus.Length!=0)Text(mailPageStatus,65,363,ink,.9f);
            Text("Left/Right: page   Up/Down: choose   A: open   B: close",65,392,ink,1);
            return;
        }
        Text(screen=="lost"?(state.Visiting?"Town residents may collect these items. B close":"A collect   X undo visitor removal   B close"):
            TestingFocused(TextureFreeTreesOption)||TestingFocused(TextureFreeBuildingsOption)||TestingFocused(CliffVisibilityOption)?"A toggle and save    B close":
            TestingFocused(VillagerTintOption)?"A toggle    B close":
            TestingFocused(DevConfig.TexturePreloadOption)?"A / Left / Right change   B save   Restart game to apply":
            TestingFocused(DevConfig.Mem1Option)?"A toggle for new loads and captures   B save":
            TestingFocused(AttentionFovOption)?"Left/Right: 30-90 deg   A: reset to 80   B: close":
            TestingFocused(VillagerMipOption)?"Left/Right or A change    B close":
            TestingFocused(SeasonPreviewOption)?"Left/Right: choose   A: apply   B: close":
            TestingFocused(TimePreviewOption)?"Left/Right: 15 min   A: apply   X: select Live   B: close":
            TestingFocused(SnowDarknessOption)||TestingFocused(SnowRimStrengthOption)||TestingFocused(SnowRimSpreadOption)?"Left/Right: adjust live   A: reset   B: save and close":
            screen=="menu"&&menuTab==TestingTab&&TestingOption(selected)==23?"Left/Right: 1 square   A: +1   X: Auto":
            screen=="menu"&&menuTab==TestingTab&&TestingOption(selected)==34?"A: toggle   Pink line marks the mip switch":"Stick / D-pad choose   L/R tabs   A select   B close",65,392,ink,1);
        if(screen=="menu"&&menuTab==TestingTab)Text("Debug options "+(first+1)+"-"+Math.Min(total,first+page)+" / "+total,65,357,ink,1);
    }
    private string RowLabel(int i)
    {
        if(screen=="post"||(screen=="menu"&&menuTab==4)){string[] a={"Deposit up to "+UiFont.Money(1000),"Withdraw up to "+UiFont.Money(1000),"Repay from wallet","Lost and Found","Mailbox","Write a letter","Visit / gate"};return a[i];}
        if(screen=="mail")return MailboxRow(i);
        if(screen=="lost"){int n=LostIndex(i);return n<0?"No lost items":Catalog.Items[state.Town.LostAndFound.ItemAt(n)].Name+(state.Town.LostAndFound.RecoveryIdAt(n)>0?" / visitor removal":"");}
        if(menuTab==0)return (i+1)+". "+Catalog.Items[state.Pockets[i]].Name;
        if(menuTab==1&&JobsLive)return "View errands, town work and rewards";
        if(menuTab==1)return i==0?"Tutorial / daily jobs":state.Town.Residents[i-1].Name+" / friendship "+state.Town.Residents[i-1].Friendship;
        if(menuTab==2){int id=Catalog.EntryAt(i);return Catalog.Items[id].Name+(godMode?" / Free (instant)":state.Owned[id]==0?" (not owned)":" / "+UiFont.Money(Catalog.Items[id].Buy));}
        if(menuTab==3){string[] a={"Roof palette","Exterior palette","Fence style","Mailbox",godMode?"Relocate (free)":"Relocate ("+UiFont.Money(50000)+")","Expand house","Expand garden"};return a[i];}
        return TestingLabel(i);
    }
    private static string ItemActionLabel(PocketAction action,int item)=>action==PocketAction.Place?"Place":PocketMenu.Label(action,item);
    private float ItemActionWidth(int item,string title,int focus)
    {
        int count=PocketMenu.Count(state,focus,room);
        if(actionWidthItem==item&&actionWidthRoom==room&&actionWidthCount==count&&actionWidthTitle==title)return actionWidth;
        float widest=strongFont.Measure(title,1.3f/1.5f);actionRotateOffset=0;
        for(int i=0;i<count;i++){
            PocketAction action=PocketMenu.At(state,focus,room,i);
            float width=20+font.Measure(ItemActionLabel(action,item),1.05f/1.5f);
            if(action==PocketAction.Place){actionRotateOffset=width+10;width=actionRotateOffset+26+font.Measure("Rotate",.9f/1.5f);}
            widest=Math.Max(widest,width);
        }
        actionWidthItem=item;actionWidthRoom=room;actionWidthCount=count;actionWidthTitle=title;
        return actionWidth=(float)Math.Ceiling(widest)+32; // Same 16px padding on both sides.
    }
    private int displayedWallet=-1,displayedCapacity=-1,displayedBagValue=-1;
    private string walletText="",nextPackText="",bagValueText="";
    private void DrawBackpack()
    {
        var ink=new Color32(49,72,62);int rows=state.Capacity/5;float height=78+rows*44;
        bool actions=screen=="item";int focus=actions?slot:selected;
        Rounded(198,57,82,50,24,new Color32(195,109,84));Rounded(210,66,58,28,14,new Color32(255,245,221));
        Bulged(70,73,350,height+7,32,new Color32(53,105,84));Panel(76,77,338,height);
        Heading(tabs[0],96,92,ink);
        if(displayedWallet!=state.Wallet){
            displayedWallet=state.Wallet;
            walletText=UiFont.Money(displayedWallet);
        }
        Rounded(286,94,105,30,15,new Color32(232,183,86));Strong(walletText,298,98,ink,1.15f);
        for(int i=0;i<state.Capacity;i++)
        {
            float x=99+i%5*58,y=144+i/5*44;
            if(i==focus)Rounded(x-3,y-3,54,46,16,new Color32(232,183,86));
            Rounded(x,y,48,40,13,i==focus?new Color32(255,251,238):new Color32(231,228,202));
            int id=state.Pockets[i];
            if(id!=0)itemIcons.Draw(ui,id,new RectF(x+5,y+1,38,38));
            else Rounded(x+21,y+17,6,6,3,new Color32(188,195,166));
        }
        if(state.BackpackTier<2){
            if(displayedCapacity!=state.Capacity){
                displayedCapacity=state.Capacity;
                nextPackText="Next pack: "+(displayedCapacity+10)+" slots";
            }
            Text(nextPackText,436,325,ink,1);Text("Hearth's store",436,349,ink,1);
        }
        int item=state.Pockets[focus];
        if(item==0)return;
        // Follow the actual slot for both the title and action menu. Clamp the
        // panel (including bulges/shadow) above the HUD for all backpack sizes.
        float slotX=99+focus%5*58,slotY=144+focus/5*44;
        bool bound=state.IsJobItem(focus);int actionCount=PocketMenu.Count(state,focus,room);
        string title=itemTitleText.Get(BackpackJobTitle(focus,item));
        float popWidth=actions?ItemActionWidth(item,title,focus):168,popHeight=actions?72+actionCount*18:141;
        string lockedTool="";
#if ANIMALTOWN_ONLINE_PLAY
        if(actions)lockedTool=OnlineToolLock(item);
#endif
        if(lockedTool.Length!=0){popWidth=Math.Max(popWidth,font.Measure(lockedTool,1.05f/1.5f)+32);popHeight+=21;}
        float popX=Math.Min(slotX+66,607-popWidth),popY=Math.Max(80,Math.Min(slotY-12,428-popHeight));
        float pointerY=Math.Max(popY+36,Math.Min(slotY+20,popY+popHeight-36));
        Panel(popX,popY,popWidth,popHeight);
        ui.FillTriangle(new Vector2(popX+2,pointerY-12),new Vector2(popX+2,pointerY+12),new Vector2(slotX+52,slotY+20),new Color32(255,245,221));
        float textX=popX+16;
        Strong(title,textX,popY+12,ink,1.3f);
        if(actions)
        {
            if(lockedTool.Length!=0)Text(lockedTool,textX,popY+49,new Color32(53,105,84),1.05f);
            for(int i=0;i<actionCount;i++){
                float y=popY+56+i*18+(lockedTool.Length==0?0:21);
                PocketAction action=PocketMenu.At(state,focus,room,i);
                bool disabled=action==PocketAction.Equip&&lockedTool.Length!=0;
                if(i==selected&&!disabled)Rounded(popX+10,y-1,popWidth-20,18,9,new Color32(221,231,188));
                if(action==PocketAction.Quit)ButtonGlyph("B",textX,y+1);
                else if(i==selected&&!disabled)ButtonGlyph("A",textX,y+1);
                Text(bound?(i==0?"Details":"Close"):ItemActionLabel(action,item),textX+20,y,disabled?new Color32(119,122,107):ink,1.05f);
                if(action==PocketAction.Place){ButtonGlyph("R",textX+actionRotateOffset,y+1);Text("Rotate",textX+actionRotateOffset+26,y+1,ink,.9f);}
            }
        }
        else
        {
            int money=Catalog.MoneyValue(item);
            if(money>0&&money!=displayedBagValue){
                displayedBagValue=money;
                bagValueText="Value: "+UiFont.Money(money);
            }
            Text(money>0?bagValueText:"One item",textX,popY+69,ink,1.05f);
            ButtonGlyph("A",textX,popY+102);
            Strong("Item actions",textX+20,popY+101,ink,1.05f);
        }
    }
    private void DrawMinimap()
    {
        byte opacity=runningMinimap.Opacity;
        Rounded(MapBackground.MinimapLeft+4,MapBackground.MinimapTop+5,MapBackground.MinimapSize,MapBackground.MinimapSize,MapBackground.MinimapRadius,new Color32(49,72,62,(byte)(130*opacity/255)));
        mapBackground.DrawMinimap(ui,opacity,state.X,state.Z);
        MinimapMarker(32,26,new Color32(187,107,71),3);
        MinimapMarker(50,26,new Color32(132,96,155),3);
        if(state.Town.Koban.Enabled)MinimapMarker(state.Town.Koban.X+1.5f,state.Town.Koban.Z+1.5f,new Color32(73,119,144),3);
        for(int p=0;p<GameState.ProfileCount;p++)if(state.HomePlaced(p))MinimapMarker(state.HomeX(p)+3,state.HomeZ(p)+3,new Color32(220,182,124),4);
        MinimapMarker(state.X,state.Z,new Color32(35,49,44),6,true);
        MinimapMarker(state.X,state.Z,Color32.White,4,true);
    }
    private void MinimapMarker(float x,float z,Color32 color,float size,bool player=false)
    {
        if(!mapBackground.MinimapPosition(x,z,player,out var p))return;
        color.A=runningMinimap.Opacity;
        ui.FillRectangle(new RectF(p.X-size*.5f,p.Y-size*.5f,size,size),color);
    }
    private Color32 MapTileColor(int x,int z)
    { return MapBackground.TileColor(state.Town.At(x,z)); }
    private void DrawMap()
    {
        Panel(65,65,510,365);Heading(HeadingAtlas.Map,85,79,new Color32(49,72,62));Text(mapBackground.Dimensions,310,83,new Color32(49,72,62),1.2f);
        const float left=160,top=115,scale=MapBackground.Scale;
        var storeColor=new Color32(187,107,71);
        var postOfficeColor=new Color32(132,96,155);
        var kobanColor=new Color32(73,119,144);
        var helipadColor=new Color32(81,98,130);
        var homeColor=new Color32(220,182,124,180);
        var villagerHouseColor=new Color32(94,64,48);
        var villagerColor=new Color32(153,76,103);
        if(batchedDrawing&&mapBackground.Ready)mapBackground.Draw(ui);
        else for(int z=0;z<Town.Height;z+=5)for(int x=0;x<Town.Width;x+=5)
            ui.FillRectangle(new RectF(left+x*scale,top+z*scale,Math.Min(5,Town.Width-x)*scale,Math.Min(5,Town.Height-z)*scale),MapTileColor(Math.Min(x+2,Town.Width-1),Math.Min(z+2,Town.Height-1)));
        for(int i=0;i<=Town.ScreenColumns;i++)
        {
            float offset=Math.Min(i*Town.ScreenTileSize,Town.Width)*scale;
            ui.FillRectangle(new RectF(left+offset,top,1,MapBackground.MapHeight),new Color32(235,235,206,140));
            if(i<Town.ScreenColumns)Text(mapBackground.Columns[i],left+offset+3,top+MapBackground.MapHeight+7,Color32.Black,.75f);
        }
        for(int i=0;i<=Town.ScreenRows;i++)
        {
            float offset=Math.Min(i*Town.ScreenTileSize,Town.Height)*scale;
            ui.FillRectangle(new RectF(left,top+offset,MapBackground.Size,1),new Color32(235,235,206,140));
            if(i<Town.ScreenRows)Text(mapBackground.Rows[i],445,top+offset+3,Color32.Black,.8f);
        }
        for(int i=0;i<state.Town.GroundCount;i++){var g=state.Town.Ground[i];if(g.Kind==3)ui.FillRectangle(new RectF(left+g.X*scale,top+g.Z*scale,2,2),new Color32(45,106,60));}
        ui.FillRectangle(new RectF(left+32*scale,top+26*scale,4,4),storeColor);
        ui.FillRectangle(new RectF(left+50*scale,top+26*scale,4,4),postOfficeColor);
        if(state.Town.Koban.Enabled)ui.FillRectangle(new RectF(left+(state.Town.Koban.X+1.5f)*scale-2,top+(state.Town.Koban.Z+1.5f)*scale-2,4,4),kobanColor);
        ui.FillRectangle(new RectF(left+36*scale,top+9*scale,4,4),helipadColor);
        for(int p=0;p<GameState.ProfileCount;p++)if(state.HomePlaced(p))ui.FillRectangle(new RectF(left+state.HomeX(p)*scale,top+state.HomeZ(p)*scale,GameState.GardenWidths[state.HomeGardenTier(p)]*scale,GameState.GardenHeights[state.HomeGardenTier(p)]*scale),homeColor);
        foreach(var villager in state.Town.Residents)
            ui.FillRectangle(new RectF(left+(villager.HomeX+1.5f)*scale-2,top+(villager.HomeZ+1.5f)*scale-2,4,4),villagerHouseColor);
        for(int npc=0;npc<Town.NpcActorCount;npc++){
            if(!state.NpcPresent(npc))continue;
            var villager=state.Town.NpcAt(npc);
            ui.FillRectangle(new RectF(left+villager.X*scale,top+villager.Z*scale,3,3),villagerColor);
        }
        float mapX=state.X,mapZ=state.Z;if(room!=0)BuildingWorld.Entrance(state,BuildingWorld.Building(room),out mapX,out mapZ);
        ui.FillRectangle(new RectF(left+mapX*scale,top+mapZ*scale,4,4),Color32.White);

        var ink=new Color32(49,72,62);
        Strong("Legend",464,126,ink,1.15f);
        DrawMapLegendEntry("Villager houses",148,villagerHouseColor);
        DrawMapLegendEntry("Player homes",168,homeColor);
        DrawMapLegendEntry("Store",188,storeColor);
        DrawMapLegendEntry("Post office",208,postOfficeColor);
        DrawMapLegendEntry("Koban",228,kobanColor);
        DrawMapLegendEntry("Helipad",248,helipadColor);
        DrawMapLegendEntry("Villagers",268,villagerColor);
        DrawMapLegendEntry("You",288,Color32.White);
    }

    private void DrawMapLegendEntry(string label,float y,Color32 color)
    {
        var ink=new Color32(49,72,62);
        ui.FillRectangle(new RectF(464,y+3,10,10),ink);
        ui.FillRectangle(new RectF(465,y+4,8,8),color);
        Text(label,479,y,ink,.95f);
    }
}
