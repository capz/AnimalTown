namespace AnimalTown;

public enum CliffCullResult { Visible, Bounds, Facing }

// The ordinary outdoor camera and rigid scroll of meshes baked at reference Z=0.
// A default value is disabled: unsupported camera/diagnostic paths keep all geometry.
public readonly struct CliffVisibility
{
    private const float Guard=.05f;
    internal readonly bool Enabled;
    internal readonly float EyeX,EyeY,EyeZ;
    private readonly float focusX,focusZ,focusHeight,sin,cos,shiftY,shiftZ;
    public CliffVisibility(float focusX,float focusZ,float focusHeight)
    {
        this.focusX=focusX;this.focusZ=focusZ;this.focusHeight=focusHeight;
        Enabled=KnownCoordinate(focusX)&&KnownCoordinate(focusZ)&&KnownCoordinate(focusHeight);
        if(!Enabled){sin=0;cos=1;shiftY=shiftZ=EyeX=EyeY=EyeZ=0;return;}
        var scroll=CylinderWorld.Scroll(0,focusZ);
        // Match the renderer's X quaternion (the actual body is rigid, not
        // a second bend at the current camera position).
        sin=scroll.Sin;cos=scroll.Cos;shiftY=scroll.Y;shiftZ=scroll.Z;
        EyeX=focusX;
        float y=CylinderWorld.CameraHeight+focusHeight-shiftY,z=focusZ+CylinderWorld.CameraBack-shiftZ;
        EyeY=cos*y+sin*z;EyeZ=-sin*y+cos*z;
    }
    // Far beyond the supported town dimensions. Reject invalid finite input
    // as well, rather than overflowing centre/extents or precision guards.
    internal static bool KnownCoordinate(float value)=>float.IsFinite(value)&&Math.Abs(value)<=4096;
    internal bool InFrustum(float x0,float y0,float z0,float x1,float y1,float z1,out bool mayFaceReject)
    {
        // Transform the centre and absolute extents: this is the enclosing
        // world AABB of all eight corners, including cylinder-interpolated Y/Z.
        float y=(y0+y1)*.5f,z=(z0+z1)*.5f;
        float ey=(y1-y0)*.5f,ez=(z1-z0)*.5f;
        float wy=cos*y-sin*z+shiftY,wz=sin*y+cos*z+shiftZ;
        float hy=Math.Abs(cos)*ey+Math.Abs(sin)*ez+Guard,hz=Math.Abs(sin)*ey+Math.Abs(cos)*ez+Guard;
        // Don't use directional culling on boxes intersecting the near plane.
        float depth=(wy-CylinderWorld.CameraHeight-focusHeight)*RenderView.ForwardY+
            (wz-focusZ-CylinderWorld.CameraBack)*RenderView.ForwardZ;
        mayFaceReject=depth-Math.Abs(RenderView.ForwardY)*hy-Math.Abs(RenderView.ForwardZ)*hz>CylinderWorld.Near+Guard;
        return RenderView.Box(x0-Guard,wy-hy,wz-hz,x1+Guard,wy+hy,wz+hz,focusX,focusZ,focusHeight);
    }
}

// Baked with the immutable mesh. A normal-component interval plus the maximum
// plane offset bounds every triangle's facing score without a per-frame scan.
public struct CliffBatchBounds
{
    private bool has,invalidBounds,invalidFacing,hasPlane;
    private float x0,y0,z0,x1,y1,z1;
    private float ox,oy,oz,nx0,ny0,nz0,nx1,ny1,nz1,dmax;
    private void Include(float x,float y,float z)
    {
        if(!CliffVisibility.KnownCoordinate(x)||!CliffVisibility.KnownCoordinate(y)||!CliffVisibility.KnownCoordinate(z)){invalidBounds=true;return;}
        if(!has){has=true;x0=x1=ox=x;y0=y1=oy=y;z0=z1=oz=z;return;}
        x0=Math.Min(x0,x);y0=Math.Min(y0,y);z0=Math.Min(z0,z);
        x1=Math.Max(x1,x);y1=Math.Max(y1,y);z1=Math.Max(z1,z);
    }
    public void Add(float ax,float ay,float az,float bx,float by,float bz,float cx,float cy,float cz)
    {
        Include(ax,ay,az);Include(bx,by,bz);Include(cx,cy,cz);
        if(invalidBounds||invalidFacing)return;
        float ux=bx-ax,uy=by-ay,uz=bz-az,vx=cx-ax,vy=cy-ay,vz=cz-az;
        // Existing GX geometry is clockwise in world space (the ground quad's
        // geometric cross points down); the outward plane is the NEGATED cross.
        float nx=uz*vy-uy*vz,ny=ux*vz-uz*vx,nz=uy*vx-ux*vy;
        float length2=nx*nx+ny*ny+nz*nz;
        if(!float.IsFinite(length2)||length2<=1e-12f){invalidFacing=true;return;}
        float scale=1/(float)Math.Sqrt(length2);nx*=scale;ny*=scale;nz*=scale;
        float d=-((ax-ox)*nx+(ay-oy)*ny+(az-oz)*nz);
        if(!float.IsFinite(d)){invalidFacing=true;return;}
        if(!hasPlane){hasPlane=true;nx0=nx1=nx;ny0=ny1=ny;nz0=nz1=nz;dmax=d;return;}
        nx0=Math.Min(nx0,nx);ny0=Math.Min(ny0,ny);nz0=Math.Min(nz0,nz);
        nx1=Math.Max(nx1,nx);ny1=Math.Max(ny1,ny);nz1=Math.Max(nz1,nz);dmax=Math.Max(dmax,d);
    }
    public CliffCullResult Cull(CliffVisibility view)
    {
        if(!view.Enabled||!has||invalidBounds)return CliffCullResult.Visible;
        if(!view.InFrustum(x0,y0,z0,x1,y1,z1,out bool mayFaceReject))return CliffCullResult.Bounds;
        if(!mayFaceReject||invalidFacing||!hasPlane)return CliffCullResult.Visible;
        float sx=view.EyeX-ox,sy=view.EyeY-oy,sz=view.EyeZ-oz;
        float upper=dmax+(sx>=0?nx1:nx0)*sx+(sy>=0?ny1:ny0)*sy+(sz>=0?nz1:nz0)*sz;
        // Retain grazing angles and allow for floating-point transform/plane
        // rounding. Large coordinates expand, never reduce, this guard.
        float guard=.05f+.0001f*(Math.Abs(sx)+Math.Abs(sy)+Math.Abs(sz));
        return upper<-guard?CliffCullResult.Facing:CliffCullResult.Visible;
    }
}


// Native ground-shadow projection is selected once per mesh draw. Splitting
// an ordered cap/lip batch is safe only when both anchor centroids identify
// the same 8m outdoor page (with a conservative seam rounding guard).
public static class CliffLipSplit
{
    private static bool SameAxis(float a,float b)
    {
        float pa=(float)Math.Floor(a/8),pb=(float)Math.Floor(b/8);
        return pa==pb&&a-pa*8>.001f&&(pa+1)*8-a>.001f&&b-pb*8>.001f&&(pb+1)*8-b>.001f;
    }
    public static bool SameShadowPage(float capX,float capZ,float lipX,float lipZ)
        =>SameAxis(capX,lipX)&&SameAxis(capZ,lipZ);
}
