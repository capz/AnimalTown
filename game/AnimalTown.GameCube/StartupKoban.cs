using System;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;

// A fixed view of the existing Koban. Only the visible shell and
// attendant are resident, and the title releases them before opening a town.
internal sealed class StartupKoban : IDisposable
{
    private readonly Renderer renderer=new Renderer(GraphicsDevice.Default);
    private readonly Camera camera=new Camera(48,0,.1f,16);
    private readonly RenderSettings lighting=new RenderSettings{Ambient=new Color32(157,152,145),LightCount=1};
    private readonly Transform room=new Transform{LocalScale=new Vector3(1.5f,1,1.5f)};
    private readonly Transform officer=new Transform{
        LocalPosition=new Vector3(1.23f,.34f,1.08f),
        LocalScale=new Vector3(1.78f,1.78f,1.78f)
    };
    private readonly Model?[] models=new Model?[5];
    private readonly ModelInstance?[] instances=new ModelInstance?[5];
    private readonly Material ceilingMaterial=new Material{Cull=CullMode.None,Color=new Color32(192,174,145)};
    private Mesh? ceiling;
    private int headNode=-1;
    private Quaternion facing;


    private readonly string officerModel;
    private readonly int officerAppearance;
    internal StartupKoban(bool textureFree,int savedDay=-1)
    {
        var eye=new Vector3(2.31f,1.86f,5.75f);
        camera.LookAt(eye,new Vector3(eye.X,.90f,0),new Vector3(0,1,0));
        lighting.Lights[0]=new SceneLight(LightKind.Directional,new Color32(122,119,114),Vector3.Zero,new Vector3(-.45f,-.42f,-.80f));
        var koban=BuildingCatalog.Koban;
        var clock=new TownClock();clock.Update(NativeCalendar.ReadClock());
        officerModel=KobanDuty.ModelForDay(Math.Max(savedDay,clock.TownDay));
        officerAppearance=Array.IndexOf(VillagerAppearance.Models,officerModel);
        try{
            Load(0,koban.Floor,true,textureFree);
            Load(1,koban.North,true,textureFree);
            Load(2,koban.West,true,textureFree);
            Load(3,koban.East,true,textureFree);
            Load(4,officerModel,false);
            // The game normally views interiors from above with no ceiling.
            // Close the top of the existing shell for the wider counter view.
            ceiling=Mesh.Create(new[]{
                new VertexPositionColor(new Vector3(0,2.8f,0),Color32.White),
                new VertexPositionColor(new Vector3(4,2.8f,0),Color32.White),
                new VertexPositionColor(new Vector3(4,2.8f,4),Color32.White),
                new VertexPositionColor(new Vector3(0,2.8f,4),Color32.White)
            },new ushort[]{0,1,2,0,2,3});
            var attendant=instances[4]!;
            VillagerEyes.Register(officerAppearance,attendant);
            if(attendant.Model.TryGetAnimation("Idle",out _)){
                attendant.Animator.Play("Idle",true);
                attendant.Update(.35f);
            }
            FacePlayer(attendant,eye);
        }catch(Exception error){
            Dispose();
            DebugOverlay.WriteLine("ANIMALTOWN STARTUP KOBAN LOAD ERROR "+error.Message);
        }
    }

    private void FacePlayer(ModelInstance attendant,Vector3 eye)
    {
        var toEye=eye-officer.LocalPosition;
        float yaw=(float)Math.Atan2(toEye.X,toEye.Z);
        officer.LocalRotation=new Quaternion(0,(float)Math.Sin(yaw*.5f),0,(float)Math.Cos(yaw*.5f));

        // Aim the posed head's +Z axis at the camera from the attendant's eyes.
        var localEye=new Vector3(0,toEye.Y,(float)Math.Sqrt(toEye.X*toEye.X+toEye.Z*toEye.Z))*(1/officer.LocalScale.Y);
        for(int node=0;node<attendant.Model.NodeCount;node++){
            if(attendant.Model.GetNodeName(node)!="Head")continue;
            var head=new float[16];
            attendant.GetNodeTransform(node,head);
            var offset=localEye-new Vector3(head[12],head[13],head[14]);
            float x=offset.X*head[0]+offset.Y*head[1]+offset.Z*head[2];
            float y=offset.X*head[4]+offset.Y*head[5]+offset.Z*head[6]-.13f;
            float z=offset.X*head[8]+offset.Y*head[9]+offset.Z*head[10];
            float length=(float)Math.Sqrt(x*x+y*y+z*z);
            headNode=node;
            facing=new Quaternion(-y,x,0,length+z);
            SetSurprised(false);
            return;
        }
    }

