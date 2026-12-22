using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Graphics;

// Own only detached visual packages. Existing shared species residency/LOD and
// all saved NPC identities remain untouched. Authored variants replace their
// complete UV/texture package and instance together, outside drawing.
internal interface IVillagerVisualLoader
{
    Task<Model> Load(string name,CancellationToken token);
}

internal sealed class VillagerVisualSwap : IDisposable
{
    private sealed class ResourceLoader : IVillagerVisualLoader
    {public Task<Model> Load(string name,CancellationToken token)=>ModelResources.LoadLodAsync(name,0,token);}
    internal readonly VillagerAppearanceSelection Selection=new VillagerAppearanceSelection();
    private readonly ModelInstance?[] actors;
    private readonly Model?[] owned=new Model?[BuildingWorld.Actors];
    private readonly VisualMemoryPressure memory;
    private readonly IVillagerVisualLoader loader;
    private readonly int[] lengths,peaks;
    private readonly int[]? lodLengths,lodPeaks;
    private readonly int[] current=new int[BuildingWorld.Actors],wanted=new int[BuildingWorld.Actors];
    private readonly bool[] essential=new bool[BuildingWorld.Actors],live=new bool[BuildingWorld.Actors];
    private readonly long[] retryAt=new long[BuildingWorld.Actors];
    private Task<Model>? pending;
    private CancellationTokenSource? cancellation;
    private Model? loadingSource;
    private int target=-1,appearance=-1,loadingLod,ticket;
    private int queuedTarget=-1,queuedAppearance=-1;
    private bool stopped,automatic;
    internal bool Paused;
    // An automatic detail change must not disable explicit appearance input.
    internal bool Busy=>queuedTarget>=0||pending!=null&&!automatic;
    internal bool Loading=>pending!=null||queuedTarget>=0;
    internal bool LastChangeWasLod {get;private set;}
    internal int Level(int actor)=>current[actor];
    internal bool FullReady {
        get{if(Loading)return false;for(int actor=0;actor<owned.Length;actor++)if(live[actor]&&current[actor]!=0)return false;return true;}
    }
    internal string Status {get;private set;}="Unused appearances only. Session only.";
    internal VillagerVisualSwap(ModelInstance?[] actors,VisualMemoryPressure memory,int[] lengths,int[] peaks,
        IVillagerVisualLoader? loader=null,int[]? lodLengths=null,int[]? lodPeaks=null)
    {
        if(lengths.Length!=VillagerAppearance.Count||peaks.Length!=lengths.Length)throw new ArgumentException("Appearance memory catalog size");
        int entries=VillagerAppearance.Count*VillagerAuthoredModels.LodCount;
        if((lodLengths==null)!=(lodPeaks==null)||lodLengths!=null&&(lodLengths.Length!=entries||lodPeaks!.Length!=entries))
            throw new ArgumentException("Authored appearance memory catalog size");
        this.actors=actors;this.memory=memory;this.lengths=lengths;this.peaks=peaks;
        this.lodLengths=lodLengths;this.lodPeaks=lodPeaks;
        this.loader=loader??new ResourceLoader();
    }
    internal static VillagerVisualSwap Open(ModelInstance?[] actors,VisualMemoryPressure memory)
    {
        ReadCatalog(out var lengths,out var peaks);
        ReadAuthoredCatalog(out var lodLengths,out var lodPeaks);
        foreach(int id in VillagerAuthoredModels.AppearanceIds){
            int entry=id*VillagerAuthoredModels.LodCount;
            if(lodLengths[entry]!=lengths[id]||lodPeaks[entry]!=peaks[id])
                throw new InvalidDataException("Authored base model differs from appearance memory catalog");
        }
        return new VillagerVisualSwap(actors,memory,lengths,peaks,null,lodLengths,lodPeaks);
    }
    internal static void ReadCatalog(out int[] lengths,out int[] peaks)
    {
        byte[] bytes=File.ReadAllBytes(ContentPaths.Asset("villager-appearance-memory.bin"));
        if(bytes.Length!=8+VillagerAppearance.Count*8||Read(bytes,0)!=0x41564d31||Read(bytes,4)!=VillagerAppearance.Count)
            throw new InvalidDataException("Invalid appearance memory catalog");
        lengths=new int[VillagerAppearance.Count];peaks=new int[lengths.Length];
        for(int i=0;i<lengths.Length;i++){
            lengths[i]=Read(bytes,8+i*8);peaks[i]=Read(bytes,12+i*8);
            ValidateBound(lengths[i],peaks[i]);
        }
    }
    private static byte[] AuthoredCatalog()
    {
        byte[] bytes=File.ReadAllBytes(ContentPaths.Asset("villager-authored-memory.bin"));
        int count=VillagerAuthoredModels.TotalLevels;
        if(bytes.Length!=8+count*8||Read(bytes,0)!=0x41414d31||Read(bytes,4)!=count)
            throw new InvalidDataException("Invalid authored appearance memory catalog");
        return bytes;
    }
    internal static int[] ShopkeeperCatalog()
    {
        var bytes=AuthoredCatalog();
        var plans=new int[VillagerAuthoredModels.ShopkeeperLevels*2];
        int start=bytes.Length-plans.Length*4;
        for(int i=0;i<plans.Length;i+=2){
            plans[i]=Read(bytes,start+i*4);plans[i+1]=Read(bytes,start+i*4+4);
            ValidateBound(plans[i],plans[i+1]);
        }
        return plans;
    }
    internal static void ReadAuthoredCatalog(out int[] lengths,out int[] peaks)
    {
        var bytes=AuthoredCatalog();
        lengths=new int[VillagerAppearance.Count*VillagerAuthoredModels.LodCount];peaks=new int[lengths.Length];
        int record=0;
        foreach(int id in VillagerAuthoredModels.AppearanceIds)for(int lod=0;lod<VillagerAuthoredModels.LodCount;lod++){
            int entry=id*VillagerAuthoredModels.LodCount+lod;
            lengths[entry]=Read(bytes,8+record*8);peaks[entry]=Read(bytes,12+record*8);record++;
            ValidateBound(lengths[entry],peaks[entry]);
        }
    }
    private static void ValidateBound(int length,int peak)
    {if(length<160||length>ModelMemoryPlan.MaximumSharedBytes||peak<length||peak>8*1024*1024)throw new InvalidDataException("Invalid appearance memory bound");}
    private static int Read(byte[] bytes,int at)=>bytes[at]|bytes[at+1]<<8|bytes[at+2]<<16|bytes[at+3]<<24;
    private int Length(int id,int lod)=>lod==0?lengths[id]:lodLengths?[id*VillagerAuthoredModels.LodCount+lod]??0;
    private int Peak(int id,int lod)=>lod==0?peaks[id]:lodPeaks?[id*VillagerAuthoredModels.LodCount+lod]??0;

