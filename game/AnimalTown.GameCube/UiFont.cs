using System;
using System.IO;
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
    private readonly byte[] metrics;
    private readonly int[]? firmware;
    internal static bool Batched=true;
    // Flat storage avoids hundreds of per-glyph/layout objects in the console
    // managed heap. Direct-mapped layout slots have bounded lookup and memory.
    private readonly Texture2D?[] regionTextures=new Texture2D?[96*8];
    // Per page slice: offset XY, size WH, normalized UV/size.
    private readonly float[] regionData=new float[96*8*8],advances=new float[96];
    private readonly int[] regionCounts=new int[96];
    private readonly string?[] layoutTexts=new string?[64];
    private readonly float[] layoutX=new float[64*128],layoutY=new float[64*128],layoutWidths=new float[64];
    private readonly Texture2D[] quadTextures=new Texture2D[BatchCapacity];
    private readonly float[] quadVertices=new float[BatchCapacity*24];
    private readonly int[] pages,order,layoutOrderCounts=new int[64];
    private readonly byte[] layoutOrder;
    private readonly float[] quadScratch;
    private UiFont(CachedTexture texture,byte[] metrics){layoutOrder=new byte[0];pages=order=new int[0];quadScratch=new float[0];this.texture=texture;this.metrics=metrics;PrepareGlyphs();}
    private UiFont(CachedTexture font){layoutOrder=new byte[64*128];pages=new int[128];order=new int[128];quadScratch=new float[24];firmware=font.FontMetrics;texture=font;metrics=new byte[0];PrepareGlyphs();}
    private void PrepareGlyphs()
    {
        for(int i=0;i<96;i++){
            int first=i*8;
            if(firmware!=null){
                if(i==95){
                    float size=firmware[1]*.8f;advances[i]=size+firmware[1]*.1f;regionCounts[i]=1;
                    Region(first,texture.Pages[5],96,96,32,32,0,firmware[1]*.08f);
                    regionData[first*8+2]=regionData[first*8+3]=size;continue;
                }
                int m=8+i*5;advances[i]=firmware[m+4];regionCounts[i]=firmware[m+2]>0?1:0;Region(first,texture.Pages[i/16],i%4*32+firmware[m],i%16/4*32+firmware[m+1],firmware[m+2],firmware[m+3],firmware[m],firmware[m+1]);continue;
            }
            int at=16+i*8,x=Get(at),y=Get(at+2),w=Get(at+4);advances[i]=Get(at+6);
            int firstX=x/128,firstY=y/128,lastX=(x+w+127)/128,lastY=(y+64+127)/128,used=0;
            if((lastX-firstX)*(lastY-firstY)>8)throw new IOException("Glyph exceeds bounded page layout");
            for(int py=firstY;py<lastY;py++)for(int px=firstX;px<lastX;px++){
                float left=Math.Max(x,px*128),top=Math.Max(y,py*128),right=Math.Min(x+w,(px+1)*128),bottom=Math.Min(y+64,(py+1)*128);
                Region(first+used++,texture.Pages[py*((texture.SourceWidth+127)/128)+px],left-px*128,top-py*128,right-left,bottom-top,left-x,top-y);
            }
            regionCounts[i]=used;
        }
    }
    private void Region(int index,Texture2D page,float x,float y,float w,float h,float dx,float dy)
    {
        regionTextures[index]=page;int at=index*8;regionData[at]=dx;regionData[at+1]=dy;regionData[at+2]=w;regionData[at+3]=h;
        regionData[at+4]=x/page.Width;regionData[at+5]=y/page.Height;regionData[at+6]=w/page.Width;regionData[at+7]=h/page.Height;
    }
    private void Vertex(int at,float x,float y,float u,float v)
    {quadVertices[at]=x;quadVertices[at+1]=y;quadVertices[at+2]=u;quadVertices[at+3]=v;}
    private int FindLayout(string text)
    {
        if(text.Length>128)return -1;
        uint hash=2166136261;for(int i=0;i<text.Length;i++)hash=(hash^text[i])*16777619;
        int slot=(int)(hash&63),start=slot*128;
        if(layoutTexts[slot]==text)return slot;
        layoutTexts[slot]=text;layoutOrderCounts[slot]=-1;float x=0,y=0,max=0;
        for(int i=0;i<text.Length;i++){
            layoutX[start+i]=x;layoutY[start+i]=y;char c=text[i];
            if(c=='\r')continue;if(c=='\n'){max=Math.Max(max,x);x=0;y+=firmware!=null?firmware[4]:64;continue;}
            x+=firmware!=null&&c=='\t'?advances[0]*4:advances[Index(c)];
        }
        layoutWidths[slot]=Math.Max(max,x);return slot;
    }
    internal void Release(bool evict=false)=>TextureCache.Release(texture,evict);
    internal static UiFont LoadSystem()
    {
        const string key="firmware:IPL/ascii-acorn-paged-v3";var cached=TextureCache.Find(key,true);if(cached!=null)return new UiFont(cached);
        var pixels=new byte[128*128*2];var info=new int[8+95*5];
        var result=new CachedTexture{Source=key,Atlas=true,SourceWidth=512,SourceHeight=256,Pages=new Texture2D[6],FontMetrics=info};
        try{
            for(int i=0;i<6;i++){
                if(AnimalTown.GameCube.NativeTexturePages.PlatformPage(i,pixels,info)!=1)throw new IOException("Firmware font extraction failed");
                if(i==5)AddCurrency(pixels);
                result.SourceHash=(result.SourceHash^AnimalTown.TexturePixels.Hash(pixels))*16777619;
                var page=Texture2D.CreateNative(128,128,NativeTextureFormat.Ia8,true);result.Pages[i]=page;page.ReplaceNative(pixels);
            }
        }catch{for(int i=0;i<6;i++)result.Pages[i]?.Dispose();throw;}
        finally{AnimalTown.GameCube.NativeTexturePages.PlatformPage(-1,pixels,info);}
        return new UiFont(TextureCache.Store(result));
    }
    private static void AddCurrency(byte[] pixels)
    {
        // White silhouette with alpha coverage only: cap overhang, tapered nut,
        // short bent stem. Rasterize once into the unused 32px IA8 atlas cell.
        for(int y=0;y<32;y++)for(int x=0;x<32;x++){
            int covered=0;
            for(int sy=0;sy<4;sy++)for(int sx=0;sx<4;sx++){
                float px=x+(sx+.5f)/4,py=y+(sy+.5f)/4;
                float bx=(px-16)/8.7f,by=(py-18)/12.5f,cx=(px-16)/12,cy=(py-15)/8;
                float stem=18.5f-(py-3)*.28f;
                if((py>=14&&bx*bx+by*by<=1)||(py>=7&&py<=15&&cx*cx+cy*cy<=1)||(py>=3&&py<=9&&px>=stem-1.6f&&px<=stem+1.6f))covered++;
            }
            int xx=x+96,yy=y+96,at=((yy/4)*32+xx/4)*32+(yy%4*4+xx%4)*2;
            pixels[at]=(byte)((covered*255+8)/16);pixels[at+1]=255;
        }
    }
    internal static UiFont Load(string name,UiAtlasBacking? backing=null)
    {
        var metrics=backing?.Metrics??File.ReadAllBytes(AnimalTown.ContentPaths.Asset(name+".metrics"));
        if(metrics.Length!=784||metrics[0]!=65||metrics[1]!=84||metrics[2]!=70||metrics[3]!=50)throw new IOException("Invalid font metrics");
        if(backing!=null)backing.Metrics=metrics;
        return new UiFont(TextureCache.Load(AnimalTown.ContentPaths.Asset(name+".dndtex"),true,backing:backing),metrics);
    }
    private int Index(char c)=>firmware!=null&&c=='\u00a4'?95:c>=32&&c<128?c-32:'?'-32;
    private int Get(int at)=>metrics[at]|metrics[at+1]<<8;
    private float Factor=>metrics[8]/(float)metrics[4];
    internal float Measure(string text,float scale=1)
    { float x=0,max=0,f=firmware!=null?scale*22/firmware[1]:scale*Factor;for(int i=0;i<text.Length;i++){if(text[i]=='\n'){max=Math.Max(max,x);x=0;}else if(text[i]!='\r')x+=(firmware!=null&&text[i]=='\t'?advances[0]*4:advances[Index(text[i])])*f;}return Math.Max(max,x); }
    internal float MeasureGlyph(char c)=>advances[Index(c)]*(firmware!=null?22f/firmware[1]:Factor);
    // Bounds of the actual glyph quads, excluding advance/bearing padding.
    internal RectF GlyphBounds(string text,float scale=1)
    {
        float f=firmware!=null?scale*22/firmware[1]:scale*Factor,pen=0,line=0;
        float left=float.MaxValue,top=float.MaxValue,right=float.MinValue,bottom=float.MinValue;
        for(int i=0;i<text.Length;i++){
            char c=text[i];if(c=='\r')continue;if(c=='\n'){pen=0;line+=firmware!=null?firmware[4]:64;continue;}
            int glyph=Index(c);
            if(c!=' '&&c!='\t')for(int p=glyph*8;p<glyph*8+regionCounts[glyph];p++){
                int at=p*8;float x=(pen+regionData[at])*f,y=(line+regionData[at+1])*f;
                left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x+regionData[at+2]*f);bottom=Math.Max(bottom,y+regionData[at+3]*f);
            }
            pen+=firmware!=null&&c=='\t'?advances[0]*4:advances[glyph];
        }
        return left==float.MaxValue?new RectF(0,0,0,0):new RectF(left,top,right-left,bottom-top);
    }
    internal void Draw(Draw2D ui,string text,float x,float y,Color32 color,float scale=1,float rotation=0,int visibleCharacters=-1)
    {
        int end=visibleCharacters<0?text.Length:Math.Min(visibleCharacters,text.Length);
        if(end==0)return;
        if(!Batched){DrawLegacy(ui,text,x,y,color,scale,rotation,end);return;}
        float f=firmware!=null?scale*22/firmware[1]:scale*Factor;
        int layout=FindLayout(text);float pen=0,line=0,pivotX=x,pivotY=y+16*scale;
        int used=0;float cosine=1,sine=0;
        if(firmware==null&&rotation!=0){pivotX+=(layout>=0?layoutWidths[layout]*f:Measure(text,scale))*.5f;float a=rotation*.01745329252f;cosine=(float)Math.Cos(a);sine=(float)Math.Sin(a);}
        for(int i=0;i<end;i++){
            char c=text[i];if(c=='\r')continue;if(c=='\n'){pen=0;line+=firmware!=null?firmware[4]:64;continue;}
            int glyph=Index(c);float gx=x+(layout>=0?layoutX[layout*128+i]:pen)*f,gy=y+(layout>=0?layoutY[layout*128+i]:line)*f;
            if(c!=' '&&(firmware==null||c!='\t'))for(int p=glyph*8;p<glyph*8+regionCounts[glyph];p++){
                if(used==quadTextures.Length){Flush(ui,used,color,layout);used=0;}
                int d=p*8,at=used*24;float left=gx+regionData[d]*f,top=gy+regionData[d+1]*f,right=left+regionData[d+2]*f,bottom=top+regionData[d+3]*f;
                float x0=left,y0=top,x1=right,y1=top,x2=right,y2=bottom,x3=left,y3=bottom;
                if(firmware==null&&rotation!=0){float l=left-pivotX,r=right-pivotX,t=top-pivotY,b=bottom-pivotY;x0=pivotX+l*cosine-t*sine;y0=pivotY+l*sine+t*cosine;x1=pivotX+r*cosine-t*sine;y1=pivotY+r*sine+t*cosine;x2=pivotX+r*cosine-b*sine;y2=pivotY+r*sine+b*cosine;x3=pivotX+l*cosine-b*sine;y3=pivotY+l*sine+b*cosine;}
                float u=regionData[d+4],v=regionData[d+5],u1=u+regionData[d+6],v1=v+regionData[d+7];
                Vertex(at,x0,y0,u,v);Vertex(at+4,x1,y1,u1,v);Vertex(at+8,x2,y2,u1,v1);Vertex(at+12,x0,y0,u,v);Vertex(at+16,x2,y2,u1,v1);Vertex(at+20,x3,y3,u,v1);quadTextures[used++]=regionTextures[p]!;
            }
            pen+=firmware!=null&&c=='\t'?advances[0]*4:advances[glyph];
        }
        if(used>0)Flush(ui,used,color,layout);
    }
    private void Flush(Draw2D ui,int count,Color32 color,int layout)
    {
        // One draw call's glyphs only: never cross text/widget/transparency layers.
        // Headings can overlap heavily and are small; keep their original order.
        if(firmware==null||count<3){ui.DrawTexturedQuads(quadTextures,quadVertices,count,color);return;}
        for(int i=0;i<count;i++){int page=0;while(page<texture.Pages.Length&&texture.Pages[page]!=quadTextures[i])page++;pages[i]=page;}
        if(layout>=0&&layoutOrderCounts[layout]==count){for(int i=0;i<count;i++)order[i]=layoutOrder[layout*128+i];}
        else{
            UiQuadOrder.Build(quadVertices,pages,count,order);
            if(layout>=0){layoutOrderCounts[layout]=count;for(int i=0;i<count;i++)layoutOrder[layout*128+i]=(byte)order[i];}
        }
        UiQuadOrder.Apply(quadVertices,pages,count,order,quadScratch);
        for(int i=0;i<count;i++)quadTextures[i]=texture.Pages[pages[i]];
        ui.DrawTexturedQuads(quadTextures,quadVertices,count,color);
    }
    private void DrawLegacy(Draw2D ui,string text,float x,float y,Color32 color,float scale,float rotation,int end)
    {
        if(firmware!=null){
            float f=scale*22/firmware[1],pen=x;
            for(int i=0;i<end;i++){char ch=text[i];if(ch=='\r')continue;if(ch=='\n'){pen=x;y+=firmware[4]*f;continue;}int index=Index(ch);
                if(index==95){float size=firmware[1]*.8f*f;ui.DrawTexture(texture.Pages[5],new RectF(96,96,32,32),new RectF(pen,y+firmware[1]*.08f*f,size,size),color);}
                else if(ch!=' '&&ch!='\t')ui.DrawTexture(texture.Pages[index/16],new RectF(index%4*32,index%16/4*32,firmware[0],firmware[1]),new RectF(pen,y,firmware[0]*f,firmware[1]*f),color);
                pen+=(ch=='\t'?advances[0]*4:advances[index])*f;
            }return;
        }
        float cursor=x,pivotX=x+Measure(text,scale)*.5f,pivotY=y+16*scale;scale*=Factor;
        for(int i=0;i<end;i++)
        {
            char c=text[i];if(c=='\r')continue;if(c=='\n'){cursor=x;y+=64*scale;continue;}
            int at=16+Index(c)*8;int width=Get(at+4);
            if(c!=' ')texture.Draw(ui,new RectF(Get(at),Get(at+2),width,64),new RectF(cursor,y,width*scale,64*scale),color,rotation,rotation==0?Vector2.Zero:new Vector2(pivotX-cursor,pivotY-y));
            cursor+=Get(at+6)*scale;
        }
    }
}
