#if ANIMALTOWN_TMEM_BENCHMARK
using System;
using System.IO;
using System.Text;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;
using Dolphin.Memory;
using Dolphin.Timing;
using Hypercube.GameCube;

// Explicit marker beside the DOL, never a saved production setting. One cold
// process per mode/budget makes TMEM ownership and comparison reproducible.
internal static class TmemBenchmark
{
    internal const int Seed=7319;
    internal const int FixedClock=(27<<23)|(4<<20)|(7<<16)|(15<<11)|(12<<6);
    internal const int Samples=360,WarmFrames=120;
    private const int Columns=8;
    private const string Marker="tmem-benchmark.cfg";
    internal static bool Active {get;private set;}
    internal static double Seconds {get;private set;}
    internal static void Promote(Texture2D texture)
    {
        if(Active)NativeTmemBenchmark.Promote(texture);
    }

    private static bool Parse(string config,out bool world,out int kib)
    {
        world=false;kib=0;
        if(config=="world 0"||config=="world 128"||config=="world 256"||config=="world 512")world=true;
        else if(config!="texture 0"&&config!="texture 128"&&config!="texture 256"&&config!="texture 512")return false;
        kib=config.EndsWith("128",StringComparison.Ordinal)?128:config.EndsWith("256",StringComparison.Ordinal)?256:config.EndsWith("512",StringComparison.Ordinal)?512:0;
        return true;
    }

    internal static bool TryRun()
    {
        string marker=ContentPaths.Asset(Marker);
#if ANIMALTOWN_TMEM_BENCHMARK
        if(!File.Exists(marker))throw new IOException("Standalone benchmark requires tmem-benchmark.cfg; no town will be opened.");
#else
        if(!File.Exists(marker))return false;
#endif
        string config;
        using(var file=File.OpenRead(marker)){
            if(file.Length<6||file.Length>32)throw new IOException("Invalid TMEM benchmark marker");
            var bytes=new byte[(int)file.Length];int at=0;
            while(at<bytes.Length){int n=file.Read(bytes,at,bytes.Length-at);if(n<=0)throw new IOException("Truncated benchmark marker");at+=n;}
            config=Encoding.UTF8.GetString(bytes).Trim();
        }
        if(!Parse(config,out bool world,out int kib))throw new IOException("Use world or texture followed by 0, 128, 256 or 512");
        // This is before SaveCards.Initialize(), title, online recovery and
        // persisted preferences. No card is probed, mounted or modified.
        SaveCards.WithoutSaving();
        RuntimeOptions.Apply(4);FrameProfile.SetMode(0);
        DebugOverlay.PerformanceVisible=false;DebugOverlay.TextVisible=false;
        if(!VideoOptions.Apply(0,false,true))throw new InvalidOperationException("Benchmark display configuration failed");
        if(NativeTmemBenchmark.Configure(kib)!=1)throw new InvalidOperationException("Benchmark TMEM layout unavailable");
        Active=true;Seconds=0;
        var sample=new int[Samples*Columns];
        var before=new int[10];var after=new int[10];
        var memBefore=new int[NativeMemory.SnapshotLength];var memAfter=new int[NativeMemory.SnapshotLength];
        string mode=world?"world":"texture";
        DebugOverlay.WriteLine("ANIMALTOWN TMEM START "+mode+" "+kib+" "+BuildInfo.Commit);
        try{
            if(!Aram.Initialize(2*1024*1024))throw new InvalidOperationException("Benchmark ARAM initialization failed");
            if(world){
                var configDefaults=new DevConfig(RuntimeOptions.Mode);
                // Fix geometry/detail demands across budgets. The ordinary
                // scene renderer is unchanged; gameplay/jobs/network are not run.
                configDefaults.Values[18]=2; // Summer
                using var game=new TownGame(configDefaults,TownSession.Benchmark());
                WarmWorld(game);
                Counter(4); // Exercise recovery outside the measurement window.
                Snapshot(before,memBefore);Counter(1);
                for(int i=0;i<Samples;i++){
                    Seconds=(i+1)/30.0;
                    long start=Clock.Timestamp;
                    if(!WorldFrame(game))throw new InvalidOperationException("Measured world frame lost scene readiness");
                    Record(sample,i,start);
                }
                Snapshot(after,memAfter);
            }else{
                using var scene=new TextureScene();
                Counter(4);
                for(int i=0;i<WarmFrames;i++)scene.Frame();
                Snapshot(before,memBefore);Counter(1);
                for(int i=0;i<Samples;i++){
                    long start=Clock.Timestamp;scene.Frame();Record(sample,i,start);
                }
                Snapshot(after,memAfter);
            }
            if(kib>0&&(after[4]==0||after[6]==before[6]||after[1]==0))
                throw new InvalidOperationException("No live preloaded texture bindings during measurement");
            if(before[1]!=after[1]||before[2]!=after[2]||before[4]!=after[4]||memBefore[3]!=memAfter[3])
                throw new InvalidOperationException("Texture residency changed or allocation failed during measurement");
            WriteReport(mode,kib,sample,before,after,memBefore,memAfter);
        }finally{
            Counter(3);LoadingScreen.Finish();TextureCache.TrimUnused();Active=false;
            if(NativeTmemBenchmark.Stop()!=1)throw new InvalidOperationException("TMEM benchmark left a live texture owner");
        }
        return true;
    }