    internal void Require(GameState state,ActorFrameVisibility visibility,bool pinFull=false,PortalSystem? doors=null)
    {
        bool exiting=doors?.PlayerExiting==true;
        for(int actor=0;actor<owned.Length;actor++){
            live[actor]=owned[actor]!=null&&VillagerAppearanceSelection.Present(state,actor)&&actors[actor]?.Model==owned[actor];
            if(!live[actor])continue;
            int id=state.ActorAppearance(actor);
            if(!VillagerAuthoredModels.Contains(id)||lodLengths==null)continue;
            essential[actor]=actor==0||pinFull||(!exiting&&NeedsFullIndoor(state,doors,actor));
            // A hidden resident may still be waiting for its turn on the
            // single reader after the player has finished the crossing.
            const int lowest=VillagerAuthoredModels.LodCount-1;
            int next=current[actor];
            if(essential[actor])next=0;
            else if(exiting||wanted[actor]==lowest)next=lowest;
            if(!essential[actor]&&!exiting&&visibility.Visible[actor]){
                var location=visibility.Locations[actor];
                next=VillagerLod.SelectAuthored(location.X-state.X,location.Z-state.Z,wanted[actor]);
            }
            if(essential[actor]&&wanted[actor]!=next)retryAt[actor]=0;
            wanted[actor]=next;
        }
        if(pending!=null&&automatic&&(Paused||queuedTarget>=0||!VillagerAppearanceSelection.Present(state,target)||
            actors[target]?.Model!=loadingSource||state.ActorAppearance(target)!=appearance||wanted[target]!=loadingLod))
            cancellation!.Cancel();
    }
    private static bool UsesSpace(GameState state,PortalSystem? doors,int actor,int space)
    {
        if(BuildingWorld.Location(state,actor).Space.Value==space)return true;
        if(doors==null||!doors.Busy(actor))return false;
        var crossing=doors.Actors[actor];
        return crossing.Source.Space.Value==space||crossing.Destination.Space.Value==space;
    }
    private static bool NeedsFullIndoor(GameState state,PortalSystem? doors,int actor)
    {
        if(state.Space!=0&&UsesSpace(state,doors,actor,state.Space))return true;
        if(doors==null||!doors.Busy(0))return false;
        var crossing=doors.Actors[0];
        return crossing.Source.Space.Value!=0&&UsesSpace(state,doors,actor,crossing.Source.Space.Value)||
            crossing.Destination.Space.Value!=0&&UsesSpace(state,doors,actor,crossing.Destination.Space.Value);
    }
    internal bool FullForSpace(GameState state,PortalSystem doors,int space)
    {
        if(space==0||doors.PlayerExiting)return true;
        for(int actor=0;actor<owned.Length;actor++)if(owned[actor]!=null&&current[actor]!=0&&
            actors[actor]?.Model==owned[actor]&&VillagerAppearanceSelection.Present(state,actor)&&UsesSpace(state,doors,actor,space))return false;
        return true;
    }
    internal bool Request(GameState state,int actor,int next,long now)
    {
        if(stopped||Busy)return false;
        if(!VillagerAppearanceSelection.Present(state,actor)||Selection.Used(state,next)){Status="Choose an unused appearance.";return false;}
        if(pending!=null){
            // Drain the cancelled package and its reservation before allowing
            // an explicit appearance request to use the single load owner.
            queuedTarget=actor;queuedAppearance=next;cancellation!.Cancel();
            Status="Loading "+VillagerAppearance.Names[next]+"...";return true;
        }
        return Begin(actor,next,0,now,false);
    }
    private bool Begin(int actor,int next,int lod,long now,bool detail)
    {
        int peak=Peak(next,lod);
        if(peak==0||Length(next,lod)==0)return false;
        // Optional changes may use real spare memory even during the global
        // low watermark, but cannot create an essential loading-screen wait.
        if(detail&&!essential[actor]&&!memory.CanAdmit(peak,now,true))return false;
        if(!memory.TryReserve(peak,now,true,out ticket)){
            if(!detail)Status="Not enough memory yet. Try again shortly.";
            return false;
        }
        target=actor;appearance=next;loadingLod=lod;automatic=detail;loadingSource=owned[actor];cancellation=new CancellationTokenSource();
        try{
            string name=VillagerAppearance.Models[next];
            // The loader seam accepts resource stems, retaining compatibility
            // with ordinary appearance loaders and the original LOD0 names.
            if(lod!=0)name+="-lod"+lod;
            pending=loader.Load(name,cancellation.Token);
            if(!detail)Status="Loading "+VillagerAppearance.Names[next]+"...";
            return true;
        }catch(Exception error){
            if(error is OutOfMemoryException)memory.AllocationFailed(peak,now);
            retryAt[actor]=now+VisualMemoryPressure.FailureBackoffUs;
            ReleasePending();if(!detail)Status="Could not load appearance. Existing visual kept.";return false;
        }
    }
    internal int Pump(GameState state,long now,long deadline=long.MaxValue)
    {
        LastChangeWasLod=false;
        if(stopped)return -1;
        if(pending==null){
            if(now>=deadline)return -1;
            if(queuedTarget>=0){
                int actor=queuedTarget,next=queuedAppearance;queuedTarget=queuedAppearance=-1;
                Request(state,actor,next,now);return -1;
            }
            if(Paused)return -1;
            // Complete indoor/inspector restores before optional distance work.
            for(int priority=0;priority<2;priority++)for(int actor=1;actor<owned.Length;actor++){
                if(owned[actor]==null||actors[actor]?.Model!=owned[actor]||!VillagerAppearanceSelection.Present(state,actor)||
                    current[actor]==wanted[actor]||now<retryAt[actor]||essential[actor]!=(priority==0))continue;
                int id=state.ActorAppearance(actor);
                if(!VillagerAuthoredModels.Contains(id))continue;
                if(Begin(actor,id,wanted[actor],now,true))return -1;
            }
            return -1;
        }
        if(!pending.IsCompleted||now>=deadline&&!cancellation!.IsCancellationRequested)return -1;
        Model? model=null;ModelInstance? instance=null;
        try{
            model=pending.GetAwaiter().GetResult();
            if(cancellation!.IsCancellationRequested)return -1;
            if(model.PackageBytes!=Length(appearance,loadingLod))throw new InvalidDataException("Appearance package differs from memory plan");
            if(!VillagerAppearanceSelection.Present(state,target))throw new InvalidOperationException("Appearance selection changed");
            if(automatic){
                if(Paused||owned[target]!=loadingSource||actors[target]?.Model!=loadingSource||
                    state.ActorAppearance(target)!=appearance||wanted[target]!=loadingLod)return -1;
            }else if(Selection.Used(state,appearance))throw new InvalidOperationException("Appearance selection changed");
            instance=model.CreateInstance(ModelMemoryPlan.MaximumInstanceBytes);
            if(!automatic&&!Selection.Apply(state,target,appearance))throw new InvalidOperationException("Appearance is no longer unused");
            int changed=target;var old=actors[target];var oldModel=owned[target];
            actors[target]=instance;owned[target]=model;instance=null;model=null;
            current[target]=wanted[target]=loadingLod;retryAt[target]=0;live[target]=true;LastChangeWasLod=automatic;
            memory.Complete(ticket);ticket=0;
            old?.Dispose();oldModel?.Dispose();
            if(!automatic)Status="Applied "+VillagerAppearance.Names[appearance]+". Resident data preserved.";
            return changed;
        }catch(OperationCanceledException){return -1;
        }catch(Exception error){
            if(error is OutOfMemoryException)memory.AllocationFailed(Peak(appearance,loadingLod),now);
            retryAt[target]=now+VisualMemoryPressure.FailureBackoffUs;
            if(!automatic)Status="Could not load appearance. Existing visual kept.";return -1;
        }finally{instance?.Dispose();model?.Dispose();ReleasePending();}
    }
    private void ReleasePending()
    {memory.Cancel(ticket);ticket=0;pending=null;cancellation?.Dispose();cancellation=null;target=appearance=-1;loadingLod=0;automatic=false;loadingSource=null;}
    // Called after the town has disposed its actor instances.
    public void Dispose()
    {
        if(stopped)return;stopped=true;
        queuedTarget=queuedAppearance=-1;
        if(pending!=null){cancellation!.Cancel();try{pending.GetAwaiter().GetResult().Dispose();}catch(Exception){}finally{ReleasePending();}}
        for(int actor=0;actor<owned.Length;actor++){owned[actor]?.Dispose();owned[actor]=null;}
    }
}
