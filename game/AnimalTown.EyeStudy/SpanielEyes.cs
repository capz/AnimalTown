using System;
using Dolphin.Graphics;

// Fixed topology for both eyes. Each band is a sequence of vertical pairs,
// so the lid can clip the iris, pupil and catchlight without a mask texture.
internal sealed class SpanielEyes : IDisposable
{
    private const int Steps=20,Layers=6,Stride=2*(Steps+1);
    private readonly VertexPositionColor[] vertices=new VertexPositionColor[2*Layers*Stride];
    internal readonly DynamicMesh Mesh;
    private float lastX,lastY,lastOpen=-1;
    private static readonly Color32 Ink=new Color32(53,21,10);

    internal SpanielEyes()
    {
        var indices=new ushort[2*Layers*Steps*6];
        int at=0;
        for(int layer=0;layer<2*Layers;layer++){
            // Local +X points toward the muzzle. Reverse the mirrored winding.
            int step=layer<Layers?2:-2;
            int first=layer*Stride+(step<0?Steps*2:0);
            for(int i=0;i<Steps;i++){
                int a=first+i*step,b=a+step;
                indices[at++]=(ushort)a;indices[at++]=(ushort)b;indices[at++]=(ushort)(a+1);
                indices[at++]=(ushort)(a+1);indices[at++]=(ushort)b;indices[at++]=(ushort)(b+1);
            }
        }
        Mesh=DynamicMesh.Create(vertices,indices);
    }

    public void Dispose()=>Mesh.Dispose();

    internal void Set(float x,float y,float open)
    {
        if(x==lastX&&y==lastY&&open==lastOpen)return;
        Eye(0,1,x,y,open);
        Eye(Layers*Stride,-1,-x,y,open);
        Mesh.SetVertices(vertices);
        lastX=x;lastY=y;lastOpen=open;
    }

    private void Eye(int offset,int side,float x,float y,float open)
    {
        float cx=3+12*x,cy=-11*y;
        for(int i=0;i<=Steps;i++){
            int at=offset+2*i;
            float u=(i-Steps/2)*(2f/Steps);
            // A rounded patch covers all painted eye and lash texels even
            // when the lids meet. Keep the brow and pale muzzle exposed.
            float extent=(float)Math.Sqrt(Math.Max(0,1-u*u*u*u));
            Band(at,side,39*u,-54*extent,(52-10*Math.Max(0,u))*extent,new Color32(242,141,44),new Color32(241,137,38));

            float dx=30*u,arc=(float)Math.Sqrt(Math.Max(0,1-u*u));
            float closed=9-14*u*u;
            float top=closed+open*(-39*arc-closed);
            float bottom=closed+open*(41*arc-closed);
            Band(at+Stride,side,dx,top,bottom,new Color32(255,251,244),new Color32(255,243,229));
            Oval(at+2*Stride,side,dx,top,bottom,cx,cy,23,37,new Color32(57,21,9),new Color32(137,63,18));
            Oval(at+3*Stride,side,dx,top,bottom,cx,cy-3,14,22,new Color32(34,12,6),new Color32(55,20,7));
            Oval(at+4*Stride,side,dx,top,bottom,cx+7,cy-17,8,8,Color32.White,Color32.White);

            float lift=i==0?11+19*open:0;
            Band(at+5*Stride,side,dx-(i==0?5:0),top-5-lift,top+3-lift*.91f,Ink,Ink);
        }
    }

    private void Oval(int at,int side,float x,float top,float bottom,float cx,float cy,float rx,float ry,Color32 dark,Color32 light)
    {
        float u=(x-cx)/rx;
        float half=ry*(float)Math.Sqrt(Math.Max(0,1-u*u));
        float a=Math.Min(bottom,Math.Max(top,cy-half));
        float b=Math.Min(bottom,Math.Max(top,cy+half));
        Band(at,side,x,a,b,dark,light);
    }

    private void Band(int at,int side,float x,float top,float bottom,Color32 a,Color32 b)
    {
        vertices[at]=new VertexPositionColor(OnFace(side,x,top),a);
        vertices[at+1]=new VertexPositionColor(OnFace(side,x,bottom),b);
    }

    // Bind-pose landmarks measured on the normalized spaniel (735 units
    // from feet to crown). Approximate the cheek slope and rise at the snout.
    private static Vector3 OnFace(int side,float x,float y)
    {
        float z=136+1.12f*x+.12f*y+2.6f*Math.Max(0,x+y-33);
        return new Vector3(side*(x-71)/735,.73f+(38-y)/735,z*.001f);
    }
}
