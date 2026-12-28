using System;
using System.IO;
using AnimalTown;
using Dolphin.Graphics;

// Proportional bitmap text: host-baked Gorditas headings and native IPL body text.
internal sealed class UiFont
{
    internal const int BatchCapacity=128;
    // The IPL atlas has one unused cell after its 95 printable ASCII glyphs.
    // Keep currency in that cell so it shares the normal text batches and tint.
    internal const string Currency="\u00a4";
    internal static string Money(long amount)=>Currency+" "+amount;
    private readonly CachedTexture texture;
    private readonly Font font;
    private readonly float factor;
    internal readonly int Pages;

    private UiFont(CachedTexture texture,float factor,int pages=0)
    {
        this.texture=texture;
        font=texture.Typeface!;
        this.factor=factor;
        Pages=pages;
    }

    private static Font FirmwareFont(Texture2D[] pages,int[] info)
    {
        var glyphs=new FontGlyph['\u00a4'-32+1];
        for(int i=0;i<95;i++){
            int at=8+i*5,left=info[at],top=info[at+1];
            var source=new RectF(i%4*32+left,i%16/4*32+top,info[at+2],info[at+3]);
            glyphs[i]=new FontGlyph(source,info[at+4],new Vector2(left,top),i/16);
        }
        float size=info[1]*.8f;
        glyphs['\u00a4'-32]=new FontGlyph(new RectF(96,96,32,32),size+info[1]*.1f,
                                         new Vector2(0,info[1]*.08f),5,size/32);
        return Font.FromAtlas(pages,glyphs,info[1],info[4]);
    }

#if ANIMALTOWN_TMEM_GAME
    internal void PinPages()
    {
        foreach(var page in texture.Pages)NativeTmemBenchmark.Promote(page);
    }
#endif
    internal void Release(bool evict=false)=>TextureCache.Release(texture,evict);
    internal static UiFont FromSystem()
    {
        const string key="firmware:IPL/ascii-acorn-ia4-v4";var cached=TextureCache.Find(key,true);if(cached!=null)return new UiFont(cached,22f/cached.Typeface!.CellHeight);
        var pixels=new byte[128*128];var info=new int[8+95*5];
        var result=new CachedTexture{Source=key,Atlas=true,SourceWidth=512,SourceHeight=192,Pages=new Texture2D[6]};
        try{
            for(int i=0;i<6;i++){
                if(AnimalTown.GameCube.NativeTexturePages.PlatformPage(i,pixels,info)!=1)throw new IOException("Firmware font extraction failed");
                if(i==5)AddCurrency(pixels);
                result.SourceHash=(result.SourceHash^AnimalTown.TexturePixels.Hash(pixels))*16777619;
                var page=Texture2D.CreateNative(128,128,NativeTextureFormat.Ia4,true);result.Pages[i]=page;page.ReplaceNative(pixels);
#if ANIMALTOWN_TMEM_BENCHMARK
                TmemBenchmark.Promote(page);
#endif
            }
            result.Typeface=FirmwareFont(result.Pages,info);
        }catch{for(int i=0;i<6;i++)result.Pages[i]?.Dispose();throw;}
        finally{AnimalTown.GameCube.NativeTexturePages.PlatformPage(-1,pixels,info);}
        return new UiFont(TextureCache.Store(result),22f/info[1]);
    }
    private static void AddCurrency(byte[] pixels)
    {
        // White silhouette with alpha coverage only: cap overhang, tapered nut,
        // short bent stem. Rasterize once into the unused 32px IA4 atlas cell.
        for(int y=0;y<32;y++)for(int x=0;x<32;x++){
            int covered=0;
            for(int sy=0;sy<4;sy++)for(int sx=0;sx<4;sx++){
                float px=x+(sx+.5f)/4,py=y+(sy+.5f)/4;
                float bx=(px-16)/8.7f,by=(py-18)/12.5f,cx=(px-16)/12,cy=(py-15)/8;
                float stem=18.5f-(py-3)*.28f;
                if((py>=14&&bx*bx+by*by<=1)||(py>=7&&py<=15&&cx*cx+cy*cy<=1)||(py>=3&&py<=9&&px>=stem-1.6f&&px<=stem+1.6f))covered++;
            }
            int xx=x+96,yy=y+96,at=(yy/4*16+xx/8)*32+yy%4*8+xx%8;
            pixels[at]=(byte)(((covered*15+8)/16)*16+15);
        }
    }
    private static byte[] Metrics(string name,UiAtlasBacking? backing)
    {
        if(backing?.Metrics!=null)return backing.Metrics;
        var metrics=File.ReadAllBytes(ContentPaths.Asset(name+".metrics"));
        if(metrics.Length!=784||metrics[0]!=65||metrics[1]!=84||metrics[2]!=70||metrics[3]!=51||metrics[4]==0||metrics[8]==0||metrics[12]!=64)throw new IOException("Invalid font metrics");
        if(backing!=null){
            backing.MenuPages=HeadingAtlas.MenuPages(metrics);
            backing.Metrics=metrics;
        }
        return metrics;
    }
    internal static int MenuPages(UiAtlasBacking backing)
    {
        if(backing.Metrics==null)Metrics("gorditas-bold",backing);
        return backing.MenuPages;
    }
    internal static int HeadingBytes(int pages)
        =>(pages==0?HeadingAtlas.Pages:TextureAtlasStream.PageCount(pages))*HeadingAtlas.PageBytes;

