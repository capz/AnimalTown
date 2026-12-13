using System;
using Dolphin.Diagnostics;
using Dolphin.Graphics;
using Dolphin.Timing;

// A small, independent loading surface: just the title's moving dots and a
// hopping sprout. It is retired before gameplay needs its native memory.
internal sealed class LoadingScreen : IDisposable,Hypercube.GameCube.IFrameScene
{
    private static LoadingScreen? current;
    private static HelipadCruise? flight;
    private readonly Draw2D ui=new Draw2D(GraphicsDevice.Default,new Draw2DOptions{Width=640,Height=480,VertexCapacity=1024,SpriteCapacity=UiFont.BatchCapacity});
    private readonly TitleBackdrop background=new TitleBackdrop();
    private readonly bool performance=DebugOverlay.PerformanceVisible,text=DebugOverlay.TextVisible;
    private OnlineLinkPanel? link;
    internal static void Draw(string? error=null,UiFont? font=null,OnlineLinkPanel? panel=null)
    {
        if(flight!=null&&error==null){flight.Draw();return;}
        if(flight!=null)Finish();
        if(current==null)current=new LoadingScreen();
        current.link=panel;
        current.Frame(error,font);
    }
    internal static void Pulse()
    {
        if(!Dolphin.Threading.Tasks.Scheduler.IsApplicationThread)return;
        if(GraphicsDevice.Default.IsFrameActive)return;
        if(flight!=null)flight.Draw();else current?.Frame(null,null);
    }
    internal static void BeginFlight(int direction){Finish();flight=new HelipadCruise(direction);flight.Draw();}
    internal static bool FlightFinished()=>flight==null||flight.FinishWhenReady();
    internal static void Finish()
    {
        flight?.Dispose();flight=null;
        current?.Dispose();current=null;
    }
    private string? frameError;private UiFont? frameFont;private long frameNow;
    private void Frame(string? error,UiFont? font)
    {
        frameError=error;frameFont=font;frameNow=Clock.Timestamp;
        UiNoise.Prepare();background.Prepare();Hypercube.GameCube.FrameRenderer.Draw(GraphicsDevice.Default,TitleBackdrop.Color,this);FrameProfile.PollMemory();
    }
    public void SubmitFramePart()
    {
        DebugOverlay.PerformanceVisible=false;DebugOverlay.TextVisible=false;
        string? error=frameError;UiFont? font=frameFont;ui.Begin();background.Draw(ui);
        if(link!=null)link.Draw(ui);else Sprout(frameNow);
        if(error!=null&&font!=null){TitleArt.Panel(ui,90,182,460,116);font.Draw(ui,error,112,209,TitleArt.Ink,.9f);}
        FrameProfile.Draw(ui);
        ui.End();
    }
    private void Sprout(long now)
    {
        float phase=(float)(now%1200000)/1200000,hop=(float)Math.Sin(phase*3.1415927f);
        float x=576,y=410-8*hop;
        TitleArt.Ellipse(ui,x,427,14-3*hop,2,new Color32(49,72,62,65));
        for(int i=0;i<3;i++)TitleArt.Ellipse(ui,538+i*11,426,1.5f,1.5f,new Color32(53,105,84,(byte)(((now/200000+i)%3==0)?170:60)));
        TitleArt.Ellipse(ui,x,y,10,12,TitleArt.Ink);TitleArt.Ellipse(ui,x,y-1,8,10,new Color32(232,183,86));
        ui.FillRectangle(new RectF(x-1,y-23,2,13),TitleArt.Leaf);
        ui.FillTriangle(new Vector2(x,y-18),new Vector2(x-14,y-28),new Vector2(x-2,y-28),TitleArt.Leaf);
        ui.FillTriangle(new Vector2(x,y-19),new Vector2(x+3,y-31),new Vector2(x+14,y-28),TitleArt.Leaf);
        float eye=now%3200000>3000000?.35f:1.2f;
        TitleArt.Ellipse(ui,x-3,y-2,1.2f,eye,TitleArt.Ink);TitleArt.Ellipse(ui,x+3,y-2,1.2f,eye,TitleArt.Ink);
        ui.FillTriangle(new Vector2(x-2,y+3),new Vector2(x+2,y+3),new Vector2(x,y+5),TitleArt.Ink);
    }
    public void Dispose(){ui.Dispose();background.Dispose();DebugOverlay.PerformanceVisible=performance;DebugOverlay.TextVisible=text;}
}
