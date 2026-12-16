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
        // Test the face depth, then draw the bands in index order. Overlapping
        // bands never write depth, so the moving pupil cannot fight the white.
        var material=new Material{Lighting=LightingMode.Unlit,DepthTest=true,DepthWrite=false,Cull=CullMode.Back};
        using var model=Model.FromPackage(Spaniel.Package(),5*1024*1024);
        using var dog=model.CreateInstance(512*1024);
        using var eyes=new SpanielEyes();
        var iris=new IrisColor();
        int look=0;

        long start=Clock.Timestamp,previous=start;
        float open=1;
        bool wide=false;
        Frame(camera,wide);
        while(true){
            Controller.Update();
            var pad=Controller.GetState(0);
            if(pad.Start.WasPressed)return 0;
            if(pad.Z.WasPressed){wide=!wide;Frame(camera,wide);}
            long now=Clock.Timestamp;
            float seconds=(now-previous)*.000001f;
            previous=now;
            if(pad.R.WasPressed)look=(look+1)%SpanielEyes.LookCount;
            if(pad.L.WasPressed)look=(look+SpanielEyes.LookCount-1)%SpanielEyes.LookCount;
            iris.Update(pad.CStick.X,pad.CStick.Y,pad.Y.IsHeld,seconds);
            float x=pad.DPadLeft.IsHeld?-1:pad.DPadRight.IsHeld?1:pad.Stick.X;
            float y=pad.DPadDown.IsHeld?-1:pad.DPadUp.IsHeld?1:pad.Stick.Y;
            if(x*x+y*y<.04f){x=0;y=0;}
            float target=pad.A.IsHeld?0:pad.X.IsHeld?.5f:1;
            if(target==1&&x==0&&y==0&&!pad.Y.IsHeld){
                int ms=(int)(((now-start)/1000)%6000);
                // Short saccades between holds, then a blink and a glance up.
                x=Ramp(ms,950,130)-2*Ramp(ms,2290,180)+Ramp(ms,3940,110);
                y=.85f*(Ramp(ms,4300,130)-Ramp(ms,5300,150));
                if(ms>=3500&&ms<3690)target=0;
            }
            open=target<open?Math.Max(target,open-10*seconds):Math.Min(target,open+7*seconds);
            eyes.Set(x,y,open,look,iris.Color);
            device.BeginFrame(new Color32(216,233,223));
            do{
                renderer.Begin3D(camera,lighting);
                renderer.DrawModel(dog,pose);
                if(!pad.B.IsHeld)renderer.DrawMesh(eyes.Mesh,material,pose);
                renderer.End3D();
            }while(device.NextFramePart());
            device.EndFrame();
        }
    }

    private static float Ramp(int ms,int start,int duration)
        =>Math.Min(1f,Math.Max(0f,(ms-start)/(float)duration));

    private static void Frame(Camera camera,bool wide)
    {
        float height=wide?1.12f:.60f,center=wide?.5f:.752f;
        camera.SetOrthographic(height*GraphicsDevice.Default.Display.AspectRatio,height,.1f,4);
        camera.LookAt(new Vector3(0,center,2),new Vector3(0,center,0),new Vector3(0,1,0));
    }
}
