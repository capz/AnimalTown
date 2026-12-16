using System.Text.Json.Nodes;
using AnimalTown;
using SkiaSharp;

internal static class NeutralFloorChecks
{
    internal static void Run(string project)
    {
        string root=Path.Combine(project,"out/neutral-floor-check");Directory.CreateDirectory(Path.Combine(root,"assets/terrain"));
        string imageFile=Path.Combine(root,"assets/neutral.png");
        var master=new byte[256*256*4];
        using(var image=new SKBitmap(256,256)){
            for(int y=0;y<256;y++)for(int x=0;x<256;x++){
                byte c=(byte)((x/8+y/8)%2==0?100:150);
                image.SetPixel(x,y,new SKColor(c,c,c));
                SetMaster(master,x,y,c==100?(byte)MathF.Round(.86f*255):byte.MaxValue);
            }
            for(int y=0;y<4;y++)for(int x=2;x<4;x++){image.SetPixel(x,y,new SKColor(150,150,150));SetMaster(master,x,y,255);}
            using var png=SKImage.FromBitmap(image).Encode(SKEncodedImageFormat.Png,100);
            File.WriteAllBytes(imageFile,png.ToArray());
        }
        var source=File.ReadAllBytes(imageFile);
        var config=JsonNode.Parse("""{"version":1,"season":"auto","patches":[],"surfaces":{"floor":{"color":"#BF9769","sources":[]}},"neutralFloor":{"source":"assets/neutral.png","brightnessFloor":0.86,"tints":{},"seasons":{"fall":{"grass":"#AD9694"},"winter":{"grass":"#FFFFFF"}}}}""")!;
        foreach(string name in RepeatFloorAssets.Names)if(name!="floor")config["neutralFloor"]!["tints"]![name]="#72B955";
        Build();string disc=Path.Combine(root,"out/disc");var winter=File.ReadAllBytes(Path.Combine(disc,"floor-winter.bin"));var spring=File.ReadAllBytes(Path.Combine(disc,"floor-spring.bin"));
        Check(File.ReadAllBytes(imageFile).SequenceEqual(source),"original neutral PNG preserved");
        Check(Directory.GetFiles(disc,"floor-outdoor-*.dndtex").Length==4&&!File.Exists(Path.Combine(disc,"floor-winter-0.dndtex")),"four shared outdoor textures across seasons");
        foreach(string season in new[]{"spring","summer","fall","winter"}){
            var data=File.ReadAllBytes(Path.Combine(disc,$"floor-{season}.bin"));FloorStrips.Validate(data);
            for(int surface=0;surface<TerrainTiles.SurfaceCount;surface++){int slot=FloorStrips.Read(data,24+surface*20);Check(FloorStrips.TextureSlot(data,slot)==(surface==TerrainTiles.Floor?1:0),"all outdoor materials reference shared texture; indoor stays separate");}
        }
        int grass=FloorStrips.Read(winter,24);Check(FloorStrips.Tint(winter,grass)==0xffffffffu,"winter grass bright-white tint");Check(FloorStrips.Tint(spring,FloorStrips.Read(spring,24))==0x72b955ffu,"spring grass green tint");
        var fall=File.ReadAllBytes(Path.Combine(disc,"floor-fall.bin"));Check(FloorStrips.Tint(fall,FloorStrips.Read(fall,24))==0xad9694ffu,"fall grass reddish-gray tint");
        var package=File.ReadAllBytes(Path.Combine(disc,NeutralFloorAssets.FullTexture));
        Check(TexturePixels.Width(package)==256&&TexturePixels.Height(package)==256&&TexturePixels.Int(package,8)==14,"neutral floor ships as native 256x256 CMPR");
        Check(TexturePixels.Int(package,24)==2&&package.Length==32+40960,"neutral floor ships exactly its default base and half-size levels");
        var authored=FloorTexture.Encode(master,256,256,fullMipChain:true);
        CheckPrepared(package,authored,"CMPR neutral floor");
        var small=File.ReadAllBytes(Path.Combine(disc,FloorTexture.Outdoor32File));
        Check(TexturePixels.Width(small)==32&&TexturePixels.Height(small)==32&&TexturePixels.Int(small,8)==14&&small.Length==32+640,"default ground is a 32x32 CMPR texture with its 16x16 mip");
        CheckPrepared(small,FloorTexture.ExtractMipTail(authored,firstLevel:3),"32px ground");
        var half=File.ReadAllBytes(Path.Combine(disc,NeutralFloorAssets.HalfTexture));
        CheckPrepared(half,FloorTexture.ExtractMipTail(authored,firstLevel:1),"CMPR half ground");
        Check(TexturePixels.Width(half)==128&&TexturePixels.Height(half)==128&&half.Length==32+10240,"128px ground ships with its 64px mip");
        var smaller=FloorTexture.Prepare(package,TextureResolution.Size128);
        Check(TexturePixels.Width(smaller)==128&&TexturePixels.Int(smaller,24)==2,"a smaller floor limit still prepares two levels at that size");
        uint dark=TexturePixels.Pixel(package,4,0),light=TexturePixels.Pixel(package,8,0);Check((dark>>24)>=210&&(light>>24)>(dark>>24),"bright neutral master retains source contrast for snow");
        var mip=File.ReadAllBytes(Path.Combine(disc,NeutralFloorAssets.PreviewTexture));
        Check(TexturePixels.Width(mip)==64&&TexturePixels.Height(mip)==64&&TexturePixels.Int(mip,8)==14,"standalone preview is 64x64 CMPR");
        Check(TexturePixels.Int(mip,24)==2&&mip.Length==32+2560,"preview ships exactly its independent 64px and 32px levels");
        CheckPrepared(mip,FloorTexture.ExtractMipTail(authored,firstLevel:2),"CMPR neutral preview");
        Check(mip.AsSpan(32).SequenceEqual(authored.AsSpan(32+256*256/2+128*128/2,mip.Length-32)),"preview pixels retain authored full-texture LOD 2 and 3");
        uint filtered=TexturePixels.Pixel(mip,0,0);
        Check(filtered>dark&&filtered<light&&TexturePixels.Pixel(mip,1,0)==dark&&
            TexturePixels.Pixel(mip,2,0)==light&&TexturePixels.Pixel(mip,0,2)==light,
            "64x64 level contains the same pattern box-filtered at one-quarter scale");
        CheckRgb565();
        var broken=(byte[])winter.Clone();int materialAt=FloorStrips.Records;broken[materialAt]=2;Reject(()=>FloorStrips.Validate(broken),"invalid texture reference");broken=(byte[])winter.Clone();broken[materialAt+4]=0;Reject(()=>FloorStrips.Validate(broken),"transparent tint");
        config["neutralFloor"]!["brightnessFloor"]=1;Reject(Build,"invalid brightness floor");config["neutralFloor"]!["brightnessFloor"]=.86;
        config["neutralFloor"]!["tints"]!["grass"]="#12";Reject(Build,"invalid tint");config["neutralFloor"]!["tints"]!["grass"]="#72B955";
        config["neutralFloor"]!["source"]="../outside.png";Reject(Build,"source path escape");
        Console.WriteLine("Shared neutral floor checks passed: CMPR/RGB565 native mip preservation, two-level uploads without trim allocations, authored preview derivation, source preservation, seasonal tints and metadata validation");
        void Build(){File.WriteAllText(Path.Combine(root,"assets/terrain/terrain.json"),config.ToJsonString());RepeatFloorAssets.Build(root);}
        static void Reject(Action action,string label){bool rejected=false;try{action();}catch(InvalidDataException){rejected=true;}catch(InvalidOperationException){rejected=true;}Check(rejected,label+" rejected");}
        void CheckRgb565()
        {
            string file=Path.Combine(root,"assets/neutral-rgb565.png");var pixels=new byte[256*256*4];uint random=0x5eed;
            using(var image=new SKBitmap(256,256)){
                for(int y=0;y<256;y++)for(int x=0;x<256;x++){
                    random=unchecked(random*1664525+1013904223);byte c=(byte)(random>>24);
                    if(y==0&&x<2)c=(byte)(x*255);
                    image.SetPixel(x,y,new SKColor(c,c,c));SetMaster(pixels,x,y,c);
                }
                using var png=image.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(file,png.ToArray());
            }
            var original=File.ReadAllBytes(file);
            config["neutralFloor"]!["source"]="assets/neutral-rgb565.png";config["neutralFloor"]!["brightnessFloor"]=0;
            Build();
            var full=File.ReadAllBytes(Path.Combine(disc,NeutralFloorAssets.FullTexture));
            var preview=File.ReadAllBytes(Path.Combine(disc,NeutralFloorAssets.PreviewTexture));
            var chain=FloorTexture.Encode(pixels,256,256,fullMipChain:true);
            Check(TexturePixels.Int(full,8)==4&&full.Length==32+163840,"high-contrast neutral artwork retains RGB565 fallback");
            Check(TexturePixels.Int(preview,8)==4&&preview.Length==32+10240,"RGB565 preview retains its authored format");
            CheckPrepared(File.ReadAllBytes(Path.Combine(disc,NeutralFloorAssets.HalfTexture)),FloorTexture.ExtractMipTail(chain,firstLevel:1),"RGB565 half ground");
            CheckPrepared(full,chain,"RGB565 neutral floor");
            CheckPrepared(preview,FloorTexture.ExtractMipTail(chain,firstLevel:2),"RGB565 neutral preview");
            Check(preview.AsSpan(32).SequenceEqual(chain.AsSpan(32+256*256*2+128*128*2,preview.Length-32)),"RGB565 preview retains authored full-texture LOD 2 and 3");
            Check(File.ReadAllBytes(file).SequenceEqual(original),"RGB565 source PNG preserved");
            config["neutralFloor"]!["source"]="assets/neutral.png";config["neutralFloor"]!["brightnessFloor"]=.86;
        }
    }
    private static void SetMaster(byte[] pixels,int x,int y,byte c)
    {int at=(y*256+x)*4;pixels[at]=pixels[at+1]=pixels[at+2]=c;pixels[at+3]=255;}

