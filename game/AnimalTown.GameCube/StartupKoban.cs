using System;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;

// A close, fixed view of the existing Koban. Only the visible shell and
// attendant are resident, and the title releases them before opening a town.
internal sealed class StartupKoban : IDisposable
{
    private readonly Renderer renderer=new Renderer(GraphicsDevice.Default);
    private readonly Camera camera=new Camera(40,0,.1f,16);
    private readonly Transform room=new Transform{LocalScale=new Vector3(1.5f,1,1.5f)};
    private readonly Transform officer=new Transform{
        LocalPosition=new Vector3(1.43f,.34f,1.08f),
        LocalScale=new Vector3(1.78f,1.78f,1.78f)
    };
    private readonly Model?[] models=new Model?[5];
    private readonly ModelInstance?[] instances=new ModelInstance?[5];

    internal StartupKoban()
    {
        camera.LookAt(new Vector3(2.28f,1.82f,4.7f),new Vector3(2.28f,1.08f,0),new Vector3(0,1,0));
        var koban=BuildingCatalog.Koban;
        try{
            Load(0,koban.Floor,true);
            Load(1,koban.North,true);
            Load(2,koban.West,true);
            Load(3,koban.East,true);
            Load(4,"pugofficer",false);
            var attendant=instances[4]!;
            if(attendant.Model.TryGetAnimation("Idle",out _)){
                attendant.Animator.Play("Idle",true);
                attendant.Update(.35f);
            }
        }catch(Exception error){
            Dispose();
            DebugOverlay.WriteLine("ANIMALTOWN STARTUP KOBAN LOAD ERROR "+error.Message);
        }
    }

    private void Load(int index,string name,bool building)
    {
        var path=TexturePolicy.ModelPath(name,TextureResolution.Size128);
        var load=building?Model.LoadAsync(path,default,256*1024):ModelResources.LoadAsync(name);
        var model=load.GetAwaiter().GetResult();
        models[index]=model;
        if(building&&NativeBuildings.Retain(model)!=1)throw new InvalidOperationException("Could not retain "+name);
        instances[index]=model.CreateInstance(building?16*1024:ModelMemoryPlan.MaximumInstanceBytes);
    }

    internal void Draw()
    {
        if(instances[4]==null)return;
        renderer.Begin3D(camera);
        try{
            for(int i=0;i<4;i++)renderer.DrawModel(instances[i]!,room);
            renderer.DrawModel(instances[4]!,officer);
        }finally{renderer.End3D();}
    }

    public void Dispose()
    {
        for(int i=0;i<models.Length;i++){
            instances[i]?.Dispose();instances[i]=null;
            models[i]?.Dispose();models[i]=null;
        }
    }
}
