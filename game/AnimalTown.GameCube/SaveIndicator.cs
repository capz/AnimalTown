using System;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Timing;

// One stationary card texture. Only the colours of the perimeter move.
internal sealed class SaveIndicator : IDisposable
{
    private readonly CachedTexture card=TextureCache.Load(ContentPaths.Asset("saving-card.dndtex"),atlas:true);
    private static readonly Color32[] Sweep={
        new Color32(255,252,231),new Color32(247,207,112),new Color32(87,148,130),
        new Color32(87,148,130),new Color32(123,187,161),new Color32(173,237,210),
        new Color32(242,188,80),new Color32(255,231,157),new Color32(255,252,231)
    };
    internal bool Busy {get;private set;}

    // Single-card work owns the mount through verification and close. Only the
    // application thread draws frames. Never abandon the writer on a UI error.
    internal void Run(Action write,Action draw)
    {
        if(!SaveCards.Enabled){write();return;}
        var work=Task.Run(write);
        Busy=true;
        try{
            do{draw();RuntimeOptions.Wait();}while(!work.IsCompleted);
        }finally{
            Busy=false;
            while(!work.IsCompleted)RuntimeOptions.Wait();
            work.GetAwaiter().GetResult();
        }
    }

    public void Dispose()=>TextureCache.Release(card);

    // Walk clockwise from the middle of the top edge. Opposite quadrants
    // mirror each other, including the small indentations on the grip.
    private static Vector2 Edge(float x,float y,int step)
    {
        int i=step%32;
        if(i>16)i=32-i;
        float dx=i<=6?2*i:i==7?15:i==8?16.5f:17;
        float dy=i<=6?18:i==7?17:i==8?15:(16-i)*2;
        bool bottom=step>16&&step<48;
        if(bottom&&(i==11||i==13))dx-=.5f;
        return new Vector2(step<32?x+dx:x-dx,bottom?y+dy:y-dy);
    }

    private static Color32 Gradient(float phase,byte opacity)
    {
        int i=(int)phase;
        float t=phase-i;
        i&=7;
        var a=Sweep[i];var b=Sweep[i+1];
        return new Color32((byte)(a.R+(b.R-a.R)*t),(byte)(a.G+(b.G-a.G)*t),(byte)(a.B+(b.B-a.B)*t),opacity);
    }

    internal void Draw(Draw2D ui,UiFont font,bool aboveControls=false,byte opacity=255)
    {
        const float x=576,scale=.77f;
        float y=aboveControls?368:384;
        var center=new Vector2(x,y);
        float phase=(Clock.Timestamp%1200000)/150000f;
        var previous=Edge(x,y,0);
        for(int i=1;i<=64;i++){
            var next=Edge(x,y,i%64);
            ui.FillTriangle(center,previous,next,Gradient(i*.125f+8-phase,opacity));
            previous=next;
        }
        card.Draw(ui,new RectF(0,0,32,32),new RectF(x-17,y-17,34,34),new Color32(255,255,255,opacity));
        var background=TitleArt.Ink;var text=TitleArt.Cream;
        background.A=opacity;text.A=opacity;
        TitleArt.Rounded(ui,x-32,y+22,64,24,12,background);
        var ink=font.GlyphBounds("Saving",scale);
        font.Draw(ui,"Saving",x-ink.Width*.5f-ink.X,y+34-ink.Height*.5f-ink.Y,text,scale);
    }
}
