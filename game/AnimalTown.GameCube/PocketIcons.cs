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
    private bool opened;
    private long releaseAt;

    internal int MissingBytes(uint wanted)
    {
        int bytes=0;
        for(uint missing=wanted&~resident;missing!=0;missing&=missing-1)bytes+=TileBytes;
        return bytes;
    }

    // Called between frames, before reserving room for any new pages.
    internal int Retain(uint wanted,long now,bool pressure)
    {
        if(wanted!=0)releaseAt=now+2000000;
        else if(!pressure&&now<releaseAt)return 0;
        if(resident==wanted)return 0;
        for(int i=0;i<Count;i++){
            if((wanted&(1u<<i))==0&&tiles[i]!=null){
                TextureCache.Release(tiles[i]!,evict:true);
                tiles[i]=null;
            }
        }
        resident&=wanted;
        return MissingBytes(wanted);
    }

    internal void Load(uint wanted)
    {
        if(opened&&(wanted&~resident)==0)return;
        opened=true;
        uint restore=wanted&~resident&stored;
        if(restore!=0){
            var pixels=new byte[TileBytes];
            for(int i=0;i<Count;i++)if((restore&(1u<<i))!=0){
                try{backing!.ReadAsync(i*TileBytes,pixels,0,TileBytes).GetAwaiter().GetResult();}
                catch(Exception){DropBacking();break;}
                Upload(i,pixels);
            }
        }
        if(wanted==0||(wanted&~resident)!=0){
            backing??=UiAtlasBacking.Allocate(Count*TileBytes);
            if(wanted==0&&backing==null)return;
            LoadMissing(wanted&~resident);
            AnimalTown.GameCube.NativeTexturePages.Collect();
        }
    }

    private void LoadMissing(uint missing)
    {
        // Fill the optional ARAM cache on the first grid visit, even with
        // empty pockets. A later purchase must not cause another disc seek.
        // Only the visible tiles need MEM1 textures.
        using var stream=File.OpenRead(ContentPaths.Asset("item-icons.dndtex"));
        var source=new ItemIconSheet(stream,backing==null?missing:uint.MaxValue);
        sourceHash=source.SourceHash;
        while(true){
            var pixels=source.Next(out int icon);
            if(pixels==null)return;
            if(backing!=null){
                try{
                    backing.WriteAsync(pixels,0,icon*TileBytes,TileBytes).GetAwaiter().GetResult();
                    stored|=1u<<icon;
                }catch(Exception){DropBacking();}
            }
            if((missing&(1u<<icon))!=0)Upload(icon,pixels);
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