    private static bool WorldFrame(TownGame game)
    {
        game.AdvanceLoading();game.AdvanceResidency();game.ReleaseIntro();
        game.Draw();game.AdvanceResidency(afterDraw:true);RuntimeOptions.Wait();
        if(game.BenchmarkFailed)throw new InvalidOperationException("AnimalTown benchmark scene failed to load");
        return game.BenchmarkReady;
    }

    private static void WarmWorld(TownGame game)
    {
        int consecutive=0;long started=Clock.Timestamp;
        while(consecutive<WarmFrames){
            if(Clock.Timestamp-started>180000000)throw new InvalidOperationException("World benchmark warm-up timed out");
            consecutive=WorldFrame(game)?consecutive+1:0;
        }
    }

    private static readonly int[] gp=new int[2];
    private static long stallClocks,stalls,missClocks,misses;
    private static void Counter(int command)
    {
        gp[0]=command;
        if(NativeTmemBenchmark.Stats(gp)!=1)throw new InvalidOperationException("GX counter bridge unavailable");
    }
    private static void Snapshot(int[] stats,int[] memory)
    {
        if(NativeTmemBenchmark.Stats(stats)!=1||NativeMemory.Read(memory)!=1)
            throw new InvalidOperationException("Benchmark counters unavailable");
    }

    private static void Record(int[] sample,int frame,long start)
    {
        int i=frame*Columns;
        long elapsed=Clock.Timestamp-start;var gpu=GpuProfiler.Snapshot();
        if(elapsed<1||elapsed>int.MaxValue||gpu.DrawSubmissions<=0||gpu.Triangles<=0)
            throw new InvalidOperationException("Invalid completed benchmark frame");
        sample[i]=(int)elapsed;sample[i+1]=GpuProfiler.GpuWaitMicroseconds;
        sample[i+2]=GpuProfiler.RetraceWaitMicroseconds;sample[i+3]=gpu.DrawSubmissions;
        sample[i+4]=gpu.Triangles;sample[i+5]=gpu.TextureBindings;
        sample[i+6]=GpuProfiler.MaterialChanges;sample[i+7]=unchecked((int)NativeFrame.Presentations());
        Counter(0);
        if(frame<Samples/2){
            stallClocks+=unchecked((uint)gp[0]);stalls+=unchecked((uint)gp[1]);
            if(frame+1==Samples/2)Counter(2);
        }else{
            missClocks+=unchecked((uint)gp[0]);misses+=unchecked((uint)gp[1]);
        }
        if(frame>0&&unchecked(sample[i+7]-sample[i-1])!=1)throw new InvalidOperationException("Expected exactly one completed presentation per sample");
    }

    private static void WriteReport(string mode,int kib,int[] sample,int[] before,int[] after,int[] memBefore,int[] memAfter)
    {
        long total=0;int maximum=0;
        for(int i=0;i<Samples;i++){int elapsed=sample[i*Columns];total+=elapsed;maximum=Math.Max(maximum,elapsed);}
        var device=GraphicsDevice.Default;
        string metadata="build="+BuildInfo.Version+",commit="+BuildInfo.Commit+",mode="+mode+",budget_kib="+kib+
            ",seed="+Seed+",width="+device.Width+",height="+device.Height+",warm_frames="+WarmFrames+",samples="+Samples+
            ",live_released_bytes="+after[1]+",reserved_bytes="+after[2]+",offered_bytes="+after[3]+
            ",admitted="+after[4]+",live_textures="+after[5]+",preload_binds="+(after[6]-before[6])+
            ",normal_draw_path_binds="+(after[7]-before[7])+",denied="+after[8]+",benchmark_state_bytes="+after[9]+
            ",tx_stall_clocks="+stalls+",tx_window_clocks="+stallClocks+
            ",tc_misses="+misses+",tc_window_clocks="+missClocks+
            ",free_mem1_start="+memBefore[0]+",free_mem1_end="+memAfter[0]+",mean_frame_us="+(total/Samples)+",max_frame_us="+maximum;
        DebugOverlay.WriteLine("ANIMALTOWN TMEM RESULT "+metadata);
        // Persist only after the measured frames. Logs remain usable on a
        // disc-backed, read-only benchmark or where the SD driver refuses writes.
        try{
            string path=ContentPaths.Asset("tmem-benchmark-"+mode+"-"+kib+".csv");
            for(int n=1;Dolphin.IO.File.Exists(path);n++){
                if(n>99)throw new IOException("Too many existing benchmark reports");
                path=ContentPaths.Asset("tmem-benchmark-"+mode+"-"+kib+"-"+n+".csv");
            }
            using var output=Dolphin.IO.File.Create(path);
            Write(output,"# "+metadata+"\nframe,frame_us,gpu_wait_us,retrace_wait_us,draw_submissions,triangles,texture_bindings,material_changes,presentation\n");
            for(int frame=0;frame<Samples;frame++){
                int i=frame*Columns;
                Write(output,frame+","+sample[i]+","+sample[i+1]+","+sample[i+2]+","+sample[i+3]+","+sample[i+4]+","+sample[i+5]+","+sample[i+6]+","+sample[i+7]+"\n");
            }
            DebugOverlay.WriteLine("ANIMALTOWN TMEM REPORT "+path);
        }catch(Exception error){
            DebugOverlay.WriteLine("ANIMALTOWN TMEM REPORT WRITE FAILED "+error.Message);
            for(int frame=0;frame<Samples;frame++){
                int i=frame*Columns;
                DebugOverlay.WriteLine("ANIMALTOWN TMEM FRAME "+frame+","+sample[i]+","+sample[i+1]+","+sample[i+2]+","+sample[i+3]+","+sample[i+4]+","+sample[i+5]+","+sample[i+6]+","+sample[i+7]);
            }
        }
    }
    private static void Write(Dolphin.IO.FileStream stream,string line){var bytes=Encoding.UTF8.GetBytes(line);stream.Write(bytes,0,bytes.Length);}

