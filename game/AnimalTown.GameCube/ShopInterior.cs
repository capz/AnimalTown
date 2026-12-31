using System;
using System.IO;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Diagnostics;
using Dolphin.Timing;

// The authored cutaways share one GX atlas. Keep only the current floor resident.
internal sealed class ShopInterior : IDisposable
{
    private readonly RoomModel?[] parts=new RoomModel?[4];
    private readonly Material entrance=new Material{Cull=CullMode.None,Lighting=LightingMode.Unlit};
    private Mesh? front;
    private int current=-1;

    internal bool Simplified=>current>=0&&parts[0]==null;

    internal void Prepare(GameState state,int room,VisualMemoryPressure memory)
    {
        if(!TownShop.IsShop(room)){if(current>=0)Dispose();return;}
        int size=ShopLayout.Size(state);
        int next=room==TownShop.Upstairs?3:(size-5)/2;
        if(current==next)return;
        ReleaseFloor();
        try{
            for(int i=0;i<parts.Length;i++)parts[i]=new RoomModel("interior-"+next+"-"+i);
            front=FrontWall(size,next==3);
            current=next;
        }catch(ArgumentException error){Fallback(next,memory,error);}
        catch(IOException error){Fallback(next,memory,error);}
        catch(InvalidOperationException error){Fallback(next,memory,error);}
        catch{Dispose();throw;}
    }

    private void Fallback(int next,VisualMemoryPressure memory,Exception error)
    {
        ReleaseFloor();current=next;
        memory.AllocationFailed(RoomModel.Budget,Clock.Timestamp);
        DebugOverlay.WriteLine("ANIMALTOWN SHOP simplified floor "+next+" "+error.Message);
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
        renderer.DrawModel(parts[0]!.Instance,world);
        if(camera.WallVisible(0))renderer.DrawModel(parts[1]!.Instance,world);
        if(camera.WallVisible(1))renderer.DrawModel(parts[2]!.Instance,world);
        if(camera.WallVisible(2))renderer.DrawMesh(front!,entrance,world);
        if(camera.WallVisible(3))renderer.DrawModel(parts[3]!.Instance,world);
    }

    private void ReleaseFloor()
    {
        for(int i=0;i<parts.Length;i++){parts[i]?.Dispose();parts[i]=null;}
        front?.Dispose();front=null;current=-1;
    }

    public void Dispose()
    {
        ReleaseFloor();
    }
}
