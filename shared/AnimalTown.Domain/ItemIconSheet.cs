using System.IO;

namespace AnimalTown;

// RGB5A3 consists of 4x4 blocks. Read a full 64px band once, then copy
// 16 block rows per icon without seeking between those rows.
public sealed class ItemIconSheet
{
    public const int Edge=64,Columns=8,Count=32,Format=5,TileBytes=Edge*Edge*2;
    private const int RowBytes=Edge/4*32;
    private readonly Stream stream;
    private readonly byte[] band=new byte[Columns*TileBytes];
    private readonly byte[] tile=new byte[TileBytes];
    private readonly uint wanted;
    private int cursor,loaded=-1;
    public uint SourceHash {get;}

    public ItemIconSheet(Stream stream,uint wanted)
    {
        this.stream=stream;
        this.wanted=wanted;
        ReadExact(32);
        TexturePixels.ValidateHeader(band,stream.Length);
        if(TexturePixels.Width(band)!=Columns*Edge||TexturePixels.Height(band)!=Count/Columns*Edge||TexturePixels.Int(band,8)!=Format)
            throw new InvalidOperationException("Unexpected item icon sheet layout");

        // Hash the original header and entire payload, including any mip levels.
        int left=TexturePixels.Int(band,20);
        uint hash=Hash(2166136261,32);
        while(left>0){
            int count=Math.Min(left,band.Length);
            ReadExact(count);
            hash=Hash(hash,count);
            left-=count;
        }
        SourceHash=hash;
    }

    private uint Hash(uint hash,int count)
    {
        for(int i=0;i<count;i++)hash=(hash^band[i])*16777619;
        return hash;
    }

    private void ReadExact(int count)
    {
        int offset=0;
        while(offset<count){
            int n=stream.Read(band,offset,count-offset);
            if(n<=0)throw new IOException("Truncated item icon sheet");
            offset+=n;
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
                long offset=32L+y*band.Length;
                if((loaded<0||y!=loaded+1)&&stream.Seek(offset,SeekOrigin.Begin)!=offset)
                    throw new IOException("Could not seek to item icon band");
                ReadExact(band.Length);
                loaded=y;
            }
            int x=icon%Columns*RowBytes;
            for(int i=0;i<TileBytes;i+=RowBytes)Array.Copy(band,x+i*Columns,tile,i,RowBytes);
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
