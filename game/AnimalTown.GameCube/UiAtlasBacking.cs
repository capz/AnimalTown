using System;
using Dolphin.Memory;
using Dolphin.Diagnostics;

// One session-owned snapshot of the canonical GX pages. The loader owns the
// staging array until each DMA completes. Never publish a partial snapshot.
internal sealed class UiAtlasBacking : IDisposable
{
    private AramBuffer? buffer;
    private int pageBytes,format;
    private int width,height;
    private uint hash;
    private bool ready;
    internal bool Storing=>buffer!=null&&!ready;
    private long releaseAt;
    internal byte[]? Metrics; // Avoid a separate disc seek when reopening headings.
    internal int MenuPages; // Zero reserves the full atlas until the metrics are available.

    internal bool ShouldRelease(bool wanted,long now,bool pressure)
    {
        if(wanted)releaseAt=now+2000000;
        return !wanted&&(pressure||now>=releaseAt);
    }

    internal static AramBuffer? Allocate(int length)
    {
        if(!Aram.IsAvailable)return null;
        var stats=Aram.Statistics;
        if(stats.FreeBytes<length+ModelResidency.AramReserve||stats.LargestFreeBlockBytes<length||stats.AllocationCount>=248)return null;
        if(!Aram.TryAllocate(length,out var allocation))return null;
        return allocation;
    }

    internal void Begin(AnimalTown.TextureAtlasStream source,int nativeFormat,int bytes)
    {
        Dispose();
        int length=source.Columns*source.Rows*bytes;
        buffer=Allocate(length);
        if(buffer==null)return;
        pageBytes=bytes;
        format=nativeFormat;
        width=source.Width;
        height=source.Height;
        hash=source.SourceHash;
    }

    internal void StorePage(int index,byte[] pixels)
    {
        if(buffer==null)return;
        try{
            buffer.WriteAsync(pixels,0,index*pageBytes,pageBytes).GetAwaiter().GetResult();
            ready=(index+1)*pageBytes==buffer.Length;
            if(ready)DebugOverlay.WriteLine("ANIMALTOWN UI ARAM STORED bytes "+buffer.Length);
        }catch(Exception){Dispose();}
    }

    internal CachedTexture? Restore(string key,int pageMask=0)
    {
        if(!ready||buffer==null)return null;
        var pixels=new byte[pageBytes];
        int count=buffer.Length/pageBytes;
        var entry=new CachedTexture{Source=key,SourceHash=hash,SourceWidth=width,SourceHeight=height,
            Atlas=true,Pages=new Dolphin.Graphics.Texture2D[pageMask==0?count:AnimalTown.TextureAtlasStream.PageCount(pageMask)]};
        try{
            int slot=0;
            for(int i=0;i<count;i++){
                if(pageMask!=0&&(pageMask&(1<<i))==0)continue;
                buffer.ReadAsync(i*pageBytes,pixels,0,pageBytes).GetAwaiter().GetResult();
                entry.Pages[slot++]=TextureCache.UploadPixels(AnimalTown.TextureAtlasStream.Edge,AnimalTown.TextureAtlasStream.Edge,format,pixels);
            }
        }catch(Exception){
            foreach(var page in entry.Pages)page?.Dispose();
            Dispose();
            return null;
        }
        DebugOverlay.WriteLine("ANIMALTOWN UI ARAM RESTORE bytes "+entry.Pages.Length*pageBytes);
        return TextureCache.Store(entry);
    }

    public void Dispose()
    {
        buffer?.Dispose();
        buffer=null;
        ready=false;
    }
}
