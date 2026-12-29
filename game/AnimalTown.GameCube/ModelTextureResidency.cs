using System;
using System.Threading;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;
using Dolphin.Timing;

internal interface IModelTextureBudget
{
    void DetailChanged(int slot,int delta);
    bool CanAddDetail(int slot,int bytes);
}

// Shared species and debug overrides use the same single background reader.
// Only drawn materials may request a finer level.
internal sealed class ModelTextureResidency : IDisposable
{
    internal const int KobanSlot=VillagerSpecies.Count+BuildingWorld.Actors;
    private const int Capacity=KobanSlot+1;
    // The global low watermark can stay asserted throughout a town session.
    // Only spend observed spare bytes after protecting the next scenery grant.
    private const int SceneGuard=64*1024;
#if ANIMALTOWN_MANAGED_MIP_ADMISSION
    private long nextHeapCheck;
#endif
    private bool reclaim;
    private readonly ModelMipCache cache=new ModelMipCache();
    private readonly Model?[] models=new Model?[Capacity];
    private readonly string?[] names=new string?[Capacity];
    private readonly float[] edges=new float[Capacity];
    private readonly int[] generation=new int[Capacity],detailBytes=new int[Capacity],info=new int[4];
    private readonly long[] retryAt=new long[Capacity];
    private Task<byte[]>? pending;
    private CancellationTokenSource? cancellation;
    private Model? readingModel;
    private int active=-1,readingGeneration,readingTexture,ticket,cursor,reservedPeak;
    private bool stopped;
    internal VisualMemoryPressure? Memory;
    internal IModelTextureBudget? ComponentBudget {get;set;}
    internal int Reads,Upgrades,Cancellations,Failures;
    internal int PendingSlot=>active;
    private void Detail(int slot,int bytes)
    {
        int delta=bytes-detailBytes[slot];detailBytes[slot]=bytes;if(delta!=0)ComponentBudget?.DetailChanged(slot,delta);
        if(delta<0)Memory?.RequestObservation();
        if(delta<0)DebugOverlay.WriteLine("ANIMALTOWN MODEL MIP RETIRE slot "+slot+" bytes "+(-delta));
    }
    internal void Demand(int slot,Model? model,string? name,float targetEdge)
    {
        if(models[slot]!=model){generation[slot]++;models[slot]=model;retryAt[slot]=0;Detail(slot,0);}
        names[slot]=name;
        edges[slot]=targetEdge;
    }
    internal void Forget(int slot)=>Demand(slot,null,null,0);
    // The backpack restores its atlas synchronously between frames. Give
    // its pages priority over warm model detail even when a short-lived
    // menu opens before the next residency grant. Keep every base texture.
    internal void MakeRoomForAtlas(int bytes,long now)
    {
        if(stopped||Memory==null||Memory.CanAdmit(bytes,now,true))return;
        for(int i=0;i<models.Length;i++)if(models[i]!=null&&detailBytes[i]>0){
            NativeModelTextures.State(models[i]!,0,info);
            Detail(i,info[1]);
        }
        Memory.RequestObservation();
    }
    internal void ResetForExit(long now)
    {
        // Include hidden species, appearance overrides and the officer. Zero
        // drops both extra chains and requires a fresh base draw on return.
        Array.Clear(edges,0,edges.Length);
        Pump(now,now,false);
    }
    private int State(int slot)
    {
        float target=reclaim&&edges[slot]>0?32:edges[slot];
        int next=NativeModelTextures.State(models[slot]!,target,info);
        Detail(slot,info[1]);return next;
    }
    internal void Pump(long now,long deadline,bool allowRead)
    {
        if(stopped)return;
        var memory=Memory;
        reclaim=memory!=null&&(memory.WaitingPeakBytes>0||now<memory.RetryAt||
            memory.Available&&memory.SpendableBytes<SceneGuard);
        // Reclaim every stale lease before spending the frame's single read.
        for(int i=0;i<models.Length;i++)if(models[i]!=null&&detailBytes[i]>0)State(i);
        if(pending!=null){
            bool wanted=allowRead&&models[active]==readingModel&&generation[active]==readingGeneration&&edges[active]>0&&!reclaim;
            if(models[active]!=null)wanted=State(active)==readingTexture&&wanted;
            if(!wanted&&!cancellation!.IsCancellationRequested){cancellation.Cancel();Cancellations++;}
            if(!pending.IsCompleted||wanted&&Clock.Timestamp>=deadline)return;
            try{
                byte[] source=pending.GetAwaiter().GetResult();
                if(wanted&&!cancellation!.IsCancellationRequested&&(ComponentBudget?.CanAddDetail(active,info[2])??true)){
                    int result=NativeModelTextures.Apply(readingModel!,readingTexture,source);
                    if(result==-2)throw new OutOfMemoryException("Fine texture allocation deferred");
                    if(result<0)throw new InvalidOperationException("Fine texture publication failed: "+result);
                    if(result>0){Upgrades++;State(active);Memory?.Complete(ticket);ticket=0;
                        DebugOverlay.WriteLine("ANIMALTOWN MODEL MIP READY slot "+active+" texture "+readingTexture+" bytes "+source.Length);}
                }
            }catch(OperationCanceledException){}
            catch(Exception error){
                Failures++;retryAt[active]=error is OutOfMemoryException?now+1000000:long.MaxValue;
                if(error is OutOfMemoryException)Memory?.AllocationFailed(reservedPeak,now);
                DebugOverlay.WriteLine("ANIMALTOWN MODEL MIP FALLBACK slot "+active+": "+error.Message);
            }
            finally{Memory?.Cancel(ticket);ticket=0;pending=null;cancellation!.Dispose();cancellation=null;readingModel=null;active=-1;}
            return;
        }
        // State also retires obsolete detail. Null slots cost only one check;
        // the cursor avoids starving a later model with many used materials.
        for(int visited=0;visited<models.Length;visited++){
            int slot=cursor++;if(cursor==models.Length)cursor=0;
            if(models[slot]==null)continue;
            int texture=State(slot);
            if(texture<0||!allowRead||Clock.Timestamp>=deadline||now<retryAt[slot]||reclaim)continue;
            if(!(ComponentBudget?.CanAddDetail(slot,info[2])??true))continue;
            if(memory!=null){
                if(info[0]<=0||info[0]>int.MaxValue-SceneGuard||!memory.CanAdmit(info[0]+SceneGuard,now,true))continue;
#if ANIMALTOWN_MANAGED_MIP_ADMISSION
                // Check the one asynchronous array only after native headroom
                // and visibility qualify it. Bound repeated scans across slots.
                if(NativeMemory.Mem1Enabled){
                    if(now<nextHeapCheck)continue;
                    if(!memory.CanStageManagedArray(info[3],NativeFrame.LargestOrdinary())){
                        nextHeapCheck=now+100000;retryAt[slot]=now+250000;continue;
                    }
                    if(Clock.Timestamp>=deadline)return;
                }
#endif
                if(!memory.TryReserve(info[0],now,true,out ticket))continue;
            }
            reservedPeak=info[0];
            active=slot;readingGeneration=generation[slot];readingTexture=texture;readingModel=models[slot];cancellation=new CancellationTokenSource();
            try{
                string path=ContentPaths.Root+names[slot]+"-tex"+texture+"-mip0.bin";
                pending=cache.Read(path,info[3],cancellation.Token);Reads++;
                DebugOverlay.WriteLine("ANIMALTOWN MODEL MIP BEGIN slot "+slot+" texture "+texture+" source "+path);
            }catch(Exception error){
                Failures++;retryAt[slot]=now+1000000;Memory?.Cancel(ticket);ticket=0;cancellation.Dispose();cancellation=null;readingModel=null;active=-1;
                DebugOverlay.WriteLine("ANIMALTOWN MODEL MIP ADMISSION: "+error.Message);
            }
            return;
        }
    }
    public void Dispose()
    {
        stopped=true;if(pending==null){cache.Dispose();return;}
        cancellation!.Cancel();try{pending.GetAwaiter().GetResult();}catch(Exception){}
        finally{Memory?.Cancel(ticket);ticket=0;pending=null;cancellation.Dispose();cancellation=null;readingModel=null;active=-1;cache.Dispose();}
    }
}
