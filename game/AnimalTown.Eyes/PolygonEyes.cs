using Dolphin.Graphics;

// DrawPrimitives copies each submission synchronously. A single scratch array
// serves both eyes on every face, including when a frame is drawn in parts.
internal sealed class PolygonEyes
{
    internal const int Capacity=64*3;
    internal readonly VertexPositionColor[] Vertices=new VertexPositionColor[Capacity];
    private static readonly Color32 Ink=new(53,24,17);
    private int count,side;
    private Face face;
    private EyeStyle style;
    private float width,height,open;
    private VertexPositionColor previousTop,previousBottom;

    internal void Draw(Renderer renderer,Transform pose,int host,int look,Color32 iris,float x,float y,float opening)
    {
        for(int mirror=1;mirror>=-1;mirror-=2){
            int n=Build(host,look,mirror,iris,x,y,opening);
            renderer.DrawPrimitives(Vertices,0,n,PrimitiveType.Triangles,pose);
        }
    }

    internal int Build(int host,int look,int mirror,Color32 iris,float x,float y,float opening)
    {
        count=0;
        side=mirror;
        face=customFit?(side>0?left:right):EyeCatalog.Faces[host];
        style=EyeCatalog.Styles[look];
        open=opening;
        width=face.Size*style.Width*.01f;
        height=face.Size*style.Height*.01f;
        Cover(host);
        if(open>0){
            Oval(1,0,0,width,height,new Color32(255,251,244),new Color32(255,242,224));
            float rx=width*style.IrisX*.01f,ry=height*style.IrisY*.01f;
            float cx=width*(style.Inset*.01f+.29f*side*x);
            float cy=-height*(style.Rise*.01f+.24f*y);
            var shade=new Color32((byte)(iris.R/4),(byte)(iris.G/4),(byte)(iris.B/4));
            Oval(2,cx,cy,rx,ry,shade,iris);
            var dark=new Color32(32,22,26);
            float ratio=style.Pupil*.01f;
            Oval(3,cx,cy-ry*.08f,rx*ratio,ry*ratio,dark,dark);
            float r=Math.Min(rx,ry)*style.Shine*.01f;
            if(style.Glints>0)Oval(4,cx+rx*.27f,cy-ry*.42f,r,r,Color32.White,Color32.White,3);
            if(style.Glints>1)Oval(4,cx-rx*.38f,cy+ry*.29f,r*.54f,r*.54f,Color32.White,Color32.White,2);
        }
        Lid();
        return count;
    }

    private static Color32 RGB(uint color)=>new((byte)(color>>16),(byte)(color>>8),(byte)color);

    private void Cover(int host)
    {
        var a=RGB(face.Top);
        var b=RGB(face.Bottom);
        // The officer has rectangular painted lids. Follow the top edge of
        // the raised muzzle on the inner half instead of covering his nose.
        if(host==EyeCatalog.PugOfficer){
            float w=face.PatchWidth/96f,h=face.PatchHeight/68f;
            Patch(0,-98*w, -4*h, -4*h,a,b);
            Patch(1,-77*w,-53*h, 65*h,a,b);
            Patch(2,-36*w,-66*h, 88*h,a,b);
            Patch(3, 10*w,-70*h, 53*h,a,b);
            Patch(4, 78*w,-68*h, 11*h,a,b);
            Patch(5,102*w,-59*h, -1*h,a,b);
            Patch(6,110*w,-18*h,-18*h,a,b);
            return;
        }
        for(int i=0;i<=6;i++){
            float u=Knot(i);
            float arc=(float)Math.Sqrt(Math.Max(0,1-u*u*u*u));
            // Some models have separate lash geometry at the outer corner.
            float outer=Math.Max(0,-u)*face.Outer;
            float dx=face.PatchWidth*u-outer;
            float center=-.35f*outer;
            float dy=face.PatchHeight*arc;
            Patch(i,dx,center-dy,center+dy,a,b);
        }
    }

    private void Patch(int i,float x,float top,float bottom,Color32 a,Color32 b)
        =>Column(i,6,Point(x,top,0,a),Point(x,bottom,0,b));

    // Six intervals sample a half circle every 30 degrees. Interpolate the
    // polygon edges when clipping an independently offset pupil or glint.
    private static float Knot(int i)=>i switch {
        0=>-1,1=>-.8660254f,2=>-.5f,3=>0,4=>.5f,5=>.8660254f,_=>1
    };

    private static float Arc(float u)
    {
        float a=Math.Abs(u);
        if(a<=.5f)return 1-.2679492f*a;
        if(a<=.8660254f)return 1.3660254f-a;
        return Math.Max(0,(1-a)*3.732051f);
    }