    internal void SetSurprised(bool surprised)
    {
        if(headNode<0||instances[4]==null)return;
        // A small local roll keeps the attendant looking at the player.
        var q=facing;
        if(surprised){
            const float sin=.087156f,cos=.996195f;
            q=new Quaternion(q.X*cos+q.Y*sin,q.Y*cos-q.X*sin,q.Z*cos+q.W*sin,q.W*cos-q.Z*sin);
        }
        instances[4]!.SetNodeOffset(headNode,Vector3.Zero,q,Vector3.One);
    }

    // The streamer needs a completed first draw before accepting either fine
    // level. Warm up behind the backdrop, outside the visible conversation.
    internal void PreparePortrait(Draw2D ui,TitleBackdrop background)
    {
        var model=models[4];
        if(model==null)return;
        var device=GraphicsDevice.Default;
        background.Prepare();device.BeginFrame(TitleBackdrop.Color);
        do{Draw();ui.Begin();background.Draw(ui);ui.End();}while(device.NextFramePart());
        device.EndFrame();
        var info=new int[4];
        for(int level=0;level<2;level++){
            int edge=NativeModelTextures.State(model,128,info);
            if(edge<0)break;
            try{
                var bytes=ModelMipRead.ReadAsync(ContentPaths.Root+officerModel+"-tex"+edge+"-mip0.bin",info[3],default).GetAwaiter().GetResult();
                if(NativeModelTextures.Apply(model,edge,bytes)<=0)break;
                DebugOverlay.WriteLine("ANIMALTOWN KOBAN DETAIL "+edge);
            }catch(Exception error){
                DebugOverlay.WriteLine("ANIMALTOWN KOBAN DETAIL FALLBACK "+error.Message);
                break;
            }
        }
    }

    private void Load(int index,string name,bool building,bool textureFree=false)
    {
        var load=building?Model.LoadAsync(ContentPaths.Root+TexturePolicy.BuildingModelFile(name,textureFree),default,256*1024):ModelResources.LoadAsync(name);
        var model=load.GetAwaiter().GetResult();
        models[index]=model;
        if(building&&NativeBuildings.Retain(model)!=1)throw new InvalidOperationException("Could not retain "+name);
        instances[index]=model.CreateInstance(building?16*1024:ModelMemoryPlan.MaximumInstanceBytes);
    }

    internal void Draw()
    {
        if(instances[4]==null)return;
        renderer.Begin3D(camera,lighting);
        try{
            renderer.DrawMesh(ceiling!,ceilingMaterial,room);
            for(int i=0;i<4;i++)renderer.DrawModel(instances[i]!,room);
            renderer.DrawModel(instances[4]!,officer);
            float open=VillagerGaze.Opening(0,Dolphin.Timing.Clock.Timestamp/1000,EyeCatalog.Styles[VillagerEyes.Style(officerAppearance)].Rest,false);
            VillagerEyes.Draw(renderer,officer,instances[4]!,officerAppearance,0,open,0xffffff);
        }finally{renderer.End3D();}
    }

    public void Dispose()
    {
        ceiling?.Dispose();ceiling=null;
        for(int i=0;i<models.Length;i++){
            instances[i]?.Dispose();instances[i]=null;
            models[i]?.Dispose();models[i]=null;
        }
    }
}
