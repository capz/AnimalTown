using System;
using System.IO;
using AnimalTown;
using Dolphin.Graphics;
using Hypercube;
using Hypercube.GameCube;

// Cache owns GPU resources. Entries retain identity/metrics, never source pixels.
internal sealed class CachedTexture
{
    internal string Source="";
    internal uint SourceHash;
    internal int SourceWidth,SourceHeight,References,LastUse;
    internal bool Atlas;
    internal Texture2D[] Pages=new Texture2D[0];
    internal Font? Typeface;
    internal ResourceLease[] Leases=new ResourceLease[0];
    internal int OwnedPages,LeasedPages;
    internal int Bytes {get{int n=0;for(int i=0;i<Pages.Length;i++)n+=Pages[i].NativeBytes;return n;}}
    internal void Draw(Draw2D ui,RectF source,RectF target,Color32 color,float rotation=0,Vector2 pivot=default)
    {
        int columns=(SourceWidth+127)/128;
        for(int py=(int)source.Y/128;py<(int)Math.Ceiling((source.Y+source.Height)/128);py++)
        for(int px=(int)source.X/128;px<(int)Math.Ceiling((source.X+source.Width)/128);px++){
            float x=Math.Max(source.X,px*128),y=Math.Max(source.Y,py*128),right=Math.Min(source.X+source.Width,(px+1)*128),bottom=Math.Min(source.Y+source.Height,(py+1)*128);
            float dx=(x-source.X)*target.Width/source.Width,dy=(y-source.Y)*target.Height/source.Height;
            ui.DrawTexture(Pages[py*columns+px],new RectF(x-px*128,y-py*128,right-x,bottom-y),new RectF(target.X+dx,target.Y+dy,(right-x)*target.Width/source.Width,(bottom-y)*target.Height/source.Height),color,rotation,new Vector2(pivot.X-dx,pivot.Y-dy));
        }
    }
}
internal static class TextureCache
{
    private static readonly CachedTexture?[] entries=new CachedTexture?[256];
    private const int Budget=4*1024*1024;
    // Every resident page has one registry lease. Entry References is the
    // application's LRU policy; only the registry disposes registered pages.
    private static readonly SharedGraphicsResources resources=new SharedGraphicsResources(4096,4096,Budget);
    private static int clock,nextResource;

