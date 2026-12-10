using AnimalTown;
using Dolphin.Graphics;

// One fixed dynamic stream, updated before BeginFrame. Invisible slots are
// degenerate; visible drops retain the original alpha painter order and depth test.
internal sealed class RainRenderer : System.IDisposable
{
    private DynamicMesh? mesh;
    private VertexPositionColor[]? vertices;
    private readonly Transform pose=new Transform();
    private bool visible,snowMode;
    internal bool SnowDrawn {get;private set;}
    internal bool RainDrawn {get;private set;}
    internal void ResetDrawObservation(){SnowDrawn=RainDrawn=false;}
    private readonly Material material=new Material{Blend=BlendMode.Alpha,DepthWrite=false,Cull=CullMode.Back,Lighting=LightingMode.Unlit,Color=new Color32(195,222,236,155)};
    internal void Prepare(GameState state,double seconds,float eyeHeight,bool snow)
    {
        visible=false;snowMode=snow;
        material.Color=snow?new Color32(250,252,255,205):new Color32(195,222,236,155);
        float halfWidth=snow?.055f:.015f,height=snow?.11f:.7f,lean=snow?0:.095f;
        for(int i=0;i<DebugWeather.DropCount;i++){
            DebugWeather.Drop(i,state.X,state.Z,seconds,out float x,out float z,out float h,snow);
            var p=CylinderWorld.Surface(z,state.Z,TerrainElevation.At(state.Town,x,z)+h);
            bool draw=RenderView.Sphere(x,p.Y,p.Z,.8f,state.X,state.Z,eyeHeight)&&RenderView.AboveHorizon(p.Y,p.Z,.8f,state.Z,eyeHeight);
            if(draw)vertices??=new VertexPositionColor[DebugWeather.DropCount*6];
            if(vertices==null)continue;
            visible|=draw;int at=i*6;
            var a=new VertexPositionColor(draw?new Vector3(x-halfWidth,p.Y,p.Z):Vector3.Zero,Color32.White);
            var b=new VertexPositionColor(draw?new Vector3(x-halfWidth-lean,p.Y+height,p.Z):Vector3.Zero,Color32.White);
            var c=new VertexPositionColor(draw?new Vector3(x+halfWidth-lean,p.Y+height,p.Z):Vector3.Zero,Color32.White);
            var d=new VertexPositionColor(draw?new Vector3(x+halfWidth,p.Y,p.Z):Vector3.Zero,Color32.White);
            vertices[at]=a;vertices[at+1]=b;vertices[at+2]=c;vertices[at+3]=a;vertices[at+4]=c;vertices[at+5]=d;
        }
        if(visible){if(mesh==null)mesh=DynamicMesh.Create(vertices!);else mesh.SetVertices(vertices!);}
    }
    internal void Draw(Renderer renderer){if(visible&&mesh!=null){renderer.DrawMesh(mesh,material,pose);SnowDrawn=snowMode;RainDrawn=!snowMode;}}
    internal void RetireSnow(){if(snowMode)Dispose();}
    public void Dispose(){mesh?.Dispose();mesh=null;vertices=null;visible=snowMode=false;}
}
