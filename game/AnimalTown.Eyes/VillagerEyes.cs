using Dolphin.Graphics;

// All submissions are synchronous on the render thread, including split
// frames. The title, town and remote guests share a single geometry array.
internal static class VillagerEyes
{
    private static readonly PolygonEyes eyes=new PolygonEyes();
    private static readonly float[] matrix=new float[16];
    private static readonly EyeJoint[] bind=new EyeJoint[EyeSurface.All.Length];
    private static readonly EyeJoint[] second=new EyeJoint[EyeSurface.All.Length];
    private static int bound;

    internal static void Register(int appearance,ModelInstance actor)
    {
        if((bound&(1<<appearance))!=0)return;
        var surface=EyeSurface.All[appearance];
        actor.GetNodeTransform(surface.Node,matrix);
        bind[appearance].InverseBind(matrix);
        if(surface.OtherPercent>0){
            actor.GetNodeTransform(surface.Other,matrix);
            second[appearance].InverseBind(matrix);
        }
        bound|=1<<appearance;
    }

    internal static void Draw(Renderer renderer,Transform pose,ModelInstance actor,int appearance,
                              float gaze,float opening,int tint)
    {
        var surface=EyeSurface.All[appearance];
        EyeJoint joint=default;
        float weight=surface.OtherPercent*.01f;
        actor.GetNodeTransform(surface.Node,matrix);
        joint.AddPose(matrix,bind[appearance],1-weight);
        if(surface.OtherPercent>0){
            actor.GetNodeTransform(surface.Other,matrix);
            joint.AddPose(matrix,second[appearance],weight);
        }
        eyes.Attach(surface,joint,tint);
        var iris=IrisColor.Palette[EyeCatalog.Styles[appearance].Swatch];
        eyes.Draw(renderer,pose,appearance,appearance,iris,gaze,0,opening);
    }
}
