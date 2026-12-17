using System.IO;

namespace AnimalTown;

// Walk in source-page order so each 128px page is fetched at most once.
// Preserve the original atlas's alpha-weighted RGB5A3 conversion per tile.
public sealed class ItemIconSheet
{
    public const int Edge=64,Columns=8,Count=32,Format=5,TileBytes=Edge*Edge*2;
    private readonly TextureAtlasStream source;
    private readonly byte[] rgba=new byte[Edge*Edge*4];
    private readonly uint wanted;
    private int cursor,loadedPage=-1;
    private byte[] page=null!;
    public uint SourceHash=>source.SourceHash;

    public ItemIconSheet(Stream stream,uint wanted)
    {
        source=new TextureAtlasStream(stream);
        if(source.Width!=Columns*Edge||source.Height!=Count/Columns*Edge||TextureAtlasStream.Edge!=2*Edge)
            throw new InvalidOperationException("Unexpected item icon sheet layout");
        this.wanted=wanted;
    }

    public static uint Mask(int item)=>item==0?0u:1u<<Catalog.IconId(item);

    public byte[]? Next(out int icon)
    {
        while(cursor<Count){
            int index=cursor++,parent=index/4;
            int x=parent%source.Columns,y=parent/source.Columns;
            int col=index%2,row=index/2%2;
            icon=(2*y+row)*Columns+2*x+col;
            if((wanted&(1u<<icon))==0)continue;
            if(loadedPage!=parent){
                page=source.ReadPage(x,y);
                loadedPage=parent;
            }
            TexturePixels.Resample(page,col*Edge,row*Edge,Edge,Edge,rgba,Edge,Edge);
            return TexturePixels.Encode(rgba,Edge,Edge,Format);
        }
        icon=-1;
        return null;
    }
}
