using Dolphin.Graphics;

// Surface coefficients in thousandths of the normalized model height. U goes
// from the outer corner towards the nose, V down. Fitted to the cooked bind
// mesh in the eye patch, with clearance for the original lashes and LODs.
internal readonly struct EyeSurface
{
    internal readonly short Depth;
    internal readonly sbyte Inward,Down,Curve;
    internal readonly byte Node,Other,OtherPercent;

    private EyeSurface(short depth,sbyte inward,sbyte down,sbyte curve,byte node,byte other=0,byte percent=0)
    {
        Depth=depth; Inward=inward; Down=down; Curve=curve;
        Node=node; Other=other; OtherPercent=percent;
    }

    // Same order as EyeCatalog. The last three fields are joint indices and
    // the secondary joint's percentage of the skin weight near the eyes.
    internal static readonly EyeSurface[] All={
        new(202,25,14,-8,2),          // Fox
        new(169,24, 7,-2,8),          // Bunny
        new( 99,31,10,-5,2),          // Giraffe
        new(212,33,15,-6,2),          // Maine coon
        new(238,24,12,-18,2),         // Hamster
        new(135,38, 3,-8,19,18,38),   // Spaniel, Bone_022 and Bone_021
        new(216,19,-1,-20,1,14,39),   // Penguin
        new(186,23, 4,-30,0),         // White tiger
        new(151,35, 7,-25,1,0,24),    // Lion, neck and head
        new(178,36,15,-25,0),         // Robin
        new(160,41,11,-10,40,0,14),   // Raccoon, upper spine and head
        new(206,48,-9,-28,0,10,30),   // Pug officer
        new( 48,18, 5,-30,0),         // Crocodile
        new( 94,50,27,-20,0),         // Capybara
        new(158,29,19,-9,0,10,40),    // Panda
        new(166,53,17,-16,0,40,26),   // Pig
        new(245,45,13,-3,0),          // Axolotl, jaw
        new(149,34, 9,-16,0),         // Jacket fox
        new(215,19, 8,-8,0),          // Tiger, jaw
        new(148,46,15,-19,0),         // Chihuahua, jaw
        new(119,44,12,-1,0),          // Wolf, jaw
        new( 89,34, 5,-3,0)           // Horse, jaw
    };
}

// A rig keeps the same skeleton at every texture and geometry level.
// Capture its inverse bind once, before the first clip plays. Do not retain
// the instance, its model, or any of the streamer's native storage.
internal struct EyeJoint
{
    internal Vector3 X,Y,Z,Origin;

    internal void InverseBind(float[] m)
    {
        // The villager rigs have orthogonal axes with authored scale.
        X=InverseAxis(m,0);Y=InverseAxis(m,4);Z=InverseAxis(m,8);
        Origin=new Vector3(m[12],m[13],m[14]);
    }

    private static Vector3 InverseAxis(float[] m,int i)
    {
        float x=m[i],y=m[i+1],z=m[i+2];
        return new Vector3(x,y,z)*(1/(x*x+y*y+z*z));
    }

    private static Vector3 Axis(Vector3 a,Vector3 b,Vector3 c,float x,float y,float z)
        =>a*x+b*y+c*z;

    internal void AddPose(float[] m,EyeJoint bind,float weight)
    {
        var a=new Vector3(m[0],m[1],m[2])*weight;
        var b=new Vector3(m[4],m[5],m[6])*weight;
        var c=new Vector3(m[8],m[9],m[10])*weight;
        var x=Axis(a,b,c,bind.X.X,bind.Y.X,bind.Z.X);
        var y=Axis(a,b,c,bind.X.Y,bind.Y.Y,bind.Z.Y);
        var z=Axis(a,b,c,bind.X.Z,bind.Y.Z,bind.Z.Z);
        X+=x;Y+=y;Z+=z;
        Origin+=new Vector3(m[12],m[13],m[14])*weight-
            Axis(x,y,z,bind.Origin.X,bind.Origin.Y,bind.Origin.Z);
    }

    internal Vector3 Transform(float x,float y,float z)=>Origin+Axis(X,Y,Z,x,y,z);
}
