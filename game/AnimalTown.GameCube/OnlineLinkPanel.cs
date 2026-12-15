using System;
using Dolphin.Graphics;

internal sealed class OnlineLinkPanel
{
    private readonly string caption,address,code;
    private readonly bool restoring;
    private readonly OnlineLinkQr? qr;
    private readonly UiFont font;
    private int remaining=-1;
    private string timer="";

    internal OnlineLinkPanel(UiFont body,string town,string origin,string path,string digits)
    {
        font=body;restoring=path=="/restore";
        caption=town+"  /  "+SaveCards.Slot+"  /  "+OnlineServiceChannel.Label(origin);
        address=origin.Substring(8)+path;
        code=digits.Substring(0,4)+" "+digits.Substring(4);
        qr=OnlineLinkQr.Create(origin+path+"#code="+digits);
    }

    internal void Update(int seconds)
    {
        if(seconds==remaining)return;
        remaining=seconds;
        timer="Expires in "+seconds/60+":"+(seconds%60<10?"0":"")+seconds%60;
    }

    private void Line(Draw2D ui,string value,int x,int y,int width,float scale,Color32 color)
    {
        scale=Math.Min(scale,width/font.Measure(value));
        var bounds=font.GlyphBounds(value,scale);
        font.Draw(ui,value,x+(width-bounds.Width)*.5f-bounds.X,y-bounds.Height*.5f-bounds.Y,color,scale);
    }

    internal void Draw(Draw2D ui)
    {
        TitleArt.Panel(ui,32,28,576,424);
        Line(ui,restoring?"Restore save":"Link town",60,69,520,1.55f,TitleArt.Ink);
        Line(ui,caption,60,106,520,1,TitleArt.Leaf);
        if(qr!=null){
            // Four white modules on all sides. Combine adjacent dark modules.
            ui.FillRectangle(new RectF(66,132,164,164),Color32.White);
            for(int y=0;y<OnlineLinkQr.Size;y++){
                int x=0;
                while(x<OnlineLinkQr.Size){
                    if(!qr.Dark(x,y)){x++;continue;}
                    int start=x;
                    while(x<OnlineLinkQr.Size&&qr.Dark(x,y))x++;
                    ui.FillRectangle(new RectF(82+4*start,148+4*y,4*(x-start),4),new Color32(0,0,0));
                }
            }
        }
        int left=qr==null?60:244,width=580-left;
        Line(ui,qr==null?"Open the address below.":"Scan with your phone.",left,162,width,1.12f,TitleArt.Leaf);
        Line(ui,restoring?"Sign in with your linked account.":"Sign in or create an account.",left,201,width,1,TitleArt.Ink);
        Line(ui,restoring?"Enter your permanent town code":"Check the code and approve",left,232,width,1,TitleArt.Ink);
        Line(ui,restoring?"on your phone to restore.":"the link on your phone.",left,262,width,1,TitleArt.Ink);
        TitleArt.Rounded(ui,60,305,520,87,18,new Color32(236,226,197));
        Line(ui,address,72,328,496,1,TitleArt.Ink);
        Line(ui,restoring?"Console: "+code:code,70,366,250,restoring?1:1.4f,TitleArt.Leaf);
        Line(ui,timer,320,366,250,1,TitleArt.Ink);
        Line(ui,"Waiting for approval...     B: Back",60,420,520,.95f,TitleArt.Ink);
    }
}
