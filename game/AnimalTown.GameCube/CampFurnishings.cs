using System;
using System.IO;
using AnimalTown;
using Dolphin.Graphics;

// Indexed, unlit colors from the indigo room atlas. No per-placement model
// instances or texture pages. Release the kit when returning to town.
internal sealed class CampFurnishings : IDisposable
{
    private readonly Material material=new Material{Cull=CullMode.None,Lighting=LightingMode.Unlit};
    private readonly Transform pose=new Transform();
    private readonly Mesh?[] meshes=new Mesh?[4];
    private int crateX,crateZ;
    private bool loaded,starter;

    internal void Prepare(GameState state,int room)
    {
        crateX=crateZ=-1;
        if(room==0){if(loaded)Dispose();return;}
        if(BuildingWorld.RoomProfile(room)<0)return;
        starter=BuildingWorld.InteriorType(state,room)==BuildingCatalog.StarterTentType;
        for(int i=0;i<state.Town.PlacedCount;i++){
            var p=state.Town.Placed[i];
            if(p.Room!=room||!Catalog.CampItem(p.Item))continue;
            if(!loaded)Load();
            if(p.Item==Catalog.CampCrate){crateX=p.X;crateZ=p.Z;}
        }
    }

    private static int Word(byte[] bytes,ref int at)
    {
        int value=bytes[at]|bytes[at+1]<<8;at+=2;return value;
    }
    private static float Metres(byte[] bytes,ref int at)
    {
        int value=Word(bytes,ref at);
        return (value>=32768?value-65536:value)*.001f;
    }
    private void Load()
    {
        byte[] bytes=File.ReadAllBytes(ContentPaths.Asset("tent-items.bin"));
        if(bytes.Length<20||bytes[0]!=65||bytes[1]!=84||bytes[2]!=70||bytes[3]!=49)
            throw new InvalidOperationException("Invalid tent furniture header");
        int at=4;
        try{
            for(int part=0;part<meshes.Length;part++){
                int count=Word(bytes,ref at),length=Word(bytes,ref at);
                if(count<3||count>2048||length<3||length>3600||length%3!=0||at+count*9+length*2>bytes.Length)
                    throw new InvalidOperationException("Invalid tent furniture sizes");
                var vertices=new VertexPositionColor[count];var indices=new ushort[length];
                for(int i=0;i<count;i++){
                    var point=new Vector3(Metres(bytes,ref at),Metres(bytes,ref at),Metres(bytes,ref at));
                    vertices[i]=new VertexPositionColor(point,new Color32(bytes[at],bytes[at+1],bytes[at+2]));at+=3;
                }
                for(int i=0;i<length;i++){
                    int index=Word(bytes,ref at);
                    if(index>=count)throw new InvalidOperationException("Invalid tent furniture index");
                    indices[i]=(ushort)index;
                }
                meshes[part]=Mesh.Create(vertices,indices);
            }
            if(at!=bytes.Length)throw new InvalidOperationException("Unexpected tent furniture data");
            loaded=true;
        }catch{Dispose();throw;}
    }

    internal void Draw(Renderer renderer,Transform world,Placement p)
    {
        BuildingWorld.Footprint(p,out int width,out int depth);
        bool raised=p.Item==Catalog.CampLantern&&p.X==crateX&&p.Z==crateZ;
        float half=p.Rotation*.78539816f;
        pose.Parent=world;
        // Keep tall props just inside the curved ribs, including a lantern
        // sitting on the crate. Both use the same inset and grid anchor.
        float x=p.X+width*.5f,z=p.Z+depth*.5f;
        if(starter){
            float inset=p.Item==Catalog.Bedroll ? .15f:.30f;
            if(p.X==0)x+=inset;else if(p.X+width==4)x-=inset;
            if(p.Z==0)z+=inset;else if(p.Z+depth==4)z-=inset;
        }
        pose.LocalPosition=new Vector3(x,raised ? .677f:0,z);
        pose.LocalRotation=new Quaternion(0,(float)Math.Sin(half),0,(float)Math.Cos(half));
        float fit=p.Item==Catalog.CampCrate ? .80f:p.Item==Catalog.Bedroll ? .93f:1;
        pose.LocalScale=new Vector3(fit,1,fit);
        renderer.DrawMesh(meshes[p.Item-Catalog.Bedroll]!,material,pose);
    }

    public void Dispose()
    {
        for(int i=0;i<meshes.Length;i++){meshes[i]?.Dispose();meshes[i]=null;}
        loaded=false;
    }
}
