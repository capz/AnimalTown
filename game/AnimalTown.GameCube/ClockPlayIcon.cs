using System;
using Dolphin.Graphics;

internal enum ClockPlayStatus { Local, Online, Disconnected }

// The clock and recovery menu share the same 24-pixel glyphs. Build only the
// current glyph, outside frame submission, and tint it with the clock fade.
internal sealed class ClockPlayIcon : IDisposable
{
    internal const int Size=24;
    private Geometry2D? mesh;
    private ClockPlayStatus status;

    internal void Prepare(ClockPlayStatus next)
    {
        if(mesh!=null&&next==status)return;
        Dispose();
        status=next;
        var builder=new Geometry2DBuilder(next==ClockPlayStatus.Local?54:next==ClockPlayStatus.Online?246:60);
        if(next==ClockPlayStatus.Local){
            Stroke(builder,2,12,12,2);
            Stroke(builder,12,2,22,12);
            builder.AddRectangle(new RectF(5,9,2,12),Color32.White);
            builder.AddRectangle(new RectF(17,9,2,12),Color32.White);
            builder.AddRectangle(new RectF(7,19,3,2),Color32.White);
            builder.AddRectangle(new RectF(14,19,3,2),Color32.White);
            builder.AddRectangle(new RectF(9,13,2,8),Color32.White);
            builder.AddRectangle(new RectF(13,13,2,8),Color32.White);
            builder.AddRectangle(new RectF(9,13,6,2),Color32.White);
        }else if(next==ClockPlayStatus.Online){
            Ring(builder,10,20);
            Ring(builder,4.5f,16);
            builder.AddRectangle(new RectF(2,11,20,2),Color32.White);
        }else{
            // Unplugged cord, with the two exposed pins pointing up and right.
            Stroke(builder,12,7,16,3);
            Stroke(builder,17,12,21,8);
            Stroke(builder,10,5,19,14);
            Stroke(builder,10,5,6,9);
            builder.AddRectangle(new RectF(5,9,2,4),Color32.White);
            Stroke(builder,6,13,11,18);
            builder.AddRectangle(new RectF(11,17,4,2),Color32.White);
            Stroke(builder,15,18,19,14);
            Stroke(builder,8,16,5,19);
            builder.AddRectangle(new RectF(1,18,4,2),Color32.White);
        }
        mesh=builder.Build();
    }

    private static void Ring(Geometry2DBuilder builder,float radius,int steps)
    {
        var outer=new Vector2(12+radius+1,12);
        var inner=new Vector2(12+radius-1,12);
        for(int i=1;i<=steps;i++){
            float angle=i*2*(float)Math.PI/steps,x=(float)Math.Cos(angle),y=(float)Math.Sin(angle);
            var a=new Vector2(12+(radius+1)*x,12+11*y);
            var b=new Vector2(12+(radius-1)*x,12+9*y);
            builder.AddTriangle(outer,a,b,Color32.White);
            builder.AddTriangle(outer,b,inner,Color32.White);
            outer=a;inner=b;
        }
    }

    private static void Stroke(Geometry2DBuilder builder,float x,float y,float endX,float endY)
    {
        // Diagonal strokes have square caps so the roof joins at its peak.
        float dx=(endX>x?.8f:-.8f),dy=(endY>y?.8f:-.8f);
        var a=new Vector2(x-dx-dy,y-dy+dx);
        var b=new Vector2(x-dx+dy,y-dy-dx);
        var c=new Vector2(endX+dx+dy,endY+dy-dx);
        var d=new Vector2(endX+dx-dy,endY+dy+dx);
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
