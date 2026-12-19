using Dolphin.Graphics;

// All submissions are synchronous on the render thread, including split
// frames. The title, town and remote guests share a single geometry array.
internal static partial class VillagerEyes
{
    private static readonly PolygonEyes eyes=new PolygonEyes();
    private static readonly float[] matrix=new float[16];
    private static readonly EyeJoint[] bind=new EyeJoint[EyeSurface.All.Length];
    private static readonly EyeJoint[] second=new EyeJoint[EyeSurface.All.Length];
    private static int prepared,bound;
    private static readonly byte[] scratch=new byte[EyeRecord.Length];
    private static readonly byte[]?[] profiles=new byte[EyeRecord.Count][];
    private static readonly EyeSurface[] surfaces=new EyeSurface[EyeRecord.Count];
    static partial void ReadProfile(Model model,byte[] buffer);

    internal static int Style(int appearance,int requested=-1)
    {
        var b=profiles[appearance];
        return b==null?appearance:EyeRecord.Resolve(b,requested);
    }

    private static Face Fit(byte[] b,int at)=>new(EyeRecord.U16(b,at),EyeRecord.U16(b,at+2),
        EyeRecord.U16(b,56),EyeRecord.U16(b,58),EyeRecord.U16(b,at+6),0,
        EyeRecord.Word(b,59)&0xffffff,EyeRecord.Word(b,62)&0xffffff,b[35]);

    // The pinned player sheds its DNMD header, textures and optional trailer
    // before its first instance exists. Capture the fit separately from bind.
    internal static void Prepare(int appearance,Model model)
    {
        if((prepared&(1<<appearance))!=0)return;
        scratch[0]=0;
        surfaces[appearance]=EyeSurface.All[appearance];
        ReadProfile(model,scratch);
        if(EyeRecord.Valid(scratch,model.NodeCount)&&scratch[5]==appearance){
            var b=new byte[EyeRecord.Length];
            Array.Copy(scratch,b,b.Length);
            profiles[appearance]=b;
            surfaces[appearance]=new EyeSurface((short)EyeRecord.I16(b,40),(sbyte)EyeRecord.I8(b[52]),
                (sbyte)EyeRecord.I8(b[53]),(sbyte)EyeRecord.I8(b[54]),
                EyeRecord.U16(b,30),EyeRecord.U16(b,32),b[34]);
        }
        prepared|=1<<appearance;
    }

    internal static void Register(int appearance,ModelInstance actor)
    {
        if((bound&(1<<appearance))!=0)return;
        Prepare(appearance,actor.Model);
        var surface=surfaces[appearance];
        if(surface.Node>=actor.Model.NodeCount||(surface.OtherPercent>0&&surface.Other>=actor.Model.NodeCount))return;
        actor.GetNodeTransform(surface.Node,matrix);
        bind[appearance].InverseBind(matrix);
        if(surface.OtherPercent>0){
            actor.GetNodeTransform(surface.Other,matrix);
            second[appearance].InverseBind(matrix);
        }
        bound|=1<<appearance;
    }

    // Detached authored variants are replaced between frames. Capture their
    // record and inverse bind from the new instance before any clip plays.
    internal static void Rebind(int appearance,ModelInstance actor)
    {
        prepared&=~(1<<appearance);bound&=~(1<<appearance);
        profiles[appearance]=null;
        Register(appearance,actor);
    }

    internal static void Draw(Renderer renderer,Transform pose,ModelInstance actor,int appearance,
                              float gaze,float opening,int tint,uint body=0)
    {
        if((bound&(1<<appearance))==0)return;
        var surface=surfaces[appearance];
        EyeJoint joint=default;
        float weight=surface.OtherPercent*.01f;
        actor.GetNodeTransform(surface.Node,matrix);
        joint.AddPose(matrix,bind[appearance],1-weight);
        if(surface.OtherPercent>0){
            actor.GetNodeTransform(surface.Other,matrix);
            joint.AddPose(matrix,second[appearance],weight);
        }
        eyes.BodyTint=body;
        eyes.Attach(surface,joint,tint);
        var b=profiles[appearance];
        if(b!=null)eyes.Fit(Fit(b,36),Fit(b,44),EyeRecord.I16(b,48));
        int look=Style(appearance);
        var iris=IrisColor.Palette[EyeCatalog.Styles[look].Swatch];
        eyes.Draw(renderer,pose,appearance,look,iris,gaze,0,opening);
    }
}
