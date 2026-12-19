using System;
using Dolphin.Graphics;

internal enum ClockPlayStatus { Local, Online, Disconnected }

// The clock and recovery menu share the same compact glyphs. Build only the
// current glyph, outside frame submission, and tint it with the clock fade.
internal sealed class ClockPlayIcon : IDisposable
{
    internal const int Size=16,Gap=3;
    private const float Scale=Size/24f;
    private bool keyboard;
    internal int Width=>keyboard?Size+Gap+20:Size;
    private Geometry2D? mesh;
    private ClockPlayStatus status;

    internal void Prepare(ClockPlayStatus next,bool connected=false)
    {
        if(mesh!=null&&next==status&&connected==keyboard)return;
        Dispose();
        status=next;keyboard=connected;
        var builder=new Geometry2DBuilder((next==ClockPlayStatus.Local?54:next==ClockPlayStatus.Online?246:60)+(connected?90:0));
        if(next==ClockPlayStatus.Local){
            Stroke(builder,2,12,12,2);
            Stroke(builder,12,2,22,12);
            Box(builder,5,9,2,12);
            Box(builder,17,9,2,12);
            Box(builder,7,19,3,2);
            Box(builder,14,19,3,2);
            Box(builder,9,13,2,8);
            Box(builder,13,13,2,8);
            Box(builder,9,13,6,2);
        }else if(next==ClockPlayStatus.Online){
            Ring(builder,10,20);
            Ring(builder,4.5f,16);
            Box(builder,2,11,20,2);
        }else{
            // Unplugged cord, with the two exposed pins pointing up and right.
            Stroke(builder,12,7,16,3);
            Stroke(builder,17,12,21,8);
            Stroke(builder,10,5,19,14);
            Stroke(builder,10,5,6,9);
            Box(builder,5,9,2,4);
            Stroke(builder,6,13,11,18);
            Box(builder,11,17,4,2);
            Stroke(builder,15,18,19,14);
            Stroke(builder,8,16,5,19);
            Box(builder,1,18,4,2);
        }
        if(connected){
            float x=Size+Gap;
            builder.AddRectangle(new RectF(x,2,20,1.5f),Color32.White);
            builder.AddRectangle(new RectF(x,12.5f,20,1.5f),Color32.White);
            builder.AddRectangle(new RectF(x,3,1.5f,10),Color32.White);
            builder.AddRectangle(new RectF(x+18.5f,3,1.5f,10),Color32.White);
            for(int row=0;row<2;row++)for(int col=0;col<5;col++)
                builder.AddRectangle(new RectF(x+3+3*col,5+2.5f*row,1.8f,1.5f),Color32.White);
            builder.AddRectangle(new RectF(x+5,10,10,1.5f),Color32.White);
        }
        mesh=builder.Build();
    }

    // Keep the original glyph coordinates and scale only during tessellation.
    private static void Box(Geometry2DBuilder builder,float x,float y,float w,float h)
        =>builder.AddRectangle(new RectF(x*Scale,y*Scale,w*Scale,h*Scale),Color32.White);
    private static Vector2 Point(float x,float y)=>new Vector2(x*Scale,y*Scale);

    private static void Ring(Geometry2DBuilder builder,float radius,int steps)
    {
        var outer=Point(12+radius+1,12);
        var inner=Point(12+radius-1,12);
        for(int i=1;i<=steps;i++){
            float angle=i*2*(float)Math.PI/steps,x=(float)Math.Cos(angle),y=(float)Math.Sin(angle);
            var a=Point(12+(radius+1)*x,12+11*y);
            var b=Point(12+(radius-1)*x,12+9*y);
            builder.AddTriangle(outer,a,b,Color32.White);
            builder.AddTriangle(outer,b,inner,Color32.White);
            outer=a;inner=b;
        }
    }

    private static void Stroke(Geometry2DBuilder builder,float x,float y,float endX,float endY)
    {
        // Diagonal strokes have square caps so the roof joins at its peak.
        float dx=(endX>x?.8f:-.8f),dy=(endY>y?.8f:-.8f);
        var a=Point(x-dx-dy,y-dy+dx);
        var b=Point(x-dx+dy,y-dy-dx);
        var c=Point(endX+dx+dy,endY+dy-dx);
        var d=Point(endX+dx-dy,endY+dy+dx);
        builder.AddTriangle(a,b,c,Color32.White);
        builder.AddTriangle(a,c,d,Color32.White);
    }

    internal void Draw(Draw2D ui,float x,float y,byte opacity,Color32 shadow)
    {
        if(mesh==null)return;
        ui.DrawGeometry(mesh,new Vector2(x+1,y+1),shadow);
        var color=new Color32(255,255,255,opacity);
        ui.DrawGeometry(mesh,new Vector2(x,y),color);
    }

    public void Dispose(){mesh?.Dispose();mesh=null;}
}
