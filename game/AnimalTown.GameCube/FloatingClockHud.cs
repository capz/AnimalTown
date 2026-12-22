using System;
using AnimalTown;
using Dolphin.Graphics;

// Uses the already resident IPL font. Only a small outlined badge is retained;
// the previous filled clock panel and its blank right-hand space are gone.
internal sealed class FloatingClockHud : IDisposable
{
    private const float Left=32,Bottom=430,TimeScale=1.8f,DateScale=.82f,Gap=7;
    private static readonly Color32 Shadow=new Color32(18,35,27,150);
    private readonly UiFont font;
    private readonly ClockPlayIcon playIcon=new ClockPlayIcon();
    private Geometry2D? badge;
    private string time="",date="",day="";
    private RectF timeBounds,dateBounds,dayBounds,locationBounds;
    private string? location;
    private float width,rowHeight,badgeWidth,badgeX,rowY,ruleY,timeY,dateY;
    internal FloatingClockHud(UiFont font){this.font=font;}
    internal void Trim(){playIcon.Dispose();badge?.Dispose();badge=null;day="";}
    public void Dispose()=>Trim();
    internal void Prepare(TownClock clock,ClockPlayStatus status,bool keyboard,string? buildingName)
    {
        bool dateChanged=date!=clock.MonthDay||day!=clock.Weekday;
        if(dateChanged){
            date=clock.MonthDay;day=clock.Weekday;
            dateBounds=font.GlyphBounds(date,DateScale);dayBounds=font.GlyphBounds(day,DateScale);
            float height=Math.Max(dateBounds.Height,dayBounds.Height)+6;
            rowY=Bottom-height;
            dateY=rowY+(height-dateBounds.Height)*.5f-dateBounds.Y;
        }
        // Keep the date's baseline indoors without preparing a clock icon or weekday badge.
        if(buildingName!=null){
            if(location!=buildingName){
                location=buildingName;
                locationBounds=font.GlyphBounds(buildingName,DateScale);
            }
            return;
        }
        int oldWidth=playIcon.Width;
        playIcon.Prepare(status,keyboard);
        if(location==null&&!dateChanged&&oldWidth==playIcon.Width&&time==clock.Time)return;
        location=null;
        time=clock.Time;
        timeBounds=font.GlyphBounds(time,TimeScale);
        float nextHeight=Bottom-rowY,nextWidth=dayBounds.Width+12;
        if(badge==null||rowHeight!=nextHeight||badgeWidth!=nextWidth){
            var builder=new Geometry2DBuilder(216);
            Outline(builder,nextWidth,nextHeight,1,1,Shadow);
            Outline(builder,nextWidth,nextHeight,0,0,Color32.White);
            var replacement=builder.Build();badge?.Dispose();badge=replacement;
            rowHeight=nextHeight;badgeWidth=nextWidth;
        }
        badgeX=Left+dateBounds.Width+Gap;
        width=Math.Max(timeBounds.Width+ClockPlayIcon.Gap+playIcon.Width,dateBounds.Width+Gap+badgeWidth);
        ruleY=rowY-6;timeY=ruleY-5-timeBounds.Height;
    }
    private static void Outline(Geometry2DBuilder b,float width,float height,float x,float y,Color32 color)
    {
        const float thickness=1.25f;
        float r=height*.5f,inner=r-thickness;
        b.AddRectangle(new RectF(x+r,y,width-height,thickness),color);
        b.AddRectangle(new RectF(x+r,y+height-thickness,width-height,thickness),color);
        for(int side=0;side<2;side++)for(int i=0;i<8;i++){
            float a=(side==0?.5f:-.5f)*(float)Math.PI+i*(float)Math.PI/8,c=a+(float)Math.PI/8;
            float cx=x+(side==0?r:width-r),cy=y+r;
            var outerA=new Vector2(cx+r*(float)Math.Cos(a),cy+r*(float)Math.Sin(a));
            var outerB=new Vector2(cx+r*(float)Math.Cos(c),cy+r*(float)Math.Sin(c));
            var innerA=new Vector2(cx+inner*(float)Math.Cos(a),cy+inner*(float)Math.Sin(a));
            var innerB=new Vector2(cx+inner*(float)Math.Cos(c),cy+inner*(float)Math.Sin(c));
            b.AddTriangle(outerA,outerB,innerB,color);b.AddTriangle(outerA,innerB,innerA,color);
        }
    }
    private void Label(Draw2D ui,string text,float x,float y,float scale,Color32 white,Color32 shadow,float weight=.25f)
    {
        font.Draw(ui,text,x+1,y+1,shadow,scale);
        font.Draw(ui,text,x+weight,y,white,scale);
        font.Draw(ui,text,x,y,white,scale);
    }

    internal void Draw(Draw2D ui,byte opacity)
    {
        var white=new Color32(255,255,255,opacity);
        var shadow=Shadow;
        shadow.A=(byte)(shadow.A*opacity/255);
        if(location!=null){
            Label(ui,location,Left-locationBounds.X,dateY,DateScale,white,shadow);
            return;
        }
        Label(ui,time,Left-timeBounds.X,timeY-timeBounds.Y,TimeScale,white,shadow,.6f);
        playIcon.Draw(ui,Left+timeBounds.Width+ClockPlayIcon.Gap,timeY+(timeBounds.Height-ClockPlayIcon.Size)*.5f,opacity,shadow);
        ui.FillRectangle(new RectF(Left+1,ruleY+1,width,1.5f),shadow);
        ui.FillRectangle(new RectF(Left,ruleY,width,1.5f),white);
        Label(ui,date,Left-dateBounds.X,dateY,DateScale,white,shadow);
        if(badge!=null)ui.DrawGeometry(badge,new Vector2(badgeX,rowY),white);
        Label(ui,day,badgeX+6-dayBounds.X,rowY+(rowHeight-dayBounds.Height)*.5f-dayBounds.Y,DateScale,white,shadow);
    }
}