    internal static void CheckPrepared(byte[] cooked,byte[] oldChain,string label)
    {
        var oldUpload=FloorTexture.Prepare(oldChain);
        Check(TexturePixels.Int(cooked,24)==2,label+" has exactly two mip levels");
        Check(cooked.SequenceEqual(oldUpload),label+" is byte-identical to the previous runtime upload");
        Check(cooked.AsSpan(32).SequenceEqual(oldChain.AsSpan(32,cooked.Length-32)),label+" keeps the original native base and half-size pixel bytes");
        Check(ReferenceEquals(FloorTexture.Prepare(cooked),cooked),label+" default upload reuses the cooked package");
        const int repeats=16;
        for(int i=0;i<repeats;i++){FloorTexture.Prepare(cooked);FloorTexture.Prepare(oldChain);}
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<repeats;i++)FloorTexture.Prepare(cooked);
        long cookedAllocation=GC.GetAllocatedBytesForCurrentThread()-start;
        start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<repeats;i++)FloorTexture.Prepare(oldChain);
        long oldAllocation=GC.GetAllocatedBytesForCurrentThread()-start;
        Check(cookedAllocation==0&&oldAllocation>=(long)oldUpload.Length*repeats,label+" avoids the previous runtime trim allocations");
    }
    private static void Check(bool value,string message){if(!value)throw new InvalidDataException(message);}
}