    internal static UiFont Load(string name,UiAtlasBacking? backing=null,int pages=0)
    {
        var metrics=Metrics(name,backing);
        var texture=TextureCache.Load(ContentPaths.Asset(name+".dndtex"),true,backing:backing,pageMask:pages);
        try{
            if(texture.Typeface==null)texture.Typeface=HeadingFont(texture,metrics,pages);
            return new UiFont(texture,metrics[8]/(float)metrics[4],pages);
        }catch{TextureCache.Release(texture,true);throw;}
    }
    private static Font HeadingFont(CachedTexture texture,byte[] metrics,int pages)
    {
        var glyphs=new FontGlyph[96];
        for(int i=0;i<glyphs.Length;i++){
            int at=16+i*8;
            int page=HeadingAtlas.Slot(pages,metrics[at]);
            var source=page<0?default:new RectF(metrics[at+1],metrics[at+2],metrics[at+3],metrics[at+4]);
            var offset=new Vector2(metrics[at+5]-128,metrics[at+6]-128);
            glyphs[i]=new FontGlyph(source,metrics[at+7],offset,Math.Max(0,page));
        }
        return Font.FromAtlas(texture.Pages,glyphs,metrics[12],metrics[12]);
    }

    internal float Measure(string text,float scale=1)=>font.MeasureText(text,scale*factor).X;
    internal float MeasureGlyph(char c)=>font.GetGlyph(c).Advance*factor;
    internal RectF GlyphBounds(string text,float scale=1)=>font.GlyphBounds(text,scale*factor);
    internal float LineHeight(float scale)=>font.LineHeight*factor*scale;
    internal int LinesThatFit(float height,float scale)
    {
        float available=height/(scale*factor);
        return Math.Max(1,1+(int)Math.Floor((available-font.CellHeight)/font.LineHeight));
    }

    internal void DrawCentered(Draw2D ui,string text,float x,float y,Color32 color,float scale,float rotation)
    {
        float size=scale*factor;
        var bounds=font.GlyphBounds(text,size);
        var origin=new Vector2(bounds.X+bounds.Width*.5f,bounds.Y+bounds.Height*.5f);
        ui.DrawText(font,text,new Vector2(x-origin.X,y-origin.Y),color,size,rotation,origin);
    }

    internal void Draw(Draw2D ui,string text,float x,float y,Color32 color,float scale=1,float rotation=0,int visibleCharacters=-1)
    {
        var origin=rotation==0?default:new Vector2(Measure(text,scale)*.5f,16*scale);
        ui.DrawText(font,text,new Vector2(x,y),color,scale*factor,rotation,origin,visibleCharacters);
    }
}
