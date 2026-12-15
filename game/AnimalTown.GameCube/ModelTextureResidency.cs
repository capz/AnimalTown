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
    private const int Capacity=VillagerSpecies.Count+BuildingWorld.Actors;
    // The global low watermark can stay asserted throughout a town session.
    // Only spend observed spare bytes after protecting the next scenery grant.
    private const int SceneGuard=64*1024;
    private bool reclaim,discardWarm;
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
    private int State(int slot)
    {
        // 32 selects the base and frees only the high chain. Zero also
        // retires the warm middle chain for hidden actors or a hard limit.
        float target=edges[slot];
        if(reclaim&&target>0)target=discardWarm?0:32;
        int next=NativeModelTextures.State(models[slot]!,target,info);
        Detail(slot,info[1]);return next;
    }
    internal void Pump(long now,long deadline,bool allowRead)
    {
        if(stopped)return;
        var memory=Memory;
        bool needed=memory!=null&&(memory.WaitingPeakBytes>0||now<memory.RetryAt||
            memory.Available&&memory.SpendableBytes<SceneGuard);
        if(needed&&!reclaim){
            // Measure actual savings from shared GX leases before evicting
            // the 64px cache. A second pump can run in the same frame.
            memory!.RequestObservation();
        }else if(needed&&!memory!.RequiresObservation){
            discardWarm=memory.WaitingPeakBytes>memory.SpendableBytes||
                memory.FreeBytes-memory.ReservedBytes<VisualMemoryPressure.SafetyBytes;
        }else if(!needed)discardWarm=false;
        reclaim=needed;
        if(pending!=null){
            bool wanted=allowRead&&models[active]==readingModel&&generation[active]==readingGeneration&&edges[active]>0&&!reclaim;
            // Retire stale levels promptly even while another read is draining.
            for(int i=0;i<models.Length;i++)if(i!=active&&models[i]!=null&&detailBytes[i]>0)State(i);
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
            if(Memory!=null&&(!Memory.CanAdmit(info[0]+SceneGuard,now,true)||!Memory.TryReserve(info[0],now,true,out ticket)))continue;
            reservedPeak=info[0];
            active=slot;readingGeneration=generation[slot];readingTexture=texture;readingModel=models[slot];cancellation=new CancellationTokenSource();
            try{
                string path=ContentPaths.Root+names[slot]+"-tex"+texture+"-mip0.bin";
                pending=ModelMipRead.ReadAsync(path,info[3],cancellation.Token);Reads++;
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
        stopped=true;if(pending==null)return;
        cancellation!.Cancel();try{pending.GetAwaiter().GetResult();}catch(Exception){}
        finally{Memory?.Cancel(ticket);ticket=0;pending=null;cancellation.Dispose();cancellation=null;readingModel=null;active=-1;}
    }
}
