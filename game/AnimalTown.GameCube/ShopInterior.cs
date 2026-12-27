using System;
using System.IO;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Diagnostics;
using Dolphin.Timing;

// The authored cutaways share one GX atlas. Keep only the current floor resident.
internal sealed class ShopInterior : IDisposable
{
    private static readonly string[] files={"shop0.bin","shop1.bin","shop2.bin","shop3.bin"};
    private readonly Mesh?[] parts=new Mesh?[4];
    private readonly Material material=new Material{Cull=CullMode.None,Lighting=LightingMode.Unlit,Color=Color32.White};
    private readonly Material entrance=new Material{Cull=CullMode.None,Lighting=LightingMode.Unlit};
    private Mesh? front;
    private Texture2D? atlas;
    private int current=-1;

    internal bool Simplified=>current>=0&&atlas==null;
    private const int AtlasBytes=256*256*2;

    internal void Prepare(GameState state,int room,VisualMemoryPressure memory)
    {
        if(!TownShop.IsShop(room)){if(current>=0)Dispose();return;}
        int size=ShopLayout.Size(state);
        int next=room==TownShop.Upstairs?3:(size-5)/2;
        if(current==next)return;
        ReleaseFloor();
        try{
            if(atlas==null){
                byte[] pixels=File.ReadAllBytes(ContentPaths.Asset("shops.rgb"));
                if(pixels.Length!=AtlasBytes)throw new InvalidOperationException("Invalid shop atlas");
                atlas=Texture2D.CreateNative(256,256,NativeTextureFormat.Rgb565,true);
                atlas.ReplaceNative(pixels);
                material.Texture=atlas;
            }
            Load(File.ReadAllBytes(ContentPaths.Asset(files[next])));
            front=FrontWall(size,next==3);
            current=next;
        }catch(ArgumentException error){
            // The SDK can reject either the atlas or a mesh even when total free
            // memory looks sufficient. Retire partial uploads before drawing
            // with the existing cube batch. Retry only on the next floor/visit.
            int bytes=atlas==null?AtlasBytes:0;
            Dispose();
            current=next;
            memory.AllocationFailed(bytes,Clock.Timestamp);
            DebugOverlay.WriteLine("ANIMALTOWN SHOP simplified floor "+next+" "+error.Message);
        }catch{Dispose();throw;}
    }

    private static int Word(byte[] data,ref int at)
    {
        int n=data[at]|data[at+1]<<8;at+=2;return n;
    }

    private static float Metres(byte[] data,ref int at)
    {
        int n=Word(data,ref at);
        return (n>=32768?n-65536:n)*.001f;
    }

    private void Load(byte[] data)
    {
        if(data.Length<20||data[0]!=65||data[1]!=84||data[2]!=83||data[3]!=49)
            throw new InvalidOperationException("Invalid shop floor");
        int at=4,remaining=15000;
        for(int p=0;p<parts.Length;p++){
            if(at+4>data.Length)throw new InvalidOperationException("Missing shop section");
            int count=Word(data,ref at),length=Word(data,ref at);
            if(count<3||count>10000||length<3||length>remaining||length%3!=0||at+count*11+length*2>data.Length)
                throw new InvalidOperationException("Invalid shop geometry");
            remaining-=length;
            var vertices=new VertexPositionColorTexture[count];
            var indices=new ushort[length];
            for(int i=0;i<count;i++){
                var pos=new Vector3(Metres(data,ref at),Metres(data,ref at),Metres(data,ref at));
                var uv=new Vector2(Word(data,ref at)/65535f,Word(data,ref at)/65535f);
                byte light=data[at++];
                vertices[i]=new VertexPositionColorTexture(pos,new Color32(light,light,light),uv);
            }
            for(int i=0;i<length;i++){
                int index=Word(data,ref at);
                if(index>=count)throw new InvalidOperationException("Invalid shop index");
                indices[i]=(ushort)index;
            }
            parts[p]=Mesh.Create(vertices,indices);
        }
        if(at!=data.Length)throw new InvalidOperationException("Trailing shop data");
    }

    // The exported models have open fronts. Close the fourth wall only in reverse views.
    private static Mesh FrontWall(int n,bool upper)
    {
        var g=new HelipadRenderer.Geometry();
        var oak=n==5?new Color32(143,80,40):new Color32(225,187,136);
        var cream=new Color32(255,244,218);
        var trim=n==5?new Color32(192,67,48):n==7?new Color32(23,110,211):new Color32(115,183,152);
        g.Box(0,0,n,n,2.7f,.13f,cream);
        g.Box(0,0,n-.04f,n,.19f,.05f,oak);
        g.Box(0,2.22f,n-.05f,n,.36f,.06f,trim);
        g.Box(0,2.32f,n-.08f,n,.06f,.04f,cream);
        g.Box(0,2.58f,n-.1f,n,.13f,.19f,oak);
        if(!upper){
            float mid=n*.5f;
            g.Box(mid-.66f,0,n-.1f,1.32f,2.2f,.11f,oak);
            g.Box(mid-.55f,0,n-.14f,1.1f,2.07f,.05f,n==5?new Color32(202,141,83):new Color32(159,216,230));
            g.Box(mid+.32f,.85f,n-.19f,.08f,.23f,.06f,new Color32(236,178,61));
        }
        return g.Mesh();
    }

    internal void Draw(Renderer renderer,Transform world,InteriorCamera camera)
    {
        if(current<0||Simplified)return;
        renderer.DrawMesh(parts[0]!,material,world);
        if(camera.WallVisible(0))renderer.DrawMesh(parts[1]!,material,world);
        if(camera.WallVisible(1))renderer.DrawMesh(parts[2]!,material,world);
        if(camera.WallVisible(2))renderer.DrawMesh(front!,entrance,world);
        if(camera.WallVisible(3))renderer.DrawMesh(parts[3]!,material,world);
    }

    private void ReleaseFloor()
    {
        for(int i=0;i<parts.Length;i++){parts[i]?.Dispose();parts[i]=null;}
        front?.Dispose();front=null;current=-1;
    }

    public void Dispose()
    {
        ReleaseFloor();material.Texture=null;atlas?.Dispose();atlas=null;
    }
}
