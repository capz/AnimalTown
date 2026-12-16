using System;
using Dolphin.Graphics;

// Fixed topology for both eyes. Each band is a sequence of vertical pairs,
// so the lid can clip the iris, pupil and catchlight without a mask texture.
internal sealed class SpanielEyes : IDisposable
{
    private const int Steps=20,Layers=6,Stride=2*(Steps+1),Bands=Layers*Stride;
    private const int ShapeCount=3;
    internal const int LookCount=2*ShapeCount;
    private readonly VertexPositionColor[] vertices=new VertexPositionColor[2*Bands+2];
    internal readonly DynamicMesh Mesh;
    private float lastX,lastY,lastOpen=-1;
    private int lastLook=-1;
    private uint lastColor;
    private static readonly Color32 Ink=new Color32(53,21,10);

    internal SpanielEyes()
    {
        var indices=new ushort[2*Layers*Steps*6+6];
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
        // A second lash shares its base with the lid. Fold the point back
        // onto its base for the plain looks, keeping one fixed index buffer.
        for(int eye=0;eye<2;eye++){
            int lid=eye*Bands+5*Stride;
            indices[at++]=(ushort)(lid+(eye==0?5:11));
            indices[at++]=(ushort)(2*Bands+eye);
            indices[at++]=(ushort)(lid+(eye==0?11:5));
        }
        Mesh=DynamicMesh.Create(vertices,indices);
    }

    public void Dispose()=>Mesh.Dispose();

    internal void Set(float x,float y,float open,int look,Color32 iris)
    {
        if(x==lastX&&y==lastY&&open==lastOpen&&look==lastLook&&iris.Packed==lastColor)return;
        var shade=new Color32((byte)(iris.R/4),(byte)(iris.G/4),(byte)(iris.B/4));
        Eye(0,1,x,y,open,look,shade,iris);
        Eye(1,-1,-x,y,open,look,shade,iris);
        Mesh.SetVertices(vertices);
        lastX=x;lastY=y;lastOpen=open;lastLook=look;lastColor=iris.Packed;
    }

    private void Eye(int eye,int side,float x,float y,float open,int look,Color32 shade,Color32 iris)
    {
        int offset=eye*Bands,shape=look%ShapeCount;
        bool oval=shape==0,almond=shape==2,lashed=look>=ShapeCount;
        float width=oval?28:almond?37:36;
        float lower=oval?42:almond?28:35;
        float upper=almond?(lashed?23:14):lower+(lashed?2:0);
        float tilt=almond?10:lashed?4:1;
        float rx=oval?19:almond?21:28,ry=oval?37:almond?28:33;
        float glint=oval?6:8,glintY=oval?17:almond?8:15;
        float cx=3+12*x,cy=(almond?0:-1)-11*y;
        for(int i=0;i<=Steps;i++){
            int at=offset+2*i;
            float u=(i-Steps/2)*(2f/Steps);
            // A rounded patch covers all painted eye and lash texels even
            // when the lids meet. Keep the brow and pale muzzle exposed.
            float extent=(float)Math.Sqrt(Math.Max(0,1-u*u*u*u));
            Band(at,side,39*u,-54*extent,(52-10*Math.Max(0,u))*extent,new Color32(242,141,44),new Color32(241,137,38));

            float dx=width*u,arc=(float)Math.Sqrt(Math.Max(0,1-u*u));
            float closed=9-14*u*u;
            float top=closed+open*(tilt*u-upper*arc-closed);
            float bottom=closed+open*(tilt*u+lower*arc-closed);
            Band(at+Stride,side,dx,top,bottom,new Color32(255,251,244),new Color32(255,243,229));
            Oval(at+2*Stride,side,dx,top,bottom,cx,cy,rx,ry,shade,iris);
            Oval(at+3*Stride,side,dx,top,bottom,cx,cy-4,rx*.59f,ry*.59f,new Color32(32,22,26),new Color32(32,22,26));
            Oval(at+4*Stride,side,dx,top,bottom,cx+5,cy-glintY,glint,glint,Color32.White,Color32.White);

            bool tip=lashed&&i==0;
            float lift=tip?10+open*(oval?18:almond?5:15):0;
            Band(at+5*Stride,side,dx-(tip?10:0),top-(lashed?6:3)-lift,top+(lashed?3:2)-lift*.93f,Ink,Ink);
            if(i==2)vertices[2*Bands+eye]=lashed
                ?new VertexPositionColor(OnFace(side,dx-11,top-10-8*open),Ink)
                :vertices[at+5*Stride+1];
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
