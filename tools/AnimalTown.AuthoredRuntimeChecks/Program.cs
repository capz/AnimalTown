using AnimalTown;
using Dolphin.Graphics;

internal static class Program
{
    private static int checks;
    private static void Check(bool value,string message)
    {checks++;if(!value)throw new InvalidOperationException(message);}

    private sealed class Loader : IVillagerVisualLoader
    {
        internal sealed record Request(string Name,CancellationToken Token,TaskCompletionSource<Model> Completion);
        internal readonly List<Request> Requests=new();
        internal Request Last=>Requests[^1];
        internal bool CompleteOnCancellation=true;
        public Task<Model> Load(string name,CancellationToken token)
        {
            var completion=new TaskCompletionSource<Model>();
            if(CompleteOnCancellation)token.Register(()=>completion.TrySetCanceled(token));
            Requests.Add(new Request(name,token,completion));return completion.Task;
        }
    }
    private sealed class Fixture : IDisposable
    {
        internal readonly GameState State=new GameState(7319){Species=0};
        internal readonly Model Shared=new();
        internal readonly ModelInstance?[] Actors=new ModelInstance?[BuildingWorld.Actors];
        internal readonly VisualMemoryPressure Memory=new();
        internal readonly ActorFrameVisibility View=new();
        internal readonly Loader Loader=new();
        internal readonly VillagerVisualSwap Swap;
        internal long Now=1;
        internal Fixture()
        {
            for(int actor=0;actor<Actors.Length;actor++)Actors[actor]=Shared.CreateInstance(ModelMemoryPlan.MaximumInstanceBytes);
            var lengths=Enumerable.Repeat(65536,VillagerAppearance.Count).ToArray();
            var peaks=Enumerable.Repeat(512*1024,VillagerAppearance.Count).ToArray();
            var lodLengths=new int[VillagerAppearance.Count*VillagerAuthoredModels.LodCount];
            var lodPeaks=new int[lodLengths.Length];
            foreach(int id in VillagerAuthoredModels.AppearanceIds)for(int lod=0;lod<3;lod++){
                lodLengths[id*3+lod]=lod==2?32768:65536;
                lodPeaks[id*3+lod]=lod==2?256*1024:512*1024;
            }
            Swap=new VillagerVisualSwap(Actors,Memory,lengths,peaks,Loader,lodLengths,lodPeaks);Observe();
        }
        internal void Observe(int free=12*1024*1024)=>Memory.Observe(free,0,0,Now);
        internal Model Finish(int bytes=65536,bool failInstance=false)
        {
            var model=new Model{PackageBytes=bytes,FailInstance=failInstance};Loader.Last.Completion.SetResult(model);return model;
        }
        internal void Apply(int actor,int appearance)
        {
            Observe();Check(Swap.Request(State,actor,appearance,Now++),"Explicit appearance request admitted");
            Finish();Check(Swap.Pump(State,Now++)==actor&&!Swap.LastChangeWasLod,"Explicit appearance published");Observe();
        }
        internal void At(int actor,float distance,bool visible=true)
        {View.Visible[actor]=visible;View.Locations[actor]=new ActorLocation(0,State.X+distance,State.Z,0);}
        internal void Demand(bool full=false,PortalSystem? doors=null)
        {Swap.Require(State,View,full,doors);Swap.Pump(State,Now++);}
        public void Dispose()
        {foreach(var actor in Actors)actor?.Dispose();Swap.Dispose();Shared.Dispose();}
    }
    private static void Main()
    {
        Selection();Routes();Levels();Cancellation();Failures();Pins();StaleOwner();PressureAndTeardown();
        Console.WriteLine($"Authored villager runtime: {checks} checks passed for authored resource routes, ownership, cancellation, admission, retries, pins and unchanged saves.");
    }
    private static void Selection()
    {
        float band=VillagerLod.TextureBand,guard=VillagerLod.AuthoredReturnGuard;
        Check(VillagerLod.SelectAuthored(0,0,0)==0&&VillagerLod.SelectAuthored(band,0,0)==1,"Near authored boundary");
        Check(VillagerLod.SelectAuthored(0,-2*band,0)==2,"Distant actor may request LOD2 directly");
        Check(VillagerLod.SelectAuthored(band-.1f,0,1)==1&&VillagerLod.SelectAuthored(band-guard-.01f,0,1)==0,"LOD1 return hysteresis");
        Check(VillagerLod.SelectAuthored(2*band-.1f,0,2)==2&&VillagerLod.SelectAuthored(2*band-guard-.01f,0,2)==1,"LOD2 return hysteresis");
        Check(VillagerLod.SelectAuthored(0,0,2)==0,"Fast return may request LOD0 directly");
        Check(VillagerLod.Select(24,0)==1&&VillagerLod.Select(30,1)==0&&!VillagerLod.CoarseAvailable(10),"Existing shared species selector unchanged");
    }
    private static void Routes()
    {
        foreach(string name in VillagerAuthoredModels.Names)for(int lod=0;lod<VillagerAuthoredModels.Levels(name);lod++){
            using var model=ModelResources.LoadLodAsync(name,lod).GetAwaiter().GetResult();
            Check(Model.LastPath==ContentPaths.Root+VillagerAuthoredModels.ModelFile(name,lod),"Authored resource route "+name+"/"+lod);
        }
        using var legacy=ModelResources.LoadLodAsync("bunny",1).GetAwaiter().GetResult();
        Check(Model.LastPath==ContentPaths.Root+"bunny-lod1-tex128.dndmodel","Legacy LOD1 route retained");
        bool rejected=false;try{ModelResources.LoadLodAsync("bunny",2);}catch(ArgumentOutOfRangeException){rejected=true;}
        Check(rejected,"Legacy species cannot request unsupported LOD2");
    }
    private static void Levels()
    {
        using var f=new Fixture();byte[] before=SaveCodec.Encode(f.State);
        f.Apply(1,10);var full=f.Actors[1]!.Model;var originalOther=f.Actors[2];
        f.At(1,7);f.Demand();
        Check(f.Loader.Last.Name=="raccoon-lod1"&&f.Swap.Loading&&!f.Swap.Busy,"Automatic LOD1 leaves appearance controls available");
        Check(f.Actors[1]!.Model==full&&!full.Disposed,"LOD load retains existing drawable model");
        var mid=f.Finish();Check(f.Swap.Pump(f.State,f.Now++)==1&&f.Swap.LastChangeWasLod&&f.Swap.Level(1)==1,"Same-sized authored LOD1 is accepted");
        Check(full.Disposed&&f.State.ActorAppearance(1)==10&&f.Actors[2]==originalOther&&!f.Shared.Disposed,"Only detached package retires; identity and other actors unchanged");
        f.Observe();f.At(1,13);f.Demand();Check(f.Loader.Last.Name=="raccoon-lod2","LOD2 is loadable");
        var far=f.Finish(32768);Check(f.Swap.Pump(f.State,f.Now++)==1&&f.Swap.Level(1)==2&&mid.Disposed,"LOD2 publishes and retires LOD1");
        f.Observe();f.At(1,5.5f);f.Demand();Check(f.Loader.Last.Name=="raccoon-lod1","Return to middle band restores matching UV package");
        f.Finish();Check(f.Swap.Pump(f.State,f.Now++)==1&&far.Disposed,"Returning detail retires coarse texture ownership");
        f.Observe();f.At(1,5.2f);f.Demand();Check(f.Loader.Last.Name=="raccoon","Near return restores canonical LOD0 alias");
        f.Finish();Check(f.Swap.Pump(f.State,f.Now++)==1&&f.Swap.Level(1)==0,"LOD0 restored");
        Check(SaveCodec.Encode(f.State).SequenceEqual(before),"Authored level changes preserve complete saved state");
        f.Observe();f.Apply(2,16);f.At(1,0);f.At(2,13);f.Demand();
        Check(f.Loader.Last.Name=="axolotl-lod2","Second authored appearance uses its own LOD2 package");
        f.Finish(32768);Check(f.Swap.Pump(f.State,f.Now++)==2,"Axolotl publication reports its actor for clip, eyes and attention rebind");
    }
    private static void Cancellation()
    {
        using var f=new Fixture();f.Apply(1,10);var original=f.Actors[1];
        f.Loader.CompleteOnCancellation=false;f.At(1,7);f.Demand();var stale=f.Loader.Last;
        f.At(1,0);f.Swap.Require(f.State,f.View);
        Check(stale.Token.IsCancellationRequested,"Near return cancels obsolete middle-band request");
        var late=new Model();stale.Completion.SetResult(late);
        Check(f.Swap.Pump(f.State,f.Now++)==-1&&late.Disposed&&f.Actors[1]==original&&f.Memory.ReservedBytes==0,"Late successful completion cannot publish after cancellation");
        f.Observe();f.At(1,7);f.Demand();var automatic=f.Loader.Last;
        Check(f.Swap.Request(f.State,1,16,f.Now++)&&f.Swap.Busy&&automatic.Token.IsCancellationRequested,"Explicit appearance preempts automatic LOD");
        int requests=f.Loader.Requests.Count;
        Check(f.Swap.Pump(f.State,f.Now++)==-1&&f.Loader.Requests.Count==requests,"Preemption waits for old loader ownership to drain");
        var obsolete=new Model();automatic.Completion.SetResult(obsolete);f.Swap.Pump(f.State,f.Now++);
        Check(obsolete.Disposed&&f.Memory.ReservedBytes==0&&f.Swap.Busy,"Cancelled candidate is disposed before queued appearance admission");
        f.Swap.Pump(f.State,f.Now++);Check(f.Loader.Last.Name=="axolotl"&&f.Memory.ReservedBytes==512*1024,"Queued appearance starts after cancellation drain");
        f.Finish();Check(f.Swap.Pump(f.State,f.Now++)==1&&!f.Swap.LastChangeWasLod&&f.State.ActorAppearance(1)==16,"Queued explicit appearance publishes normally");
    }
    private static void Failures()
    {
        using var f=new Fixture();f.Apply(1,10);var original=f.Actors[1];f.At(1,7);f.Demand();
        var wrong=f.Finish(65568);Check(f.Swap.Pump(f.State,f.Now++)==-1&&wrong.Disposed&&f.Actors[1]==original,"Mismatched LOD length preserves old actor");
        int requests=f.Loader.Requests.Count;f.Demand();Check(f.Loader.Requests.Count==requests,"Failed package uses retry delay");
        f.Now+=VisualMemoryPressure.FailureBackoffUs;f.Observe();f.Demand();
        var broken=f.Finish(failInstance:true);Check(f.Swap.Pump(f.State,f.Now++)==-1&&broken.Disposed&&f.Actors[1]==original,"Instance failure keeps old package and selection");
        Check(f.Memory.ReservedBytes==0&&f.Memory.UnderPressure,"Failed candidate releases reservation and reports allocation pressure");
        f.Now+=VisualMemoryPressure.FailureBackoffUs;f.Observe();f.Demand();
        f.Finish();Check(f.Swap.Pump(f.State,f.Now++)==1&&f.Swap.Level(1)==1,"Recovered physical headroom admits retry even during low-watermark recovery");
    }
    private static void Pins()
    {
        using var f=new Fixture();f.Apply(0,10);f.At(0,30);f.Demand();
        Check(!f.Swap.Loading&&f.Swap.Level(0)==0,"Player stays full detail");
        f.Apply(1,16);f.At(1,13);f.Demand();f.Finish(32768);f.Swap.Pump(f.State,f.Now++);f.Observe();
        var doors=new PortalSystem();doors.Actors[0].Phase=DoorPhase.Waiting;
        doors.Actors[0].Source=new ActorLocation(0,10,10,0);doors.Actors[0].Destination=new ActorLocation(16,2,2,0);
        f.State.Town.Residents[0].Space=16;f.At(1,13,false);f.Demand(doors:doors);
        Check(!f.Swap.FullForSpace(f.State,doors,16)&&f.Loader.Last.Name=="axolotl","Hidden doorway destination preloads LOD0");
        f.Finish();Check(f.Swap.Pump(f.State,f.Now++)==1&&f.Swap.FullForSpace(f.State,doors,16),"Portal full-detail readiness follows completed publication");
        f.Observe();doors.Actors[0].Phase=DoorPhase.Idle;f.State.Town.Residents[0].Space=0;f.At(1,13);f.Demand();
        f.Swap.Require(f.State,f.View,true,doors);Check(f.Loader.Last.Token.IsCancellationRequested,"Inspector cancels pending coarse change");
        f.Swap.Pump(f.State,f.Now++);Check(f.Swap.FullReady,"Inspector retains existing full model after cancellation drain");
        f.Swap.Paused=true;f.Demand();Check(!f.Swap.Loading,"Foreground loading pauses optional work");
        f.Swap.Paused=false;f.Demand();f.Finish(32768);f.Swap.Pump(f.State,f.Now++);f.Observe();
        f.State.SetHostedNpcVisitors(Array.Empty<SavedVisitor>(),default,0,overnightResidents:1);
        f.Demand(full:true);Check(f.Swap.FullReady&&!f.Swap.Loading,"Departed actor cannot block full-detail inspection");
        f.State.SetHostedNpcVisitors(Array.Empty<SavedVisitor>(),default,0);
        f.Demand(full:true);Check(f.Loader.Last.Name=="axolotl"&&!f.Swap.FullReady,"Full-detail inspection restores authored level0");
        f.Finish();f.Swap.Pump(f.State,f.Now++);Check(f.Swap.FullReady,"Inspection readiness completes after restore");
    }
    private static void PressureAndTeardown()
    {
        using var f=new Fixture();f.Apply(1,10);f.At(1,13);int requests=f.Loader.Requests.Count;
        f.Observe(VisualMemoryPressure.SafetyBytes+1000);f.Demand();
        Check(f.Loader.Requests.Count==requests&&!f.Swap.Loading&&f.Memory.WaitingPeakBytes==0,"Optional LOD cannot create essential wait or exceed actual headroom");
        f.Now+=VisualMemoryPressure.FailureBackoffUs;f.Observe();f.Swap.Require(f.State,f.View);
        f.Swap.Pump(f.State,f.Now,f.Now);Check(f.Loader.Requests.Count==requests,"Expired frame grant does not start loading");
        f.Swap.Pump(f.State,f.Now++);Check(f.Swap.Loading,"Available grant starts deferred variant");
        var kept=f.Actors[1]!.Model;
        foreach(var actor in f.Actors)actor?.Dispose();f.Swap.Dispose();
        Check(f.Loader.Last.Token.IsCancellationRequested&&f.Memory.ReservedBytes==0&&kept.Disposed&&!f.Shared.Disposed,"Teardown cancels work, releases tickets and retires detached ownership only");
    }
    private static void StaleOwner()
    {
        using var f=new Fixture();f.Apply(1,10);f.At(1,13);f.Demand();f.Finish(32768);f.Swap.Pump(f.State,f.Now++);f.Observe();
        f.Actors[1]!.Dispose();f.Actors[1]=f.Shared.CreateInstance(ModelMemoryPlan.MaximumInstanceBytes);
        f.State.Town.Residents[0].Space=16;f.Swap.Require(f.State,f.View,true);
        Check(f.Swap.FullReady&&f.Swap.FullForSpace(f.State,new PortalSystem(),16),"Detached owner that lost its actor cannot block indoor or inspector readiness");
        int requests=f.Loader.Requests.Count;f.Swap.Pump(f.State,f.Now++);
        Check(f.Loader.Requests.Count==requests&&f.Actors[1]!.Model==f.Shared,"Stale detail owner never replaces another subsystem's actor");
    }
}