    private float Baseline(float u)
    {
        float shut=face.Size*style.Bend*.01f*(.65f-u*u);
        return shut*(1-open)+open*height*style.Tilt*.01f*u;
    }

    private void Oval(int layer,float cx,float cy,float rx,float ry,Color32 a,Color32 b,int steps=6)
    {
        for(int i=0;i<=steps;i++){
            float t=Knot(i*6/steps);
            float dx=Math.Clamp(cx+rx*t,-width,width);
            float u=dx/width;
            float mid=Baseline(u),arc=height*open*Arc(u);
            float top=mid-style.Upper*.01f*arc,bottom=mid+arc;
            if(layer!=1){
                float extent=ry*Arc(t);
                float low=Math.Clamp(cy+extent,top,bottom);
                top=Math.Clamp(cy-extent,top,bottom);
                bottom=low;
            }
            Column(i,steps,Point(dx,top,layer,a),Point(dx,bottom,layer,b));
        }
    }

    private float Roof(float u)=>Baseline(u)-height*style.Upper*.01f*open*Arc(u);

    private void Lid()
    {
        float weight=face.Size*Math.Max(style.Lid,13f*(1-open))*.01f;
        for(int i=0;i<=6;i++){
            float u=Knot(i),dx=width*u,y=Roof(u);
            Column(i,0,Point(dx,y-weight*.70f,5,Ink),Point(dx,y+weight*.30f,5,Ink));
        }
        for(int i=0;i<style.Lashes;i++){
            float u=-.98f+i*.12f,v=u+.16f;
            float lift=face.Size*(.09f+.23f*open);
            Triangle(Point(width*u,Roof(u)+weight*.12f,5,Ink),
                     Point(width*u-lift*.75f,Roof(u)-lift,5,Ink),
                     Point(width*v,Roof(v),5,Ink));
        }
    }

    private EyeSurface surface;
    private EyeJoint joint;
    internal uint BodyTint;
    private static byte Mix(byte source,byte target,int amount)=>(byte)((source*(255-amount)+target*amount+127)/255);
    private int tint;
    private bool customFit;
    private Face left,right;
    private int rightDepth;

    internal void Fit(Face first,Face second,int depth)
    {
        left=first;right=second;rightDepth=depth;customFit=true;
    }

    internal void Attach(EyeSurface fit,EyeJoint head,int light)
    {
        surface=fit;
        customFit=false;
        joint=head;
        tint=light;
    }

    private VertexPositionColor Point(float x,float y,int layer,Color32 color)
    {
        float px=side*(x-face.X)*.001f,py=(face.Y-y)*.001f;
        // The standalone study uses a flat, orthographic comparison plane.
        if(!customFit&&surface.Depth==0)return new VertexPositionColor(new Vector3(px,py,.42f+.001f*layer),color);
        float u=x/face.PatchWidth,v=y/face.PatchHeight;
        float z=(customFit&&side<0?rightDepth:surface.Depth)+(surface.Inward+surface.Curve*u)*u+surface.Down*v;
        // Give each depth-writing strip enough separation for the difference
        // between its chords and those of the curved strip underneath it.
        var position=joint.Transform(px,py,(z+layer*2.5f)*.001f);
        if(tint!=0xffffff)color=new Color32((byte)(color.R*(tint>>16)/255),
            (byte)(color.G*(tint>>8&255)/255),(byte)(color.B*(tint&255)/255),color.A);
        // Layer zero covers baked-in eyes with fur. The actual eye geometry
        // above that layer receives environmental lighting only.
        if(layer==0&&BodyTint!=0){
            int a=(byte)BodyTint;
            color=new Color32(Mix(color.R,(byte)(BodyTint>>24),a),Mix(color.G,(byte)(BodyTint>>16),a),
                Mix(color.B,(byte)(BodyTint>>8),a),color.A);
        }
        return new VertexPositionColor(position,color);
    }

    // Skip the zero-area triangles at both ends of a closed strip. The lid
    // has a finite thickness at both ends and passes zero for its end index.
    private void Column(int i,int end,VertexPositionColor top,VertexPositionColor bottom)
    {
        if(i>0){
            if(i!=1||end==0)Triangle(previousTop,top,previousBottom);
            if(i!=end)Triangle(previousBottom,top,bottom);
        }
        previousTop=top;
        previousBottom=bottom;
    }

    private void Triangle(VertexPositionColor a,VertexPositionColor b,VertexPositionColor c)
    {
        Vertices[count++]=a;
        Vertices[count++]=side>0?b:c;
        Vertices[count++]=side>0?c:b;
    }
}
