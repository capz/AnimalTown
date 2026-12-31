using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using AnimalTown;
using SkiaSharp;

// Build-time rasterization only. The GameCube loads baked atlases; no font
// rasterizer or desktop drawing dependency is linked into the game.
internal static class BrandAssets
{
    private static SKTypeface Title(string root)=>SKTypeface.FromFile(Path.Combine(root,"assets/fonts/gorditas/Gorditas-Bold.ttf"))??throw new Exception("Gorditas font missing");
    private static void SavePng(SKBitmap bitmap,string path)
    { using var image=SKImage.FromBitmap(bitmap);using var data=image.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(path,data.ToArray()); }
    public static void Build(string root)
    {
        Directory.CreateDirectory(Path.Combine(root,"out/brand"));Directory.CreateDirectory(Path.Combine(root,"out/disc"));
        ItemIcons.Build(root);
        PickerPortraits(root);
        SplashAssets.Check(root);
        BuildHeading(root,root);
        foreach(string obsolete in new[]{"fredoka-medium.dndtex","fredoka-medium.metrics","fredoka-semibold.dndtex","fredoka-semibold.metrics","Fredoka-OFL.txt"})File.Delete(Path.Combine(root,"out/disc",obsolete));
        BrandTextureAssets.Check(root);
        File.Copy(Path.Combine(root,"assets/fonts/gorditas/OFL.txt"),Path.Combine(root,"out/disc/Gorditas-OFL.txt"),true);
    }
    internal static void BuildHeading(string source,string destination)
    {
        Directory.CreateDirectory(Path.Combine(destination,"out/brand"));
        Directory.CreateDirectory(Path.Combine(destination,"out/disc"));
        using var title=Title(source);
        Font(destination,"gorditas-bold",title,24);
    }
    private static void Font(string root,string name,SKTypeface face,float size)
    {
        using var bitmap=new SKBitmap(512,256,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        bitmap.Erase(SKColors.Transparent);
        // Guard every cell against negative bearings and descenders.
        const int edge=72,pad=4;
        using var cells=new SKBitmap(16*edge,6*edge,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        cells.Erase(SKColors.Transparent);
        using var c=new SKCanvas(cells);
        using var font=new SKFont(face,48){Subpixel=true,Edging=SKFontEdging.Antialias};
        using var paint=new SKPaint{Color=SKColors.White,IsAntialias=true};
        // ATF3 entries store page, local X/Y, width/height, bearing X/Y and advance.
        var metrics=new byte[16+96*8];"ATF3"u8.CopyTo(metrics);
        BinaryPrimitives.WriteInt32LittleEndian(metrics.AsSpan(4),48);
        BinaryPrimitives.WriteInt32LittleEndian(metrics.AsSpan(8),(int)size);
        BinaryPrimitives.WriteInt32LittleEndian(metrics.AsSpan(12),64);
        var bounds=new SKRectI[96];
        for(int i=0;i<96;i++){
            string ch=((char)(i+32)).ToString();
            int advance=(int)Math.Ceiling(font.MeasureText(ch)),ox=i%16*edge,oy=i/16*edge;
            metrics[16+i*8+7]=checked((byte)advance);
            c.DrawText(ch,ox+pad+1,oy+pad+51,SKTextAlign.Left,font,paint);
            int left=edge,top=edge,right=0,bottom=0;
            for(int y=0;y<edge;y++)for(int x=0;x<edge;x++){
                if(cells.GetPixel(ox+x,oy+y).Alpha<9)continue;
                left=Math.Min(left,x);right=Math.Max(right,x+1);
                top=Math.Min(top,y);bottom=Math.Max(bottom,y+1);
            }
            // One transparent texel on each edge protects linear filtering.
            if(left==0||top==0||right==edge||bottom==edge)throw new Exception("Heading exceeds the isolated glyph cell");
            if(right>left)bounds[i]=new SKRectI(left-1,top-1,right+1,bottom+1);
        }
        // Pack the fixed menu titles together, tallest glyphs first within
        // each group. Only the page coordinates change, never the glyphs.
        // Each glyph draws with one quad even when the atlas is paged into ARAM.
        string menu=string.Concat(HeadingAtlas.Tabs)+HeadingAtlas.Map+HeadingAtlas.SaveQuit;
        var skyline=new int[8*128];
        foreach(int i in Enumerable.Range(0,96).OrderByDescending(i=>menu.Contains((char)(i+32))).ThenByDescending(i=>bounds[i].Height)){
            var r=bounds[i];
            if(r.IsEmpty)continue;
            int page=0,px=0,py=128;
            for(;page<8;page++){
                for(int x=0;x+r.Width<=128;x++){
                    int y=0;
                    for(int dx=0;dx<r.Width;dx++)y=Math.Max(y,skyline[page*128+x+dx]);
                    if(y<py&&y+r.Height<=128){px=x;py=y;}
                }
                if(py<128)break;
            }
            if(page==8)throw new Exception("Heading font exceeded the 128 KiB atlas budget");
            Array.Fill(skyline,py+r.Height,page*128+px,r.Width);
            int at=16+i*8;
            metrics[at]=(byte)page;metrics[at+1]=(byte)px;metrics[at+2]=(byte)py;
            metrics[at+3]=(byte)r.Width;metrics[at+4]=(byte)r.Height;
            // Bias signed bearings so overhangs survive a byte-sized record.
            metrics[at+5]=(byte)(128+r.Left-pad);metrics[at+6]=(byte)(128+r.Top-pad);
            for(int y=0;y<r.Height;y++)for(int x=0;x<r.Width;x++){
                int sx=r.Left+x,sy=r.Top+y;
                bitmap.SetPixel(page%4*128+px+x,page/4*128+py+y,
                    cells.GetPixel(i%16*edge+sx,i/16*edge+sy));
            }
        }
        SavePng(bitmap,Path.Combine(root,"out/brand/"+name+".png"));
        Texture(root,name,bitmap);File.WriteAllBytes(Path.Combine(root,"out/disc/"+name+".metrics"),metrics);
    }
    private static void PickerPortraits(string root)
    {
        string directory=Path.Combine(root,"assets/textures/ui/villagers");
        using var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(directory,"provenance.json")));
        foreach(string name in VillagerSpecies.Models){
            var entry=manifest.RootElement.GetProperty(name);string path=Path.Combine(directory,name+".png");
            string Hash(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
            if(Hash(Path.Combine(root,entry.GetProperty("source").GetString()!))!=entry.GetProperty("sourceSha256").GetString()||
               Hash(path)!=entry.GetProperty("pngSha256").GetString())throw new InvalidDataException("Rebake changed picker portrait/source: "+name);
            using var bitmap=SKBitmap.Decode(path)??throw new InvalidDataException("Picker portrait missing: "+name);
            int edge=Array.IndexOf(VillagerSpecies.Models,name)<VillagerSpecies.OriginalCount?256:128;
            if(bitmap.Width!=edge||bitmap.Height!=edge)throw new InvalidDataException("Picker portrait has the wrong resolution: "+name);
            var rgba=new byte[edge*edge*4];int at=0,visible=0,clear=0;
            for(int y=0;y<edge;y++)for(int x=0;x<edge;x++){
                var p=bitmap.GetPixel(x,y);rgba[at++]=p.Red;rgba[at++]=p.Green;rgba[at++]=p.Blue;rgba[at++]=p.Alpha;
                if(p.Alpha>128)visible++;if(p.Alpha==0)clear++;
            }
            if(visible<edge*edge/24||clear<edge*edge/64)throw new InvalidDataException("Picker portrait must have a visible character and transparent background: "+name);
            byte[] pixels=TexturePixels.Encode(rgba,edge,edge,5),package=new byte[32+pixels.Length];
            int[] header={0x58544e44,1,5,edge,edge,pixels.Length,0,0};
            for(int i=0;i<header.Length;i++)BinaryPrimitives.WriteInt32LittleEndian(package.AsSpan(i*4),header[i]);
            pixels.CopyTo(package,32);TexturePixels.Validate(package);
            BrandTextureAssets.NormalizeAtlas(package);
            File.WriteAllBytes(Path.Combine(root,"out/disc/picker-"+name+".dndtex"),package);
        }
    }
    private static void Texture(string root,string name,SKBitmap bitmap)
    {
        var package=new byte[32+bitmap.Width*bitmap.Height];BinaryPrimitives.WriteInt32LittleEndian(package.AsSpan(0),0x58544e44);BinaryPrimitives.WriteInt32LittleEndian(package.AsSpan(4),1);BinaryPrimitives.WriteInt32LittleEndian(package.AsSpan(8),2);BinaryPrimitives.WriteInt32LittleEndian(package.AsSpan(12),bitmap.Width);BinaryPrimitives.WriteInt32LittleEndian(package.AsSpan(16),bitmap.Height);BinaryPrimitives.WriteInt32LittleEndian(package.AsSpan(20),package.Length-32);
        int p=32;for(int ty=0;ty<bitmap.Height;ty+=4)for(int tx=0;tx<bitmap.Width;tx+=8)
        for(int y=ty;y<ty+4;y++)for(int x=tx;x<tx+8;x++)
            package[p++]=(byte)(((bitmap.GetPixel(x,y).Alpha+8)/17<<4)|15);
        File.WriteAllBytes(Path.Combine(root,"out/disc/"+name+".dndtex"),package);
    }
    public static byte[] Banner(string root,int width)=>BrandTextureAssets.Banner(root,width);
}
