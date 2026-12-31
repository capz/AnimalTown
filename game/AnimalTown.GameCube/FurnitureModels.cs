using System;
using AnimalTown;
using Dolphin.Graphics;

// One reusable DNDM instance for each visible type, including the draft.
internal sealed class FurnitureModels : IDisposable
{
    private readonly Transform pose=new Transform();
    private readonly RoomModel?[] meshes=new RoomModel?[9];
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

    private void Load(int wanted)
    {
        try{
            for(int part=0;part<meshes.Length;part++){
                if((wanted&(1<<part))==0||meshes[part]!=null)continue;
                int id=part<4?Furniture.Chair+part:part==4?Furniture.Lamp:Catalog.Bedroll+part-5;
                meshes[part]=new RoomModel("furniture-"+id);
            }
        }catch{Dispose();throw;}
    }
    internal void Draw(Renderer renderer,Transform world,int item,Vector3 position,Quaternion rotation)
    {
        pose.Parent=world;
        pose.LocalPosition=position;pose.LocalRotation=rotation;
        pose.LocalScale=new Vector3(1,1,1);
        renderer.DrawModel(meshes[Part(item)]!.Instance,pose);
    }
    public void Dispose()
    {
        for(int i=0;i<meshes.Length;i++){meshes[i]?.Dispose();meshes[i]=null;}
        resident=0;
    }
}
