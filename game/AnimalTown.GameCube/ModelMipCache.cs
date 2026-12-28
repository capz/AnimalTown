using System;
using System.Threading;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Memory;

// One cache per town session. The owning residency pump serializes reads,
// and drains the last transfer before disposal. Disc is always authoritative.
internal sealed class ModelMipCache : IDisposable
{
    internal const int Slots=8,Mid=2048,High=8192,Bytes=Slots*(Mid+High);
    private readonly string?[] paths=new string?[Slots*2];
    private readonly long[] ages=new long[Slots*2];
    private readonly uint[] hashes=new uint[Slots*2];
    private long serial;
    private AramBuffer? bank;
    private bool disabled;
    internal int Hits;
    private static int Offset(int index)=>index<Slots?index*Mid:Slots*Mid+(index-Slots)*High;

    internal Task<byte[]> Read(string path,int length,CancellationToken cancel)
    {
        if(disabled||(length!=Mid&&length!=High))return ModelMipRead.ReadAsync(path,length,cancel);
        if(bank==null){
            try{
                if(!Aram.IsAvailable)return ModelMipRead.ReadAsync(path,length,cancel);
                var stats=Aram.Statistics;
                // Audio takes its bank first. Leave the entire cold geometry
                // allowance and the emergency reserve available even at boot.
                if(stats.FreeBytes<Bytes+ModelResidency.ColdBudget+ModelResidency.AramReserve||
                   stats.LargestFreeBlockBytes<Bytes||stats.AllocationCount>=248||
                   !Aram.TryAllocate(Bytes,out var buffer))return ModelMipRead.ReadAsync(path,length,cancel);
                bank=buffer;
            }catch(Exception){Dispose();return ModelMipRead.ReadAsync(path,length,cancel);}
        }
        int start=length==Mid?0:Slots,index=start;
        for(int i=start;i<start+Slots;i++){
            if(paths[i]==path)return Restore(i,path,length,cancel);
            if(ages[i]<ages[index])index=i;
        }
        return Cache(index,path,length,cancel);
    }

    private async Task<byte[]> Cache(int index,string path,int length,CancellationToken cancel)
    {
        byte[] source=await ModelMipRead.ReadAsync(path,length,cancel);
        cancel.ThrowIfCancellationRequested();
        paths[index]=null;
        try{
            await bank!.WriteAsync(source,0,Offset(index),length);
            hashes[index]=TexturePixels.Hash(source);
            ages[index]=++serial;
            paths[index]=path;
        }catch(Exception){Dispose();}
        cancel.ThrowIfCancellationRequested();
        return source;
    }

    private async Task<byte[]> Restore(int index,string path,int length,CancellationToken cancel)
    {
        byte[] pixels=new byte[length];
        try{
            await bank!.ReadAsync(Offset(index),pixels,0,length);
            if(TexturePixels.Hash(pixels)==hashes[index]){
                ages[index]=++serial;Hits++;
                return pixels;
            }
        }catch(Exception){ /* Drop optional backing and retry from disc. */ }
        Dispose();
        cancel.ThrowIfCancellationRequested();
        return await ModelMipRead.ReadAsync(path,length,cancel);
    }

    public void Dispose()
    {
        disabled=true;
        bank?.Dispose();bank=null;
        Array.Clear(paths,0,paths.Length);
    }
}
