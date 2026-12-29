using System;
using Dolphin.Graphics;
using Dolphin.Timing;
using Dolphin.Diagnostics;
using Dolphin.Input;
using Hypercube;
using Hypercube.GameCube;
using AnimalTown;

// Guest-clock CPU/submission timings. GPU wait is blocking duration, not GPU time.
// Pixel telemetry can be read from unmodified real hardware output as well as Dolphin.
internal static class FrameProfile
{
    internal static readonly RenderCounters Counters=new RenderCounters();
    internal static int Mode {get;private set;}
    internal static bool Enabled {get=>Mode!=0;set=>SetMode(value?2:0);}
    internal static bool OverlayVisible=>Mode==2;
    internal static string Status="Off";
    private static ProfileCapture? capture;
    private static uint session,sequence,memorySequence,memoryWireSequence;
    private static int sceneState,sceneWaitCalls;
    private static readonly int[] identity=new int[16],memoryPacket=new int[16],memory=new int[32],memoryWire=new int[32];
    private static readonly int[] network=new int[16],qualificationPacket=new int[16],onlineCounters=new int[8],serviceCounters=new int[8];
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
    private static readonly ProfileMemoryTrace trace=new ProfileMemoryTrace();
    private static int[] heap=>trace.Sample;
    private static int FrozenPackets=>trace.PacketCount;
    private static int memoryScene=-1,memoryRoom=-1;
    private static void ClearMemoryContext()
    {
        if(!trace.Enabled)return;
        memoryScene=memoryRoom=-1;
        for(int i=91;i<=98;i++)heap[i]=-1; // No town context during setup.
    }
    // Called outside the residency grant. Copy scalar owner charges only, so the
    // profiler cannot keep a town or an obsolete load alive across teardown.
    internal static void MemoryContext(VisualMemoryPressure pressure,int buildings,int scene,int room)
    {
        if(!Recording||!trace.Enabled)return;
        bool newWait=pressure.WaitingPeakBytes>0&&heap[93]<=0;
        heap[91]=buildings;heap[92]=pressure.ReservedBytes;heap[93]=pressure.WaitingPeakBytes;
        heap[94]=pressure.Denials;heap[95]=pressure.LastDenial;heap[96]=pressure.DeniedBytes;
        heap[97]=pressure.ManagedRequestBytes;heap[98]=pressure.ManagedLargestBytes;
        if(memoryScene==scene&&memoryRoom==room&&!newWait&&pressure.ReservedBytes<=trace.PeakReserved)return;
        memoryScene=scene;memoryRoom=room;
        SampleMemory(true);
    }
#else
    private static readonly int[] heap=new int[16];
    private const int FrozenPackets=ProfileQualificationExport.PacketCount;
#endif
    private static readonly uint[] sourceIdentity=new uint[5];
    private static long memoryAt,memoryWireAt;
    private static int memoryPart,memoryHold,checkpoint,warmQueued;
    private static bool warmTerrain,frameOpen,capturePendingFrame,onlineScope,serviceScope;
    private static int framePhase,capturePhase,exportIndex,exportHold,exportCrc;
    private static uint frozenSequence,budgetDenials,onlineBudgetAt,onlineAllocationsAt;
    private static bool liveReady;
    private static int liveCycle;
    private static uint liveSequence,livePacked,livePlayerX,livePlayerZ,liveEyeX,liveEyeY,liveEyeZ,liveTargetX,liveTargetY,liveTargetZ,liveRemoteMask;
    private static bool Recording=>capture!=null&&!capture.Frozen&&!capturePendingFrame;
    internal static bool InputConsumed {get;private set;}
    internal static void SetMode(int mode)
    {
        if(mode==Mode)return;
        bool starting=Mode==0;
        bool releasing=capture!=null;
        if(releasing){NativeFrame.NetworkWindow(0);NativeFrame.AllocationWindow(0);}
        capture=null;Mode=mode;previous=0;capturePhase=0;
        if(releasing)AnimalTown.GameCube.NativeTexturePages.Collect();
        if(starting){session=unchecked((uint)Clock.Timestamp+(session+1)*2654435761u);sequence=0;sceneState=sceneWaitCalls=0;memoryAt=0;memoryPart=memoryHold=0;Array.Clear(current,0,current.Length);Array.Clear(detailTime,0,detailTime.Length);Array.Clear(currentSubmissions,0,currentSubmissions.Length);}
        if(mode!=0){
            SampleMemory(true);
            if(mode==3){
                StartCapture();
            }
            if(starting)DebugOverlay.WriteLine("ANIMALTOWN PROFILE BUILD "+BuildInfo.Version+" "+BuildInfo.Commit);
        }
        Status=mode==3&&capture==null?"Capture refused: low memory; counters active":DevConfig.ProfilingLabel(Mode);
        if(mode==0){NativeFrame.Reset(0);AnimalTown.GameCube.NativeTexturePages.Collect();}
    }
    internal static void DumpCapture()
    {
        var saved=capture;if(saved==null){DebugOverlay.WriteLine("ANIMALTOWN PROFILE: select Capture first");return;}
        if(!saved.Frozen){FreezeCapture();return;}
        WriteFrozenLogs(saved);
    }
    private static void StartCapture()
    {
        if(capture!=null){NativeFrame.NetworkWindow(0);NativeFrame.AllocationWindow(0);}
        capture=null;Mode=3;previous=0;capturePhase=0;
        Array.Clear(network,0,network.Length);
        SampleMemory(true);
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        trace.Reset(NativeMemory.Mem1Enabled);
        ClearMemoryContext();
#endif
        NativeFrame.QualificationMemory(heap);
        if(!ProfileCapture.CanAdmit(heap)){Mode=1;Status="Capture refused: low memory; counters active";return;}
        session=unchecked((uint)Clock.Timestamp+(session+1)*2654435761u);sequence=0;
        try{capture=new ProfileCapture(session,1);}catch(OutOfMemoryException){Mode=1;Status="Capture refused: low memory; counters active";return;}
        capturePendingFrame=frameOpen;budgetDenials=0;onlineScope=serviceScope=false;
        liveReady=false;liveCycle=0;
        if(!ProfileQualificationExport.ReadSourceIdentity(BuildInfo.ContentIdentity,sourceIdentity))capture.Invalidate(ProfileCapture.InvalidIdentity);
        ObserveHeap(capture);
        long anchor=Clock.Timestamp;capture.BeginObservationWindow(anchor);
        NativeFrame.CaptureStart(session,sequence,unchecked((uint)anchor),unchecked((uint)((ulong)anchor>>32)));
        NativeFrame.AllocationWindow(1);
        NativeFrame.NetworkWindow(1);
        Status="Capture recording";
    }
    private static void FreezeCapture()
    {
        var saved=capture;if(saved==null||saved.Frozen)return;
        NativeFrame.NetworkWindow(0);
        NativeFrame.AllocationWindow(0);saved.ObserveAllocationWindow(NativeFrame.AllocationCount(),NativeFrame.AllocationValid()==1);
        saved.EndObservationWindow(Clock.Timestamp);
        SampleMemory(true);
        if(!Recording)ObserveHeap(saved);
        if(NativeFrame.NetworkSnapshot(network)!=1||NativeFrame.NetworkTimingValid()!=1||network[0]!=1||(network[1]&79)!=79||(network[2]&3)!=3)
            saved.Invalidate(ProfileCapture.InvalidNetwork);
        saved.ObserveNetworkMaximum(NativeFrame.NetworkMaximum());
        saved.Freeze();frozenSequence=sequence;exportIndex=exportHold=0;
        exportCrc=ProfileQualificationExport.AggregateCrc(saved,heap,memory,sourceIdentity,network);
        WriteFrozenLogs(saved);PrepareQualificationPacket();
        Status="Capture frozen / L+R+Left: dismiss";
    }
    private static void WriteFrozenLogs(ProfileCapture saved)
    {
        NativeFrame.Dump(saved.Words,saved.Count,ProfileCapture.Capacity,memory,saved.Session,saved.Total);
        NativeFrame.DumpMetrics(saved.IntervalHistogram,saved.PhasePeaks,saved.Events,saved.EventCount,saved.DroppedEvents,saved.Session);
        for(int i=0;i<ProfileQualificationExport.PacketCount;i++)
            if(ProfileQualificationExport.WritePacket(saved,heap,memory,sourceIdentity,network,frozenSequence,i,exportCrc,qualificationPacket))NativeFrame.DumpQualificationPacket(qualificationPacket);
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        if(trace.Enabled)
            for(int i=0;i<ProfileQualificationExport.MemoryPacketCount;i++)
                if(ProfileQualificationExport.WriteMemoryPacket(saved,trace,frozenSequence,i,qualificationPacket))NativeFrame.DumpQualificationPacket(qualificationPacket);
#endif
        PrepareQualificationPacket();
    }
    private static void PrepareQualificationPacket()
    {
        var saved=capture;
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        if(trace.Enabled&&saved!=null&&exportIndex>=ProfileQualificationExport.PacketCount){
            ProfileQualificationExport.WriteMemoryPacket(saved,trace,frozenSequence,exportIndex-ProfileQualificationExport.PacketCount,qualificationPacket);
            return;
        }
#endif
        if(saved!=null&&saved.Frozen)ProfileQualificationExport.WritePacket(saved,heap,memory,sourceIdentity,network,frozenSequence,exportIndex,exportCrc,qualificationPacket);
    }
    internal static bool Controls(ControllerState pad)
    {
        InputConsumed=false;
        if(!DebugMenuSettings.Visible||!pad.L.IsHeld||!pad.R.IsHeld)return false;
        var held=pad.HeldButtons&~(ControllerButton.L|ControllerButton.R);
        if(held==0)return InputConsumed=true;
        if(held==ControllerButton.X){if(pad.X.WasPressed)StartCapture();return InputConsumed=true;}
        if(held==ControllerButton.DPadRight&&capture!=null){if(pad.DPadRight.WasPressed)FreezeCapture();return InputConsumed=true;}
        if(held==ControllerButton.DPadLeft&&capture!=null)
        {
            if(pad.DPadLeft.WasPressed){NativeFrame.NetworkWindow(0);NativeFrame.AllocationWindow(0);capture=null;Mode=1;previous=0;Status="Counters active";}
            return InputConsumed=true;
        }
        if(held==ControllerButton.Z){if(pad.Z.WasPressed)Enabled=!OverlayVisible;return InputConsumed=true;}
        return false;
    }
    internal static void Checkpoint(int stage){if(!Enabled)return;checkpoint=stage;SampleMemory(true);capture?.Event(sequence,(uint)stage,(uint)Clock.Timestamp,(uint)memory[5]);}
    internal static void PollMemory(){if(Enabled)SampleMemory();}
    internal static void TerrainState(bool enabled,int queued){warmTerrain=enabled;warmQueued=queued;}
    internal static void AdapterBegin()
    {if(capture!=null&&!capture.Frozen)capture.ObserveAdapterBegin(sequence,Clock.Timestamp);}
    internal static void QualificationEvent(uint kind,uint first,uint second)
    {
        if(!Enabled)return;long clock=Clock.Timestamp;
        NativeFrame.QualificationEvent(kind,session,first,second,unchecked((uint)clock),unchecked((uint)((ulong)clock>>32)));
    }
    private static int Coordinate(float value)
    {
        if(float.IsNaN(value)||value< -32768||value>=32768){capture?.ObservationInvalid(ProfileCapture.ObservationNumericInvalid);return 0;}
        return(int)(value*65536f);
    }
    internal static void Scene(int room,int kind,float playerX,float playerZ,bool cameraValid,float eyeX,float eyeY,float eyeZ,float targetX,float targetY,float targetZ,uint weather,uint npcDraw,uint remoteDraw)
    {
        if(!Recording)return;
        int px=Coordinate(playerX),pz=Coordinate(playerZ),ex=Coordinate(eyeX),ey=Coordinate(eyeY),ez=Coordinate(eyeZ),tx=Coordinate(targetX),ty=Coordinate(targetY),tz=Coordinate(targetZ);
        liveSequence=sequence+1;
        capture!.ObserveScene(liveSequence,room,kind,px,pz,cameraValid,ex,ey,ez,tx,ty,tz,weather,npcDraw,remoteDraw);
        uint flags=1u|(cameraValid?8u:0u)|((weather&ProfileCapture.WeatherTownWinter)!=0?16u:0u)|((weather&ProfileCapture.WeatherSnowDrawn)!=0?32u:0u)|((weather&ProfileCapture.WeatherVisibleTerrainComplete)!=0?128u:0u);
        livePacked=unchecked((uint)room)&255u|(flags<<16);livePlayerX=unchecked((uint)px);livePlayerZ=unchecked((uint)pz);
        liveEyeX=unchecked((uint)ex);liveEyeY=unchecked((uint)ey);liveEyeZ=unchecked((uint)ez);liveTargetX=unchecked((uint)tx);liveTargetY=unchecked((uint)ty);liveTargetZ=unchecked((uint)tz);
        liveRemoteMask=remoteDraw;liveReady=true;
    }
    internal static void OfflineSceneConnection()
    {
        if(!Recording||!liveReady)return;
        capture!.ObserveSceneConnection(liveSequence,false,0,255,0,false,0,false,0,0,0,0,0,false,0,0,0);
        livePacked|=3u<<8;
    }
#if ANIMALTOWN_ONLINE_PLAY
    internal static void OnlineSceneConnection(OnlinePlayVisit? visit)
    {
        if(visit==null){OfflineSceneConnection();return;}
        if(!Recording||!liveReady)return;
        var connection=visit.Connection;uint roster=0;for(int slot=0;slot<3;slot++)if(visit.State.Humans[slot].Present)roster|=1u<<slot;
        capture!.ObserveSceneConnection(liveSequence,true,connection.Epoch,connection.LocalSlot,connection.Generation,connection.RosterValidated,roster,
            connection.UpgradeValidated,connection.RequestProtocolLength,connection.RequestProtocolHash,connection.ResponseStatus,connection.ResponseProtocolLength,connection.ResponseProtocolHash,
            connection.PongValidated,connection.PongHeader0,connection.PongHeader1,connection.PongHeader2);
        livePacked|=((uint)connection.LocalSlot&3u)<<8|(roster&7u)<<10|(liveRemoteMask&7u)<<13|2u<<16;
        if(connection.RosterValidated)livePacked|=4u<<16;
        if(visit.Recovering||visit.State.NeedsSnapshot)livePacked|=64u<<16;
    }
#endif
    private static void PrepareLivePacket()
    {
        if(!Recording||!liveReady)return;
        int part=liveCycle/2;
        if(part==0||part==2)ProfileQualificationExport.WriteLivePacket(capture!,liveSequence,0x90,livePacked,livePlayerX,livePlayerZ,qualificationPacket);
        else if(part==1)ProfileQualificationExport.WriteLivePacket(capture!,liveSequence,0x91,liveEyeX,liveEyeY,liveEyeZ,qualificationPacket);
        else ProfileQualificationExport.WriteLivePacket(capture!,liveSequence,0x92,liveTargetX,liveTargetY,liveTargetZ,qualificationPacket);
        liveCycle=(liveCycle+1)%8;
    }
    private static void SampleMemory(bool force=false)
    {
        if(capture!=null&&capture.Frozen)return;
        long now=Clock.Timestamp;if(!force&&memoryAt!=0&&now-memoryAt<250000)return;
        NativeFrame.Memory(memory);memoryAt=now;memorySequence++;
        if(Recording)ObserveHeap(capture!);
    }
    private static void ObserveHeap(ProfileCapture saved)
    {
        NativeFrame.QualificationMemory(heap);saved.ObserveHeap(heap);
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        if(!trace.Enabled)return;
        heap[90]=TextureCache.ResidentBytes;
        heap[99]=unchecked((int)sequence);
        heap[100]=checkpoint|((memoryScene<0?0:sceneState)<<8)|((memoryScene&255)<<16);
        heap[101]=memoryRoom;
        trace.Observe(heap);
#endif
    }
    internal static int CulledObjects,AnimationUpdates;
    private static readonly long[] current=new long[16];
    private static readonly int[] data=new int[32];
    private static readonly int[] detail=new int[16],native=new int[8];
    private static readonly long[] detailTime=new long[5];
    internal static int RecycledSections;
    private static readonly int[] submissions=new int[16],currentSubmissions=new int[16];
    internal static int SubmissionStart()=>Enabled?GpuProfiler.Snapshot().DrawSubmissions:0;
    internal static void SubmissionEnd(int slot,int start){if(Enabled)currentSubmissions[slot+3]+=GpuProfiler.Snapshot().DrawSubmissions-start;}
    private static long previous;
    internal static long Start()=>Enabled?Clock.Timestamp:0;
    // The pixel protocol identifies missing terrain; model/building waits can
    // otherwise look like ordinary world frames. Trace only state changes,
    // without clock reads or per-frame formatting in normal play.
    internal static void SceneState(int state)
    {
        if(!Enabled)return;
        if(sceneState!=state){
            sceneState=state;
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
            if(Recording&&trace.Enabled)SampleMemory(true);
#endif
            DebugOverlay.WriteLine("ANIMALTOWN SCENE STATE session="+session+" frame="+(sequence+1)+" kind="+state+" waits="+sceneWaitCalls);
        }
        // Loading presentations can repeat the previous pixel sequence. Count
        // them explicitly so a readiness pause cannot disappear as video repeats.
        if(state!=0)sceneWaitCalls++;
    }
    // Slow-update provenance complements the pixel phases without extending
    // their wire format. Normal play performs no clock reads or formatting.
    internal static void SlowUpdate(string scope,long start,int tick=0,int threshold=5000)
    {
        if(!Enabled||start==0)return;
        long elapsed=Clock.Timestamp-start;
        if(elapsed>=threshold)DebugOverlay.WriteLine("ANIMALTOWN SLOW UPDATE "+scope+" session="+session+" frame="+(sequence+1)+" tick="+tick+" us="+elapsed);
    }
    internal static void Add(int slot,long microseconds){if(Enabled)current[slot]+=microseconds;}
    internal static void End(int slot,long start){if(Enabled&&start!=0)current[slot]+=Clock.Timestamp-start;}
    internal static void Begin()
    {
        BeginFrame(1);
    }
    private static long nextOverlayMemory;
    private static void BeginFrame(int phase)
    {
        // The SDK overlay is independent of frame capture. Sample on the
        // application thread before drawing, never from a GX callback.
        if(!DebugOverlay.PerformanceVisible)nextOverlayMemory=0;
        else{
            long now=Clock.Timestamp;
            if(now>=nextOverlayMemory){
                NativeMemory.Overlay(TextureCache.IdleBytes);
                nextOverlayMemory=now+250000;
            }
        }
        if(phase!=1)liveReady=false;
        frameOpen=true;framePhase=phase;Counters.Reset();AnimationUpdates=RecycledSections=0;NativeFrame.Reset(Enabled?1:0);if(!Enabled)return;
        if(Recording)
        {
            if(capturePhase!=0&&capturePhase!=phase){capture!.Invalidate(ProfileCapture.MixedPresentationPhases);previous=0;}
            capturePhase=phase;
        }
        SampleMemory();for(int i=0;i<16;i++){current[i]=0;currentSubmissions[i]=0;}for(int i=0;i<5;i++)detailTime[i]=0;CulledObjects=0;
    }
    internal static void CancelFrame()
    {
        frameOpen=false;previous=0;
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        // A capture can span teardown, setup and a second town session.
        ClearMemoryContext();
#endif
    }
    internal static void CancelOpenFrame(){frameOpen=false;}
    internal static void BeginSetupFrame(){if(frameOpen&&framePhase==2)return;if(frameOpen)CancelFrame();BeginFrame(2);}
    internal static void BeginSetupOperation()
    {
        BeginSetupFrame();
        if(Recording&&capture!.Total==0&&previous==0)
        {
            // Prime both clocks before the first synchronous setup work.
            // Ordinary captures still discard their unprimed first interval.
            capture.ObservePresentation(NativeFrame.Retraces(),NativeFrame.Presentations());
            PrepareLivePacket();
            previous=Clock.Timestamp;
        }
    }
    internal static void CompleteSetupFrame()
    {
        Complete(GpuProfiler.Snapshot().Triangles,0,0,128,0,0,false,false,false);
    }
    internal static bool RecordingSetup=>Recording&&capturePhase==2;
    internal static void FreezeSetupCapture(){if(RecordingSetup)FreezeCapture();}
    internal static long BeginOnline()
    {
        if(!Recording)return 0;
        if(onlineScope){capture!.Invalidate(ProfileCapture.InvalidScope);return 0;}
        onlineScope=true;
        NativeFrame.Snapshot(onlineCounters);onlineAllocationsAt=unchecked((uint)onlineCounters[0]);onlineBudgetAt=budgetDenials;
        return Clock.Timestamp;
    }
    internal static void EndOnline(long at)
    {
        if(at==0)return;onlineScope=false;if(!Recording)return;long elapsed=Clock.Timestamp-at;
        NativeFrame.Snapshot(onlineCounters);uint count=unchecked((uint)onlineCounters[0]);
        if(count<onlineAllocationsAt||budgetDenials<onlineBudgetAt){capture!.Invalidate(ProfileCapture.InvalidScope);return;}
        capture!.ObserveOnline(elapsed,count-onlineAllocationsAt,budgetDenials-onlineBudgetAt);
    }
    internal static void BudgetDenied()
    {
        if(!Recording)return;
        if(budgetDenials==uint.MaxValue)capture!.Invalidate(ProfileCapture.CounterOverflow);else budgetDenials++;
    }
    internal static void Service()
    {
        if(!Recording){NativeFrame.Service();return;}
        if(serviceScope){capture!.Invalidate(ProfileCapture.InvalidScope);NativeFrame.Service();return;}
        serviceScope=true;
        NativeFrame.Snapshot(serviceCounters);uint before=unchecked((uint)serviceCounters[0]);long at=Clock.Timestamp;
        try{NativeFrame.Service();}
        finally
        {
            serviceScope=false;
            long elapsed=Clock.Timestamp-at;NativeFrame.Snapshot(serviceCounters);uint after=unchecked((uint)serviceCounters[0]);
            if(Recording)
            {
                if(after<before)capture!.Invalidate(ProfileCapture.InvalidScope);
                else capture!.ObserveService(elapsed,after-before);
            }
        }
    }
    internal static void DetailEnd(int slot,long at){if(Enabled&&at!=0)detailTime[slot]+=Clock.Timestamp-at;}
    internal static void Complete(int triangles,int terrainTriangles,int rejected,int scenario,int terrainBuilds,int movement,bool groundRing,bool groundUpload,bool shadowDeferred)
    {
        if(!frameOpen)return;frameOpen=false;
        if(!Enabled)return;
        if(capture!=null&&capture.Frozen)
        {
            if(++exportHold==2){exportHold=0;exportIndex=(exportIndex+1)%FrozenPackets;PrepareQualificationPacket();}
            return;
        }
        long now=Clock.Timestamp;current[12]=previous==0?0:now-previous;previous=now;
        RenderTelemetry.CaptureCompletedFrame(Counters);
        current[10]=Counters.GpuWaitMicroseconds;current[11]=Counters.RetraceWaitMicroseconds;
        // 0.1 ms units support 6.55-second frames without hiding slow paths.
        // Simulation excludes the once-per-render animation phase.
        current[6]=Math.Max(0,current[6]-current[15]);
        current[7]=Math.Max(0,current[7]-current[3]);
        sequence++;data[0]=0x4154;data[1]=6;data[2]=(int)(sequence&65535);data[3]=0;
        for(int i=0;i<16;i++){if(current[i]/100>65535)data[3]|=1<<i;data[4+i]=(int)Math.Min(65535,current[i]/100);}
        data[30]=scenario;data[31]=0;
        data[20]=triangles&65535;data[21]=(int)((uint)triangles>>16);data[22]=terrainTriangles;data[23]=Math.Min(255,terrainBuilds)|(Math.Min(7,AnimationUpdates)<<8)|(movement>0?4096:0)|(movement==2?8192:0)|(groundRing?16384:0)|(groundUpload?32768:0)|(shadowDeferred?2048:0);data[24]=CulledObjects;
        Counters.CulledObjects=CulledObjects;
        data[25]=TextureCache.ResidentBytes/1024;data[26]=Counters.DrawingApiCalls;data[27]=Counters.MaterialChanges;data[28]=Counters.DrawSubmissions;data[29]=Counters.TextureBindings;
        for(int i=0;i<31;i++)data[31]^=data[i]&65535;
        for(int i=0;i<16;i++)submissions[i]=currentSubmissions[i];
        submissions[0]=0x4153;submissions[1]=1;submissions[2]=(int)(sequence&65535);submissions[15]=0;
        for(int i=0;i<15;i++){submissions[i]=Math.Min(65535,submissions[i]);submissions[15]^=submissions[i];}
        NativeFrame.Snapshot(native);detail[0]=0x4144;detail[1]=(int)(sequence&65535);
        for(int i=0;i<5;i++)detail[i+2]=(int)Math.Min(65535,detailTime[i]/100);
        detail[7]=Math.Min(65535,native[0]);detail[8]=Math.Min(4095,native[1])|(Math.Min(15,native[7])<<12);
        detail[9]=Math.Min(255,native[5]+native[6])|(Math.Min(255,NativeShadows.Stats(2))<<8);
        detail[10]=Math.Min(65535,native[2]);detail[11]=Math.Min(65535,native[3]);detail[12]=Math.Min(65535,native[4]);
        detail[13]=Math.Min(65535,Counters.BufferGrowths);detail[14]=Math.Min(65535,RecycledSections);detail[15]=0;
        for(int i=0;i<15;i++)detail[15]^=detail[i];
        uint interval=(uint)Math.Min(uint.MaxValue,Math.Max(0,current[12]));
        if(capturePendingFrame){capturePendingFrame=false;capture?.ObservePresentation(NativeFrame.Retraces(),NativeFrame.Presentations());}
        else if(Recording)
        {
            capture!.ObservePresentationPhase(framePhase);
            capture!.Record(sequence,current[12],data,memory);
            capture.ObservePresentation(NativeFrame.Retraces(),NativeFrame.Presentations());
        }
        PrepareLivePacket();
        if(OverlayVisible)PrepareWire(now,interval);
        int pathIndex=AaStudy.CaptureIndex;PathProfile.Record(pathIndex,current,native);
        AaStudy.Record(current[12],current[10],current[11],current[1],Counters.DrawSubmissions,triangles);
        PathProfile.Flush(pathIndex);
    }
    private static void PrepareWire(long now,uint interval)
    {
        if(memoryPart==0&&memoryHold==0){Array.Copy(memory,memoryWire,memory.Length);memoryWireSequence=memorySequence;memoryWireAt=memoryAt;}
        memoryPacket[0]=0x414d;memoryPacket[1]=1;Pair(memoryPacket,2,session);Pair(memoryPacket,4,memoryWireSequence);memoryPacket[6]=memoryPart;
        for(int i=0;i<4;i++)Pair(memoryPacket,7+i*2,unchecked((uint)memoryWire[memoryPart*4+i]));
        memoryPacket[15]=ProfileCapture.Crc(65535,memoryPacket,15);
        identity[0]=0x4149;identity[1]=1;Pair(identity,2,session);Pair(identity,4,sequence);Pair(identity,6,interval);
        identity[8]=Mode|(warmTerrain?256:0)|(checkpoint<<10);Pair(identity,9,memoryWireSequence);
        identity[11]=(int)Math.Min(65535,Math.Max(0,now-memoryWireAt)/1000);identity[12]=Math.Min(65535,warmQueued);identity[13]=VideoOptions.FullResolutionAa?1:0;identity[14]=0;
        int crc=ProfileCapture.Crc(65535,data,32);crc=ProfileCapture.Crc(crc,detail,16);crc=ProfileCapture.Crc(crc,submissions,16);crc=ProfileCapture.Crc(crc,memoryPacket,16);
        identity[15]=ProfileCapture.Crc(crc,identity,15);
        if(++memoryHold==2){memoryHold=0;memoryPart=(memoryPart+1)%8;}
    }
    internal static void Draw(Draw2D ui)
    {
        if(capture!=null&&capture.Frozen){Band(ui,qualificationPacket,368);return;}
        if(Recording&&liveReady){Band(ui,qualificationPacket,368);return;}
        if(!OverlayVisible||AaStudy.Active)return;long start=Clock.Timestamp;
        Band(ui,identity,400);Band(ui,memoryPacket,384);
        ui.FillRectangle(new RectF(0,448,640,32),new Color32(16,16,16));
        for(int at=0;at<512;){int length=Hypercube.TelemetryRuns.Length(data,at);if(Hypercube.TelemetryRuns.Lit(data,at))ui.FillRectangle(new RectF(at%64*10,448+at/64*4,length*10,4),new Color32(240,240,240));at+=length;}
        ui.FillRectangle(new RectF(0,432,640,16),new Color32(16,16,16));
        for(int at=0;at<256;){int length=Hypercube.TelemetryRuns.Length(detail,at);if(Hypercube.TelemetryRuns.Lit(detail,at))ui.FillRectangle(new RectF(at%64*10,432+at/64*4,length*10,4),new Color32(240,240,240));at+=length;}
        ui.FillRectangle(new RectF(0,416,640,16),new Color32(16,16,16));
        for(int at=0;at<256;){int length=Hypercube.TelemetryRuns.Length(submissions,at);if(Hypercube.TelemetryRuns.Lit(submissions,at))ui.FillRectangle(new RectF(at%64*10,416+at/64*4,length*10,4),new Color32(240,240,240));at+=length;}
        current[14]+=Clock.Timestamp-start;
    }
    private static void Pair(int[] packet,int at,uint value){packet[at]=(int)(value&65535);packet[at+1]=(int)(value>>16);}
    private static void Band(Draw2D ui,int[] packet,int y)
    {
        ui.FillRectangle(new RectF(0,y,640,16),new Color32(16,16,16));
        for(int at=0;at<256;){int length=Hypercube.TelemetryRuns.Length(packet,at);if(Hypercube.TelemetryRuns.Lit(packet,at))ui.FillRectangle(new RectF(at%64*10,y+at/64*4,length*10,4),new Color32(240,240,240));at+=length;}
    }
}
