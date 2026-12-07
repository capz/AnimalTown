namespace AnimalTown;

public static class VillagerCollision
{
    public const float ModelScale=1.8f,Height=ModelScale,RadiusScale=ModelScale*.5f;
    // Full node/skin-transformed bind-pose X extents, in appearance ID order.
    // The cooker verifies these against every full-detail runtime package.
    // The full rendered width is the cylinder's DIAMETER.
    private static readonly float[] widths={
        .56676245f,.45715696f,.6158981f,.7738185f,.7112822f,.7762961f,
        .87779975f,.8275141f,.8151962f,.8726915f,.8069831f,.79466164f,
        .81108797f,.82340956f,.85926765f,.7550174f,.93790793f,.7659279f,
        .74288726f,.73317426f,.76811194f,.7869829f
    };
    public static float ModelWidth(int appearance)
    {
        if(!VillagerAppearance.Valid(appearance))throw new ArgumentOutOfRangeException(nameof(appearance));
        return widths[appearance];
    }
    public static float Radius(GameState state,int actor)=>actor<0?BuildingWorld.Radius:ModelWidth(state.ActorAppearance(actor))*RadiusScale;
    public static float Separation(GameState state,int a,int b)=>Radius(state,a)+Radius(state,b);
    private static float Ground(GameState state,int space,float x,float z)=>space==0?TerrainElevation.At(state.Town,x,z):0;
    internal static bool Overlap(GameState state,int actor,int other,int space,float x,float z)
    {
        var p=BuildingWorld.Location(state,other);if(p.Space.Value!=space)return false;
        float radius=Separation(state,actor,other),dx=x-p.X,dz=z-p.Z;
        if(Math.Abs(dx)>=radius||Math.Abs(dz)>=radius||dx*dx+dz*dz>=radius*radius)return false;
        return Math.Abs(Ground(state,space,x,z)-Ground(state,space,p.X,p.Z))<Height;
    }
    // Sweep the moving cylinder's center against the sum of the two radii.
    // Clip to overlapping vertical intervals before finding the nearest XZ
    // point; circles touching exactly are allowed. No square roots or arrays.
    internal static bool Contact(GameState state,int actor,int other,int space,float ax,float az,float bx,float bz)
    {
        var p=BuildingWorld.Location(state,other);if(p.Space.Value!=space)return false;
        float radius=Separation(state,actor,other),r2=radius*radius;
        if(Math.Max(ax,bx)<=p.X-radius||Math.Min(ax,bx)>=p.X+radius||Math.Max(az,bz)<=p.Z-radius||Math.Min(az,bz)>=p.Z+radius)return false;
        float dx=bx-ax,dz=bz-az,ox=ax-p.X,oz=az-p.Z,length=dx*dx+dz*dz;
        float y=Ground(state,space,ax,az),dy=Ground(state,space,bx,bz)-y,otherY=Ground(state,space,p.X,p.Z);
        float lo=0,hi=1;
        if(dy==0){if(Math.Abs(y-otherY)>=Height)return false;}
        else{
            float first=(otherY-Height-y)/dy,last=(otherY+Height-y)/dy;
            if(first>last){float swap=first;first=last;last=swap;}
            lo=Math.Max(0,first);hi=Math.Min(1,last);if(lo>=hi)return false;
        }
        float dot=ox*dx+oz*dz;
        // Existing saves and newly enlarged bodies can overlap. Let movement
        // separate them, while rejecting travel deeper into/through a body.
        if(ox*ox+oz*oz<r2&&Math.Abs(y-otherY)<Height&&dot>=0&&length>0)return false;
        float t=length>0?Math.Max(lo,Math.Min(hi,-dot/length)):lo;
        float x=ox+dx*t,z=oz+dz*t;return x*x+z*z<r2;
    }
    public static bool CanMove(GameState state,int actor,int space,float ax,float az,float bx,float bz)
    {
        for(int other=0;other<BuildingWorld.Actors;other++)
            if(other!=actor&&(other==0||state.NpcPresent(other-1))&&Contact(state,actor,other,space,ax,az,bx,bz))return false;
        return true;
    }
}
