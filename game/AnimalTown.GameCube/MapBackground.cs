using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Diagnostics;
using Dolphin.Timing;

// Sampled terrain only; live markers/grid stay in their original overlay order.
internal sealed class MapBackground : System.IDisposable
{
    // Rivers are three fine cells wide. A five-cell stride can miss entire
    // segments; sample every two cells while retaining a single cached quad.
    private const int SampleColumns=(Town.Width+1)/2,SampleRows=(Town.Height+1)/2;
    private const int TextureSize=SampleColumns<=32&&SampleRows<=32?32:SampleColumns<=64&&SampleRows<=64?64:128;
    internal const float Size=280,Scale=Size/Town.Width;
    internal const float MapHeight=Town.Height*Scale;
    // The grid depends only on the town dimensions, never the active save.
    // Keep its text across both AA passes and texture evictions.
    internal readonly string Dimensions=Town.Width+" x "+Town.Height;
    internal readonly string[] Columns=new string[Town.ScreenColumns];
    internal readonly string[] Rows=new string[Town.ScreenRows];
    internal const float MinimapSize=92,MinimapRadius=16;
    internal const float MinimapLeft=640-20-MinimapSize,MinimapTop=480-30-MinimapSize;
    // Scale both dimensions by sqrt(1/2) to show half the town's area.
    private const float ViewWidth=Town.Width*.70710678f,ViewHeight=Town.Height*.70710678f;
    private float viewX,viewZ;
    private const int CornerSegments=6;
    // Four arcs and four straight edges, two fan triangles per packed quad.
    private const int MinimapQuads=2*(CornerSegments+1);
    private readonly float[] minimapVertices=new float[MinimapQuads*24];
    private readonly Texture2D[] minimapTextures=new Texture2D[MinimapQuads];
    private Texture2D? texture;
    private Town? town;
    private int version=-1;
    public void Dispose()
    {
        // All minimap quads borrow one texture.
        System.Array.Clear(minimapTextures,0,minimapTextures.Length);
        texture?.Dispose();texture=null;town=null;version=-1;
    }
    internal MapBackground()
    {
        for(int i=0;i<Columns.Length;i++)Columns[i]=new string(new[]{(char)('A'+i)});
        for(int i=0;i<Rows.Length;i++)Rows[i]=(i+1).ToString();
        var first=default(Vector2);var previous=default(Vector2);int vertices=0;
        for(int corner=0;corner<4;corner++){
            float cx=corner==0||corner==3?MinimapRadius:MinimapSize-MinimapRadius;
            float cy=corner<2?MinimapRadius:MinimapSize-MinimapRadius;
            for(int i=0;i<=CornerSegments;i++){
                float angle=(corner+2)*1.5707964f+i*1.5707964f/CornerSegments;
                var next=new Vector2(cx+MinimapRadius*(float)Math.Cos(angle),cy+MinimapRadius*(float)Math.Sin(angle));
                if(corner==0&&i==0)first=next;else MinimapEdge(previous,next,ref vertices);
                previous=next;
            }
        }
        MinimapEdge(previous,first,ref vertices);
    }
    private void MinimapEdge(Vector2 a,Vector2 b,ref int at)
    {
        MinimapVertex(new Vector2(MinimapSize*.5f,MinimapSize*.5f),ref at);
        MinimapVertex(a,ref at);MinimapVertex(b,ref at);
    }
    private void MinimapVertex(Vector2 p,ref int at)
    {
        minimapVertices[at++]=MinimapLeft+p.X;minimapVertices[at++]=MinimapTop+p.Y;
        at+=2; // UVs follow the player in DrawMinimap.
    }
    private long retryAt;
    internal bool Ready=>texture!=null;
    internal void Prepare(Town current,VisualMemoryPressure memory)
    {
        if(town==current&&version==current.TerrainVersion)return;
        if(texture==null){
            long now=Clock.Timestamp;
            if(now<retryAt)return;
            try{texture=Texture2D.CreateNative(TextureSize,TextureSize,NativeTextureFormat.Rgba8,false);}
            catch(ArgumentException error){
                memory.AllocationFailed(TextureSize*TextureSize*4,now);
                retryAt=now+VisualMemoryPressure.FailureBackoffUs;
                DebugOverlay.WriteLine("ANIMALTOWN MAP deferred "+error.Message);
                return;
            }
            for(int i=0;i<MinimapQuads;i++)minimapTextures[i]=texture;
        }
        // ReplaceRgba copies synchronously. Only retain the native texture between uploads.
        var rgba=new byte[TextureSize*TextureSize*4];
        for(int z=0;z<SampleRows;z++)for(int x=0;x<SampleColumns;x++){
            var c=TileColor(WaterSurface.IsWater(current,x*2+1,z*2+1)?(int)Terrain.Sea:current.At(x*2+1,z*2+1));int p=(z*TextureSize+x)*4;rgba[p]=c.R;rgba[p+1]=c.G;rgba[p+2]=c.B;rgba[p+3]=255;
        }
        texture.ReplaceRgba(rgba);
        town=current;version=current.TerrainVersion;
    }
    internal static Color32 TileColor(int t)=>t==1||t==(int)Terrain.Sea?new Color32(75,154,187):t==2?new Color32(167,119,73):t==3?new Color32(229,209,150):t==4||WaterTerrain.IsCoast(t)?new Color32(130,127,92):t==5?new Color32(191,179,147):new Color32(119,168,88);
    internal void Draw(Draw2D ui)=>Draw(ui,new RectF(160,115,Size,MapHeight));
    internal void Draw(Draw2D ui,RectF bounds)=>ui.DrawTexture(texture!,new RectF(0,0,SampleColumns,SampleRows),bounds,Color32.White);
    internal void DrawMinimap(Draw2D ui,byte opacity,float x,float z)
    {
        viewX=Math.Clamp(x-ViewWidth*.5f,0,Town.Width-ViewWidth);
        viewZ=Math.Clamp(z-ViewHeight*.5f,0,Town.Height-ViewHeight);
        const float uScale=ViewWidth/MinimapSize/(2*TextureSize),vScale=ViewHeight/MinimapSize/(2*TextureSize);
        for(int i=0;i<minimapVertices.Length;i+=4){
            minimapVertices[i+2]=viewX/(2*TextureSize)+(minimapVertices[i]-MinimapLeft)*uScale;
            minimapVertices[i+3]=viewZ/(2*TextureSize)+(minimapVertices[i+1]-MinimapTop)*vScale;
        }
        ui.DrawTexturedQuads(minimapTextures,minimapVertices,MinimapQuads,new Color32(255,255,255,opacity));
    }
    internal bool MinimapPosition(float x,float z,bool player,out Vector2 position)
    {
        float px=(x-viewX)*MinimapSize/ViewWidth,py=(z-viewZ)*MinimapSize/ViewHeight;
        // Keep the entire player square inside even at a rounded town corner.
        const float margin=3;
        float y=Math.Clamp(py,margin,MinimapSize-margin);
        float dy=Math.Max(0,MinimapRadius+margin-Math.Min(y,MinimapSize-y));
        float inset=margin+MinimapRadius-(float)Math.Sqrt(MinimapRadius*MinimapRadius-dy*dy);
        position=new Vector2(MinimapLeft+Math.Clamp(px,inset,MinimapSize-inset),MinimapTop+y);
        return player||(py==y&&px>=inset&&px<=MinimapSize-inset);
    }
}
