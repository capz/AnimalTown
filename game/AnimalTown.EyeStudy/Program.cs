using Dolphin.Diagnostics;
using Dolphin.Graphics;
using Dolphin.Input;
using Dolphin.Timing;

// Standalone Dolphin experiment. No disc, memory card or town session.
internal static class Program
{
    private static int Main()
    {
        DebugOverlay.TextVisible=false;
        DebugOverlay.PerformanceVisible=false;
        var device=GraphicsDevice.Default;
        var renderer=new Renderer(device);
        var pose=new Transform();
        var camera=new Camera();
        var lighting=new RenderSettings{Ambient=Color32.White};
        var eyes=new PolygonEyes();
        var iris=new IrisColor();
        using var label=new StudyLabel(device);
        int host=5,look=host;
        iris.Select(EyeCatalog.Styles[look].Swatch);
        bool wide=false,showLabel=true;
        float open=1;
        long start=Clock.Timestamp,previous=start;

        // Only one model and instance are resident. Dispose both before
        // allocating the next package, even when crossing the wraparound.
        while(true){
            using var model=Model.FromPackage(Roster.Package(host),5*1024*1024);
            using var actor=model.CreateInstance(1024*1024);
            Frame(camera,host,wide,showLabel);
            while(true){
                Controller.Update();
                var pad=Controller.GetState(0);
                if(pad.Start.WasPressed)return 0;
                if(pad.DPadRight.WasPressed||pad.DPadLeft.WasPressed){
                    host=Step(host,pad.DPadRight.WasPressed);
                    break;
                }
                if(pad.DPadDown.WasPressed||pad.Z.WasPressed){
                    if(pad.DPadDown.WasPressed)showLabel=!showLabel;
                    if(pad.Z.WasPressed)wide=!wide;
                    Frame(camera,host,wide,showLabel);
                }
                if(pad.R.WasPressed||pad.L.WasPressed)look=Step(look,pad.R.WasPressed);
                if(pad.DPadUp.WasPressed){
                    look=host;
                    iris.Select(EyeCatalog.Styles[look].Swatch);
                }
                long now=Clock.Timestamp;
                float seconds=Math.Min(.1f,(now-previous)*.000001f);
                previous=now;
                iris.Update(pad.CStick.X,pad.CStick.Y,pad.Y.IsHeld,seconds);
                float x=pad.Stick.X,y=pad.Stick.Y;
                if(x*x+y*y<.04f){x=0;y=0;}
                float target=pad.A.IsHeld?0:pad.X.IsHeld?.5f:EyeCatalog.Styles[look].Rest*.01f;
                if(!pad.A.IsHeld&&!pad.X.IsHeld&&x==0&&y==0&&!pad.Y.IsHeld){
                    int ms=(int)(((now-start)/1000)%6000);
                    x=Ramp(ms,950,130)-2*Ramp(ms,2290,180)+Ramp(ms,3940,110);
                    y=.85f*(Ramp(ms,4300,130)-Ramp(ms,5300,150));
                    if(ms>=3500&&ms<3690)target=0;
                }
                open=target<open?Math.Max(target,open-10*seconds):Math.Min(target,open+7*seconds);
                device.BeginFrame(new Color32(216,233,223));
                do{
                    renderer.Begin3D(camera,lighting);
                    renderer.DrawModel(actor,pose);
                    if(!pad.B.IsHeld)eyes.Draw(renderer,pose,host,look,iris.Color,x,y,open);
                    renderer.End3D();
                    if(showLabel)label.Draw(host,look,iris.Color,pad.B.IsHeld);
                }while(device.NextFramePart());
                device.EndFrame();
            }
        }
    }

    private static int Step(int index,bool next)=>(index+(next?1:Roster.Count-1))%Roster.Count;

    private static float Ramp(int ms,int start,int duration)
        =>Math.Min(1f,Math.Max(0f,(ms-start)/(float)duration));

    private static void Frame(Camera camera,int host,bool wide,bool label)
    {
        var fit=EyeCatalog.Faces[host];
        float height=wide?(label?1.32f:1.12f):fit.Portrait*.001f;
        float center=wide?(label?.4f:.5f):fit.Y*.001f-height*(label?.08f:.04f);
        camera.SetOrthographic(height*GraphicsDevice.Default.Display.AspectRatio,height,.1f,4);
        camera.LookAt(new Vector3(0,center,2),new Vector3(0,center,0),new Vector3(0,1,0));
    }
}
