using System.IO;

namespace AnimalTown;

// One RGB5A3 block row spans 4 KiB across all eight columns. Stream it
// directly into the requested icons to avoid a contiguous 64 KiB band.
public sealed class ItemIconSheet
{
    public const int Edge=64,Columns=8,Count=32,Format=5,TileBytes=Edge*Edge*2;
    private const int RowBytes=Edge/4*32,BandBytes=Columns*TileBytes;
    private const uint ColumnMask=(1u<<Columns)-1;
    private readonly Stream stream;
    private readonly byte[] row=new byte[Columns*RowBytes];
    private readonly byte[][] tiles=new byte[Columns][];
    private readonly uint wanted;
    private int cursor,loaded=-1,nextBand=-1,tileIndex;
    public uint SourceHash {get;}

    public ItemIconSheet(Stream stream,uint wanted)
    {
        this.stream=stream;
        this.wanted=wanted;
        ReadExact(32);
        TexturePixels.ValidateHeader(row,stream.Length);
        if(TexturePixels.Width(row)!=Columns*Edge||TexturePixels.Height(row)!=Count/Columns*Edge||TexturePixels.Int(row,8)!=Format)
            throw new InvalidOperationException("Unexpected item icon sheet layout");

        // Keep the first requested band during the source hash pass. A single
        // band (including the postcard icon) needs no second read or seek.
        for(int i=0;i<Count;i+=Columns){
            if(((wanted>>i)&ColumnMask)!=0){loaded=i/Columns;break;}
        }
        int length=TexturePixels.Int(row,20);
        uint hash=Hash(2166136261,32);
        for(int at=0;at<length;){
            int count=Math.Min(length-at,row.Length);
            ReadExact(count);
            hash=Hash(hash,count);
            if(at/BandBytes==loaded)CopyRow(loaded,at%BandBytes/Columns);
            at+=count;
        }
        SourceHash=hash;
    }

    private uint Hash(uint hash,int count)
    {
        for(int i=0;i<count;i++)hash=(hash^row[i])*16777619;
        return hash;
    }

    private void ReadExact(int count)
    {
        int offset=0;
        while(offset<count){
            int n=stream.Read(row,offset,count-offset);
            if(n<=0)throw new IOException("Truncated item icon sheet");
            offset+=n;
        }
    }

    // Pack wanted columns in return order, reusing the same slots in each band.
    private void CopyRow(int band,int at)
    {
        int slot=0;
        uint mask=(wanted>>(band*Columns))&ColumnMask;
        for(int x=0;mask!=0;x+=RowBytes,mask>>=1){
            if((mask&1)==0)continue;
            tiles[slot]??=new byte[TileBytes];
            Array.Copy(row,x,tiles[slot],at,RowBytes);
            slot++;
        }
    }

    public static uint Mask(int item)=>item==0?0u:1u<<Catalog.IconId(item);

    // The returned tile is reused on the next call.
    public byte[]? Next(out int icon)
    {
        while(cursor<Count){
            icon=cursor++;
            if((wanted&(1u<<icon))==0)continue;
            int y=icon/Columns;
            if(loaded!=y){
                long offset=32L+y*BandBytes;
                if(y!=nextBand&&stream.Seek(offset,SeekOrigin.Begin)!=offset)
                    throw new IOException("Could not seek to item icon band");
                for(int at=0;at<TileBytes;at+=RowBytes){
                    ReadExact(row.Length);
                    CopyRow(y,at);
                }
                loaded=y;
                nextBand=y+1;
                tileIndex=0;
            }
            var tile=tiles[0];
            if(tileIndex!=0)Array.Copy(tiles[tileIndex],0,tile,0,TileBytes);
            tileIndex++;
            Normalize(tile);
            return tile;
        }
        icon=-1;
        return null;
    }

    // Match TexturePixels.Resample + Encode. Transparent pixels lose hidden
    // colour and A3=7 becomes opaque RGB555. Everything else round-trips.
    private static void Normalize(byte[] tile)
    {
        for(int i=0;i<tile.Length;i+=2){
            int alpha=tile[i]>>4;
            if(alpha==0)tile[i]=tile[i+1]=0;
            else if(alpha==7){
                int r=tile[i]&15,g=tile[i+1]>>4,b=tile[i+1]&15;
                int value=0x8000|((r*17>>3)<<10)|((g*17>>3)<<5)|(b*17>>3);
                tile[i]=(byte)(value>>8);
                tile[i+1]=(byte)value;
            }
        }
    }
}