    // Rendering fixture, not a second game UI. Identical real GX-native icon,
    // water and heading pages are drawn with the ordinary Draw2D backend.
    private sealed class TextureScene : IDisposable,IFrameScene
    {
        private readonly GraphicsDevice device=GraphicsDevice.Default;
        private readonly Draw2D ui;
        private readonly Texture2D?[] icons=new Texture2D?[ItemIconSheet.Count];
        private WaterMaterial? water;
        private CachedTexture? headings;
        private UiFont? font;
        internal TextureScene()
        {
            ui=new Draw2D(device,new Draw2DOptions{Width=640,Height=480,VertexCapacity=1024,SpriteCapacity=UiFont.BatchCapacity});
            try{
                font=UiFont.FromSystem();
                using(var stream=File.OpenRead(ContentPaths.Asset("item-icons.dndtex"))){
                    var sheet=new ItemIconSheet(stream,uint.MaxValue);
                    for(int i=0;i<icons.Length;i++){
                        var pixels=sheet.Next(out int index);
                        if(pixels==null||index!=i)throw new IOException("Incomplete benchmark icon sheet");
                        var texture=TextureCache.UploadPixels(ItemIconSheet.Edge,ItemIconSheet.Edge,ItemIconSheet.Format,pixels);
                        icons[i]=texture;Promote(texture);
                    }
                }
                headings=TextureCache.Load(ContentPaths.Asset("gorditas-bold.dndtex"),atlas:true);
                foreach(var page in headings.Pages)Promote(page);
                // Reuse the game's procedural fallback when optional artwork is absent.
                water=new WaterMaterial();
                AnimalTown.GameCube.NativeTexturePages.Collect();
            }catch{Dispose();throw;}
        }
        internal void Frame(){FrameRenderer.Draw(device,new Color32(38,45,43),this);RuntimeOptions.Wait();}
        public void SubmitFramePart()
        {
            ui.Begin();int tile=0;
            foreach(var icon in icons)DrawTile(icon!,tile++);
            foreach(var page in headings!.Pages)DrawTile(page,tile++);
            for(int i=0;i<7;i++)DrawTile(water!.BenchmarkTexture(i),tile++);
            // Exercise every IPL page, including glyphs the real HUD rarely uses.
            font!.Draw(ui," !\"#$%&'()*+,-./0123456789:;<=>?@",8,410,Color32.White,.64f);
            font.Draw(ui,"ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^`_abcdefghijklmnopqrstuvwxyz{|}~"+UiFont.Currency,8,435,Color32.White,.64f);
            ui.End();
        }
        private void DrawTile(Texture2D t,int index)
        {
            int x=index%8*80,y=index/8*64;
            ui.DrawTexture(t,new RectF(0,0,t.Width,t.Height),new RectF(x,y,80,64),Color32.White);
        }
        public void Dispose()
        {
            foreach(var t in icons)t?.Dispose();water?.Dispose();
            if(headings!=null){TextureCache.Release(headings,true);headings=null;}
            font?.Release(true);font=null;ui.Dispose();TextureCache.TrimUnused();
        }
    }
}

#else
internal static class TmemBenchmark
{
    internal const int Seed=7319,FixedClock=0;
    internal static bool Active=>false;
    internal static double Seconds=>0;
    internal static bool TryRun()=>false;
    internal static void Promote(Dolphin.Graphics.Texture2D texture){}
}
#endif

internal sealed partial class TownGame
{
    #if ANIMALTOWN_TMEM_BENCHMARK
    internal bool BenchmarkFailed=>loadingFailed;
    internal bool BenchmarkReady=>observedCamera&&modelSceneReady&&terrain.Ready&&terrain.MissingVisible==0&&terrain.UrgentStages==0;
#endif
    private double RenderSeconds=>TmemBenchmark.Active?TmemBenchmark.Seconds:(Dolphin.Timing.Clock.Timestamp-sessionStart)/1000000.0;
}
