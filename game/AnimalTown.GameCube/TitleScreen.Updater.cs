using System;
using Dolphin.Graphics;

internal sealed partial class TitleScreen
{
    private bool presentingUpdater;

    private void PresentUpdater()
    {
        // Leave the same image in both XFBs. FrameRenderer also resolves both
        // bands of each frame when full-resolution edge smoothing is enabled.
        presentingUpdater=true;
        var gray=new Color32(232,234,237);
        for(int i=0;i<2;i++)Hypercube.GameCube.FrameRenderer.Draw(device,gray,this);
    }

    // Match UpdaterConsole's initial storage screen. Reuse the title canvas
    // and IPL atlas so the handoff needs no additional native graphics memory.
    private void DrawUpdater()
    {
        var ink=new Color32(55,60,65);
        var muted=new Color32(100,106,113);
        var rule=new Color32(188,193,199);
        const float left=48,width=544,right=left+width,body=20f/22,small=12f/22,tiny=11f/22;
        const string system="SYSTEM UPDATE / GCN",cleanup="Z  DELETE OLDER COPIES ON ALL WRITABLE CARDS";
        BeginComposition();
        font.Draw(ui,"ANIMALTOWN",left,53,ink,16f/22);
        font.Draw(ui,system,right-font.Measure(system,tiny),57,muted,tiny);
        ui.FillRectangle(new RectF(left,87,width,1),rule);

        float line=Math.Max(24,font.LineHeight(body));
        float y=(480-30-line-28-20)*.5f;
        font.Draw(ui,"00 / STORAGE",left,y,muted,tiny);
        font.Draw(ui,"Starting updater...",left,y+30,ink,body);
        font.Draw(ui,"GITHUB RELEASES / NKIT IMAGE",left,y+30+line+28,muted,small);

        ui.FillRectangle(new RectF(left,391,width,1),rule);
        font.Draw(ui,"B  CANCEL",left,409,muted,small);
        font.Draw(ui,cleanup,right-72-font.Measure(cleanup,small),409,ink,small);
        ui.FillRectangle(new RectF(right-60,404,60,22),rule);
        ui.FillRectangle(new RectF(right-56,408,14,14),ink);
        font.Draw(ui,"OFF",right-35,410,ink,tiny);
        ui.End();
    }
}
