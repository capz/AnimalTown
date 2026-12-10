using System.Security.Cryptography;
using System.Text.Json;
using AnimalTown;
using SkiaSharp;

internal static class PathAssetsChecks
{
    internal static void Run(string project)
    {
        foreach(int format in new[]{14,4}){
            string root=Path.Combine(project,"out/path-assets-check-"+format);
            string file=Path.Combine(root,PathAssets.Source);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var pixels=new byte[64*64*4];uint random=0x5eed;
            using(var image=new SKBitmap(64,64)){
                for(int y=0;y<63;y++)for(int x=0;x<63;x++){
                    random=unchecked(random*1664525+1013904223);
                    var c=format==14?new SKColor((byte)(130+x%2*4),(byte)(110+y%2*4),85):
                        new SKColor((byte)(random>>24),(byte)(random>>16),(byte)(random>>8));
                    image.SetPixel(x,y,c);
                }
                for(int y=0;y<63;y++)image.SetPixel(63,y,image.GetPixel(0,y));
                for(int x=0;x<64;x++)image.SetPixel(x,63,image.GetPixel(x,0));
                for(int y=0;y<64;y++)for(int x=0;x<64;x++){
                    var c=image.GetPixel(x,y);int at=(y*64+x)*4;
                    pixels[at]=c.Red;pixels[at+1]=c.Green;pixels[at+2]=c.Blue;pixels[at+3]=255;
                }
                using var png=image.Encode(SKEncodedImageFormat.Png,100);File.WriteAllBytes(file,png.ToArray());
            }
            var original=File.ReadAllBytes(file);
            PathAssets.Build(root);
            string cookedFile=Path.Combine(root,"out/disc",PathAssets.DiscName);
            var cooked=File.ReadAllBytes(cookedFile);
            string label=format==14?"CMPR path":"RGB565 path";
            Check(TexturePixels.Width(cooked)==64&&TexturePixels.Height(cooked)==64&&TexturePixels.Int(cooked,8)==format,label+" preserves its native format and dimensions");
            Check(cooked.Length==32+(format==14?2560:10240),label+" ships only its 64px and 32px pixel payloads");
            NeutralFloorChecks.CheckPrepared(cooked,FloorTexture.Encode(pixels,64,64,fullMipChain:true),label);
            Check(File.ReadAllBytes(file).SequenceEqual(original),label+" preserves the painted source PNG");
            using(var report=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"out/path-source.json")))){
                var json=report.RootElement;
                Check(json.GetProperty("pixelBytes").GetInt32()==cooked.Length-32&&json.GetProperty("packageBytes").GetInt32()==cooked.Length,label+" provenance records the cooked payload size");
                Check(json.GetProperty("sha").GetString()==Convert.ToHexString(SHA256.HashData(cooked))&&
                    json.GetProperty("sourceSha").GetString()==Convert.ToHexString(SHA256.HashData(original)),label+" provenance hashes the shipped package and preserved source");
            }
            PathAssets.Build(root);
            Check(File.ReadAllBytes(cookedFile).SequenceEqual(cooked),label+" cooks deterministically");
        }
        // Keep path-check's existing behavior of cooking the actual painted tile.
        PathAssets.Build(project);
        Console.WriteLine("Painted path checks passed: CMPR/RGB565 native mip preservation, two-level uploads without trim allocations, source preservation, provenance and deterministic cooking");
    }
    private static void Check(bool value,string message){if(!value)throw new InvalidDataException(message);}
}