    internal static int Hits,Misses,Evictions;
    internal static int ResidentBytes {get{int n=0;for(int i=0;i<entries.Length;i++)if(entries[i]!=null)n+=entries[i]!.Bytes;return n;}}
    // Only zero-reference entries can be reclaimed by TrimUnused.
    internal static int IdleBytes
    {
        get{
            int bytes=0;
            foreach(var entry in entries)if(entry!=null&&entry.References==0)bytes+=entry.Bytes;
            return bytes;
        }
    }
    // Counts resident pages, including released entries waiting for TrimUnused.
    // Shared gameplay font leases may stay resident; picker portraits and the
    // title wordmark must reach zero before the first gameplay frame.
    internal static int SourceBytesContaining(string sourcePart)
    {
        int bytes=0;
        for(int i=0;i<entries.Length;i++)if(entries[i]!=null&&entries[i]!.Source.Contains(sourcePart))bytes+=entries[i]!.Bytes;
        return bytes;
    }
    internal static CachedTexture? Find(string source,bool atlas)
    {for(int i=0;i<entries.Length;i++){var e=entries[i];if(e!=null&&e.Source==source&&e.Atlas==atlas){e.References++;e.LastUse=++clock;Hits++;return e;}}return null;}
    internal static void Release(CachedTexture source,bool evict=false)
    {
        if(evict&&GraphicsDevice.Default.IsFrameActive)throw new InvalidOperationException("Evict textures after EndFrame");
        if(source.References<1)throw new InvalidOperationException("Texture lease released twice");
        source.References--;
        if(!evict||source.References!=0)return;
        for(int i=0;i<entries.Length;i++)if(entries[i]==source){Dispose(source);entries[i]=null;Evictions++;return;}
    }
    // Mode transitions must return released splash/title pages to MEM1 even
    // when the cache's own byte limit has not been reached. Models and terrain
    // share that physical memory without charging this texture-only budget.
    internal static void TrimUnused()
    {
        for(int i=0;i<entries.Length;i++)if(entries[i]!=null&&entries[i]!.References==0){Dispose(entries[i]!);entries[i]=null;Evictions++;}
    }
    // Global pressure retires one owner per frame, after GX completion. Live
    // leases (fonts, terrain, doors) are never candidates, regardless of budget.
    internal static bool TrimOneUnused()
    {
        int oldest=-1;
        for(int i=0;i<entries.Length;i++)if(entries[i]!=null&&entries[i]!.References==0&&
            (oldest<0||entries[i]!.LastUse<entries[oldest]!.LastUse))oldest=i;
        if(oldest<0)return false;
        Dispose(entries[oldest]!);entries[oldest]=null;Evictions++;return true;
    }
    internal static CachedTexture Store(CachedTexture entry)
    {
        if(GraphicsDevice.Default.IsFrameActive)throw new InvalidOperationException("Load textures between frames");
        int bytes=entry.Bytes;
        while(ResidentBytes+bytes>Budget){int oldest=-1;for(int i=0;i<entries.Length;i++)if(entries[i]!=null&&entries[i]!.References==0&&(oldest<0||entries[i]!.LastUse<entries[oldest]!.LastUse))oldest=i;
            if(oldest<0){Dispose(entry);throw new InvalidOperationException("Pinned texture cache exceeds budget");}Dispose(entries[oldest]!);entries[oldest]=null;Evictions++;}
        for(int i=0;i<entries.Length;i++)if(entries[i]==null){try{
            entry.Leases=new ResourceLease[entry.Pages.Length];
            for(int page=0;page<entry.Pages.Length;page++){
                int key=nextResource++;resources.RegisterTexture(key,entry.Pages[page]);entry.OwnedPages++;
                entry.Leases[page]=resources.Acquire(key);entry.LeasedPages++;
            }
        }catch{Dispose(entry);throw;}
        entry.References=1;entry.LastUse=++clock;entries[i]=entry;Misses++;return entry;}
        Dispose(entry);throw new InvalidOperationException("Texture cache entry limit reached");
    }
    private static void Dispose(CachedTexture e)
    {
        if(GraphicsDevice.Default.IsFrameActive)throw new InvalidOperationException("Evict textures after EndFrame");
        e.Typeface?.Dispose();
        for(int i=0;i<e.LeasedPages;i++)resources.Release(e.Leases[i]);
        // EndFrame synchronously completes submitted GPU work. All other
        // resident pages retain a lease, so trimming only removes this entry.
        resources.TrimUnused(-1);
        for(int i=e.OwnedPages;i<e.Pages.Length;i++)e.Pages[i]?.Dispose();
        e.OwnedPages=e.LeasedPages=0;
    }
    internal static CachedTexture Load(string path,bool atlas=false,TextureResolution resolution=TexturePolicy.Default,UiAtlasBacking? backing=null,int pageMask=0)
    {
        // Disc URI + build commit identifies immutable original bytes before I/O.
        // Hash records the exact source package; policy/layout are separate keys.
        string key=BuildInfo.Commit+":"+path+":texture-v3:"+TexturePolicy.Width(resolution)+"x"+TexturePolicy.Height(resolution);
        if(pageMask!=0)key+=":pages="+pageMask;
        var cached=Find(key,atlas);if(cached!=null)return cached;
        var restored=backing?.Restore(key,pageMask);
        if(restored!=null)return restored;
        var loaded=LoadAndDecode(key,path,atlas,resolution,backing,pageMask);AnimalTown.GameCube.NativeTexturePages.Collect();return loaded;
    }
    private static CachedTexture LoadAndDecode(string key,string path,bool atlas,TextureResolution resolution,UiAtlasBacking? backing,int pageMask)
    {
        if(!atlas)return Decode(key,File.ReadAllBytes(path),false,resolution);
        using var stream=File.OpenRead(path);var source=new TextureAtlasStream(stream);
        int count=source.Columns*source.Rows;
        if(pageMask!=0&&(count>30||pageMask<0||pageMask>>count!=0))throw new IOException("Invalid atlas page mask");
        var entry=new CachedTexture{Source=key,SourceHash=source.SourceHash,SourceWidth=source.Width,SourceHeight=source.Height,Atlas=true,
            Pages=new Texture2D[pageMask==0?count:TextureAtlasStream.PageCount(pageMask)]};
        try{
            int slot=0;
            for(int y=0;y<source.Rows;y++)for(int x=0;x<source.Columns;x++){
                int index=y*source.Columns+x;
                bool upload=pageMask==0||(pageMask&(1<<index))!=0;
                // Keep a complete ARAM snapshot for changing headings, but only
                // selected pages acquire GPU leases. Page zero begins the snapshot.
                if(!upload&&(backing==null||index!=0&&!backing.Storing))continue;
                var texture=UploadAtlasPage(source.ReadPage(x,y),source,index,backing,upload);
                if(texture!=null)entry.Pages[slot++]=texture;
                AnimalTown.GameCube.NativeTexturePages.Collect();
            }
        }catch{backing?.Dispose();Dispose(entry);throw;}
        return Store(entry);
    }
    private static Texture2D? UploadAtlasPage(byte[] page,TextureAtlasStream source,int index,UiAtlasBacking? backing,bool upload)
    {
        int format=TexturePixels.Int(page,8);
        int width=TexturePixels.Width(page),height=TexturePixels.Height(page);
        byte[] pixels;
        if(format==2||format==5){
            // Fonts and color atlases are cooked into canonical GX tiles. Preserve them in
            // both MEM1 and ARAM without expanding the page into a temporary RGBA array.
            if(backing==null)return Texture2D.FromPackage(page,true);
            pixels=new byte[page.Length-32];
            Array.Copy(page,32,pixels,0,pixels.Length);
        }else{
            if(format!=3&&format!=4&&format!=5)format=6;
            var rgba=new byte[width*height*4];
            TexturePixels.Resample(page,0,0,width,height,rgba,width,height);
            pixels=TexturePixels.Encode(rgba,width,height,format);
        }
        if(backing!=null&&width==TextureAtlasStream.Edge&&height==TextureAtlasStream.Edge){
            if(index==0)backing.Begin(source,format,pixels.Length);
            backing.StorePage(index,pixels);
        }
        return upload?UploadPixels(width,height,format,pixels):null;
    }
    internal static Texture2D UploadPixels(int width,int height,int format,byte[] pixels)
    {
        var texture=Texture2D.CreateNative(width,height,(NativeTextureFormat)format,true);
        try{texture.ReplaceNative(pixels);return texture;}catch{texture.Dispose();throw;}
    }
    internal static CachedTexture LoadFloor(string path,TextureResolution resolution=TexturePolicy.Default,bool repeat=false,bool repeatV=true,byte[]? source=null)
    {
        string key=BuildInfo.Commit+":"+path+":floor-mip2-v8:"+(repeat?(repeatV?"repeat:":"repeat-clamp:"):"mirror:")+TexturePolicy.Width(resolution)+"x"+TexturePolicy.Height(resolution);
        var cached=Find(key,false);if(cached!=null)return cached;
        var loaded=DecodeFloor(key,path,resolution,repeat,repeatV,source);AnimalTown.GameCube.NativeTexturePages.Collect();return loaded;
    }
    private static CachedTexture DecodeFloor(string key,string path,TextureResolution resolution,bool repeat,bool repeatV,byte[]? source)
    {
        source??=File.ReadAllBytes(path);var package=FloorTexture.Prepare(source,resolution);
        var entry=new CachedTexture{Source=key,SourceHash=TexturePixels.Hash(source),SourceWidth=TexturePixels.Width(source),SourceHeight=TexturePixels.Height(source),Pages=new Texture2D[1]};
        try{var texture=Texture2D.FromPackage(package,true);entry.Pages[0]=texture;var wrap=repeat?TextureWrapMode.Repeat:TextureWrapMode.Mirror;texture.ConfigureSampler(wrap,repeat&&!repeatV?TextureWrapMode.Clamp:wrap,texture.MipLevels>1?TextureMinFilter.LinearMipmapNearest:TextureMinFilter.Linear,TextureMagFilter.Linear);}
        catch{Dispose(entry);throw;}
        return Store(entry);
    }
    private static CachedTexture Decode(string key,byte[] source,bool atlas,TextureResolution resolution)
    {
        TexturePixels.Validate(source);int w=TexturePixels.Width(source),h=TexturePixels.Height(source),format=TexturePixels.Int(source,8);
        int columns=atlas?(w+127)/128:1,rows=atlas?(h+127)/128:1;
        var entry=new CachedTexture{Source=key,SourceHash=TexturePixels.Hash(source),SourceWidth=w,SourceHeight=h,Atlas=atlas,Pages=new Texture2D[columns*rows]};
        int width=atlas?128:TexturePolicy.Width(resolution),height=atlas?128:TexturePolicy.Height(resolution);var rgba=new byte[width*height*4];if(format!=3&&format!=4&&format!=5)format=6;
        try{
            for(int py=0;py<rows;py++)for(int px=0;px<columns;px++){
                int sx=atlas?px*128:0,sy=atlas?py*128:0,sw=atlas?Math.Min(128,w-sx):w,sh=atlas?Math.Min(128,h-sy):h;
                int rw=atlas?sw:TexturePixels.FitWidth(w,h,resolution),rh=atlas?sh:TexturePixels.FitHeight(w,h,resolution);
                TexturePixels.Resample(source,sx,sy,sw,sh,rgba,rw,rh);
                var native=TexturePixels.Encode(rgba,rw,rh,format);
                var texture=Texture2D.CreateNative(rw,rh,(NativeTextureFormat)format,true);entry.Pages[py*columns+px]=texture;texture.ReplaceNative(native);
            }
        }catch{Dispose(entry);throw;}
        // Neither encoded originals nor decode/output scratch escape this scope.
        return Store(entry);
    }
}
