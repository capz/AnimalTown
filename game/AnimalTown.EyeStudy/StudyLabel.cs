using Dolphin.Graphics;

// Use the town's baked Gorditas headings. The demo keeps the whole atlas in
// one texture, so convert the page-local glyph positions to atlas coordinates.
internal sealed class StudyLabel : IDisposable
{
    private readonly Draw2D ui;
    private readonly Texture2D atlas;
    private readonly Font font;
    private static readonly Color32 Ink=new(49,72,62);
    private static readonly Color32 Cream=new(255,248,233);
    private readonly string[] labels=new string[Roster.Count];

    internal StudyLabel(GraphicsDevice device)
    {
        ui=new Draw2D(device,new Draw2DOptions{Width=640,Height=480,VertexCapacity=384});
        atlas=Texture2D.FromPackage(Roster.dndtex(),true);
        var metrics=Roster.metrics();
        var glyphs=new FontGlyph[96];
        for(int i=0;i<glyphs.Length;i++){
            int at=16+i*8,page=metrics[at];
            var source=new RectF(page%4*128+metrics[at+1],page/4*128+metrics[at+2],metrics[at+3],metrics[at+4]);
            glyphs[i]=new FontGlyph(source,metrics[at+7],new Vector2(metrics[at+5]-128,metrics[at+6]-128),0);
        }
        font=Font.FromAtlas(new[]{atlas},glyphs,metrics[12],metrics[12]);
        for(int i=0;i<labels.Length;i++)labels[i]=Roster.Names[i]+" eyes";
    }

    internal void Draw(int host,int look,Color32 color,bool original)
    {
        ui.Begin();
        ui.FillRectangle(new RectF(76,393,488,60),Cream);
        Disc(76,30,Cream);
        Disc(564,30,Cream);
        ui.FillRectangle(new RectF(295,408,2,30),new Color32(207,186,152));
        if(!original){
            Disc(555,16,Ink);
            Disc(555,13,color);
        }
        Text(Roster.Names[host],174);
        Text(original?"Original eyes":labels[look],417);
        ui.End();
    }

    private void Text(string label,float center)
    {
        float scale=Math.Min(.53f,218/font.MeasureText(label,1).X);
        var bounds=font.GlyphBounds(label,scale);
        ui.DrawText(font,label,new Vector2(center-bounds.X-bounds.Width*.5f,423-bounds.Y-bounds.Height*.5f),Ink,scale);
    }

    private void Disc(float x,float r,Color32 color)
    {
        var center=new Vector2(x,423);
        float dx=r,dy=0;
        var last=new Vector2(x+r,423);
        for(int i=1;i<=24;i++){
            // Rotate by 15 degrees for each edge.
            float next=dx*.9659258f-dy*.258819f;
            dy=dx*.258819f+dy*.9659258f;
            dx=next;
            var p=new Vector2(x+dx,423+dy);
            ui.FillTriangle(center,last,p,color);
            last=p;
        }
    }

    public void Dispose()
    {
        ui.Dispose();
        atlas.Dispose();
    }
}
