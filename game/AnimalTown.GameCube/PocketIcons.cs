using System;
using System.IO;
using AnimalTown;
using static AnimalTown.ItemIconSheet;
using Dolphin.Graphics;
using Dolphin.Memory;

// The 8x4 sheet contains four icons per 128px GX page. Only the distinct
// 64px icons in the current grid need GPU leases, even for a full backpack.
internal sealed class PocketIcons : IDisposable
{
    private readonly CachedTexture?[] tiles=new CachedTexture?[Count];
    private AramBuffer? backing;
    private uint resident,stored,sourceHash;
    private long releaseAt;

    // Called between frames, before reserving room for any new pages.
    internal int Retain(uint wanted,long now,bool pressure)
    {
        if(wanted!=0)releaseAt=now+2000000;
        else if(!pressure&&now<releaseAt)return 0;
        if(resident==wanted)return 0;
        int bytes=0;
        for(int i=0;i<Count;i++){
            if((wanted&(1u<<i))!=0){
                if(tiles[i]==null)bytes+=TileBytes;
            }else if(tiles[i]!=null){
                TextureCache.Release(tiles[i]!,evict:true);
                tiles[i]=null;
            }
        }
        resident&=wanted;
        return bytes;
    }

    internal void Load(uint wanted)
    {
        uint restore=wanted&~resident&stored;
        if(restore!=0){
            var pixels=new byte[TileBytes];
            for(int i=0;i<Count;i++)if((restore&(1u<<i))!=0){
                try{backing!.ReadAsync(i*TileBytes,pixels,0,TileBytes).GetAwaiter().GetResult();}
                catch(Exception){DropBacking();break;}
                Upload(i,pixels);
            }
        }
        if((wanted&~resident)!=0){
            LoadMissing(wanted&~resident);
            AnimalTown.GameCube.NativeTexturePages.Collect();
        }
    }

    private void LoadMissing(uint missing)
    {
        using var stream=File.OpenRead(ContentPaths.Asset("item-icons.dndtex"));
        var source=new ItemIconSheet(stream,missing);
        sourceHash=source.SourceHash;
        backing??=UiAtlasBacking.Allocate(Count*TileBytes);
        while(true){
            var pixels=source.Next(out int icon);
            if(pixels==null)return;
            if(backing!=null){
                try{
                    backing.WriteAsync(pixels,0,icon*TileBytes,TileBytes).GetAwaiter().GetResult();
                    stored|=1u<<icon;
                }catch(Exception){DropBacking();}
            }
            Upload(icon,pixels);
        }
    }

    private void Upload(int icon,byte[] pixels)
    {
        var entry=new CachedTexture{Source="pocket-icon:"+icon,SourceHash=sourceHash,
            SourceWidth=Edge,SourceHeight=Edge,Pages=new Texture2D[1]};
        entry.Pages[0]=TextureCache.UploadPixels(Edge,Edge,Format,pixels);
        tiles[icon]=TextureCache.Store(entry);
        resident|=1u<<icon;
    }

    internal void Draw(Draw2D ui,int item,RectF target)
    {
        ui.DrawTexture(tiles[Catalog.IconId(item)]!.Pages[0],new RectF(0,0,Edge,Edge),target,Color32.White);
    }

    private void DropBacking()
    {
        backing?.Dispose();
        backing=null;
        stored=0;
    }
    public void Dispose()
    {
        Retain(0,0,true);
        DropBacking();
    }
}
