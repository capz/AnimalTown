using System;
using System.IO;
using AnimalTown;
using Dolphin.Graphics;

// One shared indexed mesh per visible model type, including the current draft.
// Vertices are millimetres and baked RGB. No textures or per-item instances.
internal sealed class FurnitureModels : IDisposable
{
    private readonly Material material=new Material{Cull=CullMode.None,Lighting=LightingMode.Unlit};
    private readonly Transform pose=new Transform();
    private readonly Mesh?[] meshes=new Mesh?[9];
    private int resident;
    private static int Part(int id)
    {
        if(id>=Furniture.Chair&&id<=Furniture.Stall)return id-Furniture.Chair;
        if(id==Furniture.Lamp)return 4;
        return Catalog.CampItem(id)?5+id-Catalog.Bedroll:-1;
    }

    internal void Prepare(GameState state,int room,int preview)
    {
        int wanted=preview==0?0:1<<Part(preview);
        for(int i=0;i<state.Town.PlacedCount;i++){
            var p=state.Town.Placed[i];
            if(p.Room==room)wanted|=1<<Part(p.Item);
        }
        if(wanted==resident)return;
        for(int i=0;i<meshes.Length;i++){
            if((wanted&(1<<i))!=0)continue;
            meshes[i]?.Dispose();meshes[i]=null;
        }
        if((wanted&~resident)!=0)Load(wanted);
        resident=wanted;
    }

    private static int Word(byte[] bytes,ref int at)
    {
        if(at+2>bytes.Length)throw new InvalidOperationException("Truncated furniture data");
        int value=bytes[at]|bytes[at+1]<<8;at+=2;return value;
    }
    private static float Metres(byte[] bytes,ref int at)
    {
        int value=Word(bytes,ref at);
        return (value>=32768?value-65536:value)*.001f;
    }
    private void Load(int wanted)
    {
        byte[] bytes=File.ReadAllBytes(ContentPaths.Asset("furniture.bin"));
        if(bytes.Length<4||bytes[0]!=65||bytes[1]!=84||bytes[2]!=70||bytes[3]!=50)
            throw new InvalidOperationException("Invalid furniture header");
        int at=4;
        try{
            for(int part=0;part<meshes.Length;part++){
                int id=Word(bytes,ref at),count=Word(bytes,ref at),length=Word(bytes,ref at);
                int end=at+count*9+length*2;
                if(Part(id)!=part||count<3||count>2048||length<3||length>3600||length%3!=0||end>bytes.Length)
                    throw new InvalidOperationException("Invalid furniture record");
                if((wanted&(1<<part))==0||meshes[part]!=null){at=end;continue;}
                var vertices=new VertexPositionColor[count];var indices=new ushort[length];
                for(int i=0;i<count;i++){
                    var point=new Vector3(Metres(bytes,ref at),Metres(bytes,ref at),Metres(bytes,ref at));
                    vertices[i]=new VertexPositionColor(point,new Color32(bytes[at],bytes[at+1],bytes[at+2]));at+=3;
                }
                for(int i=0;i<length;i++){
                    int index=Word(bytes,ref at);
                    if(index>=count)throw new InvalidOperationException("Invalid furniture index");
                    indices[i]=(ushort)index;
                }
                meshes[part]=Mesh.Create(vertices,indices);
            }
            if(at!=bytes.Length)throw new InvalidOperationException("Unexpected furniture data");
        }catch{Dispose();throw;}
    }
    internal void Draw(Renderer renderer,Transform world,int item,Vector3 position,Quaternion rotation)
    {
        pose.Parent=world;
        pose.LocalPosition=position;pose.LocalRotation=rotation;
        pose.LocalScale=new Vector3(1,1,1);
        renderer.DrawMesh(meshes[Part(item)]!,material,pose);
    }
    public void Dispose()
    {
        for(int i=0;i<meshes.Length;i++){meshes[i]?.Dispose();meshes[i]=null;}
        resident=0;
    }
}
