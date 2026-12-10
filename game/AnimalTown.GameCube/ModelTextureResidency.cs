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

// Reuses the existing actor/building visibility decisions. One optional read
// and one <=128px texture publication can be in flight; coarse art never waits.
internal sealed class ModelTextureResidency : IDisposable
{
    internal static readonly int BuildingStart=VillagerSpecies.Count+BuildingWorld.Actors;
    private static readonly int Capacity=BuildingStart+BuildingCatalog.MaximumDefinitions*7;
    private readonly Model?[] models=new Model?[Capacity];
    private readonly string?[] names=new string?[Capacity];
    private readonly float[] pixels=new float[Capacity];
    private readonly int[] generation=new int[Capacity],detailBytes=new int[Capacity],info=new int[4];
    private readonly long[] retryAt=new long[Capacity];
    private Task<byte[]>? pending;
    private CancellationTokenSource? cancellation;
    private Model? readingModel;
    private int active=-1,readingGeneration,readingTexture,ticket,cursor,reservedPeak;
    private bool stopped;
    internal VisualMemoryPressure? Memory;
    internal IModelTextureBudget? ComponentBudget;
    internal int Reads,Upgrades,Cancellations,Failures;
    internal int PendingSlot=>active;
    private void Detail(int slot,int bytes)
    {
        int delta=bytes-detailBytes[slot];detailBytes[slot]=bytes;if(delta!=0)ComponentBudget?.DetailChanged(slot,delta);
        if(delta<0)DebugOverlay.WriteLine("ANIMALTOWN MODEL MIP RETIRE slot "+slot+" bytes "+(-delta));
    }
    internal void Demand(int slot,Model? model,string? name,float projectedPixels)
    {
        if(models[slot]!=model){generation[slot]++;models[slot]=model;names[slot]=name;retryAt[slot]=0;Detail(slot,0);}
        pixels[slot]=projectedPixels;
    }
    internal void Forget(int slot)=>Demand(slot,null,null,0);
    private int State(int slot)
    {
        int next=NativeModelTextures.State(models[slot]!,Memory?.UnderPressure==true?0:pixels[slot],info);
        Detail(slot,info[1]);return next;
    }
    internal void Pump(long now,long deadline,bool allowRead)
    {
        if(stopped)return;
        if(pending!=null){
            bool wanted=allowRead&&models[active]==readingModel&&generation[active]==readingGeneration&&pixels[active]>0&&Memory?.UnderPressure!=true;
            if(wanted)wanted=State(active)==readingTexture;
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
            if(texture<0||!allowRead||Clock.Timestamp>=deadline||now<retryAt[slot]||Memory?.UnderPressure==true)continue;
            if(!(ComponentBudget?.CanAddDetail(slot,info[2])??true))continue;
            if(Memory!=null&&!Memory.TryReserve(info[0],now,false,out ticket))continue;
            reservedPeak=info[0];
            active=slot;readingGeneration=generation[slot];readingTexture=texture;readingModel=models[slot];cancellation=new CancellationTokenSource();
            try{
                string path=ContentPaths.Root+names[slot]+"-tex128-mip"+texture+".bin";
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
