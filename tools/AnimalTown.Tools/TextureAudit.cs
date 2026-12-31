using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using AnimalTown;

internal static class TextureAudit
{
    private sealed class IconStream(byte[] bytes) : MemoryStream(bytes)
    {
        public int BytesRead, Seeks;
        public override int Read(byte[] buffer,int offset,int count)
        {
            if(buffer.Length>ItemIconSheet.TileBytes)throw new InvalidDataException("Oversized pocket icon staging buffer");
            int n=base.Read(buffer,offset,Math.Min(count,997)); // Force short reads across block boundaries.
            BytesRead+=n;
            return n;
        }
        public override long Seek(long offset,SeekOrigin origin)
        {
            Seeks++;
            return base.Seek(offset,origin);
        }
    }

    // Verify that splitting the atlas preserves the bytes sampled by GX,
    // including transparent edges, and that sparse requests skip unused cells.
    private static void CheckPocketIcons(byte[] bytes)
    {
        if(TexturePixels.Int(bytes,8)!=ItemIconSheet.Format||ItemIconSheet.Mask(0)!=0)
            throw new InvalidDataException("Invalid pocket icon format or empty slot");
        uint all=0;
        for(int id=1;id<Catalog.Items.Length;id++){
            int icon=Catalog.IconId(id);
            if(icon<=0||icon>=ItemIconSheet.Count)throw new InvalidDataException("Item outside the icon sheet");
            all|=ItemIconSheet.Mask(id);
        }
        uint postcard=ItemIconSheet.Mask(Catalog.WritingPaper);
        uint sparse=ItemIconSheet.Mask(Catalog.Pear)|ItemIconSheet.Mask(1)|postcard;
        if(System.Numerics.BitOperations.PopCount(sparse)!=2)throw new InvalidDataException("Repeated art must share one tile");
        var rgba=new byte[512*256*4];
        TexturePixels.Resample(bytes,0,0,512,256,rgba,512,256);
        byte[] expected=TexturePixels.Encode(rgba,512,256,ItemIconSheet.Format);
        const uint last=1u<<31,skipThirdBand=1u|(1u<<8)|(1u<<24)|last;
        foreach(uint mask in new[]{0u,postcard,last,sparse,skipThirdBand,all,uint.MaxValue}){
            using var stream=new IconStream(bytes);
            var sheet=new ItemIconSheet(stream,mask);
            if(sheet.SourceHash!=TexturePixels.Hash(bytes))throw new InvalidDataException("Pocket sheet identity changed");
            uint seen=0;
            byte[]? first=null;
            while(sheet.Next(out int icon) is byte[] pixels){
                first??=pixels;
                if(first!=pixels||(seen&(1u<<icon))!=0||pixels.Length!=ItemIconSheet.TileBytes)
                    throw new InvalidDataException("Pocket tile must reuse one buffer and visit each icon once");
                seen|=1u<<icon;
                // RGB5A3 is tiled in 4x4 blocks of 32 bytes.
                for(int row=0;row<16;row++){
                    int offset=((icon/8*16+row)*8+icon%8)*512;
                    if(!pixels.AsSpan(row*512,512).SequenceEqual(expected.AsSpan(offset,512)))
                        throw new InvalidDataException("Pocket tile changed GX pixels: "+icon);
                }
            }
            if(seen!=mask)throw new InvalidDataException("Pocket tiles do not match visible item demand");
            const int bandBytes=ItemIconSheet.Columns*ItemIconSheet.TileBytes;
            if((mask==postcard||mask==last)&&(stream.Seeks!=0||stream.BytesRead!=bytes.Length))
                throw new InvalidDataException("A single pocket icon should load during the hash pass");
            if(mask==uint.MaxValue&&(stream.Seeks!=1||stream.BytesRead!=bytes.Length+3*bandBytes))
                throw new InvalidDataException("The full pocket sheet should reread only three consecutive bands");
            if(mask==skipThirdBand&&(stream.Seeks!=2||stream.BytesRead!=bytes.Length+2*bandBytes))
                throw new InvalidDataException("Sparse pocket icons should skip the unused band");
        }
    }

    internal static void Run(string root)
    {
        ModelTextureMips.Validate(Path.Combine(root,"out/disc"));
        AuthoredVillagerModels.ValidateSources(root);
        ModelMemoryCooker.Validate(root);ModelMemoryCooker.Buildings(root,true);
        var records=new List<object>();int models=0,buildingVertexColorModels=0;
        var runtimeModels=DepotPackage.RuntimeModels(Path.Combine(root,"out/disc"));
        foreach(string filename in runtimeModels)
        {
            string path=Path.Combine(root,"out/disc",filename);
            byte[] bytes=File.ReadAllBytes(path);int Read(int at)=>checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at,4)));
            if(Read(0)!=0x444e444d||Read(4)!=3||Read(8)!=bytes.Length||Read(12)!=6)throw new InvalidDataException("Invalid model texture audit header");
            if(AuthoredVillagerModels.TryFile(Path.GetFileName(path),out string authoredName,out int authoredLod)){
                var authored=AuthoredVillagerModels.Inspect(bytes,authoredName,authoredLod);
                string authoredSha=Convert.ToHexString(SHA256.HashData(bytes));
                for(int i=0;i<authored.Textures.Length;i++){
                    var texture=authored.Textures[i];
                    records.Add(new{source="dvd:/"+Path.GetFileName(path)+"#texture="+i,sourceSha=authoredSha,width=texture.Width,height=texture.Height,levels=texture.Levels,format=Read(texture.Offset-8)>1?14:6,residentBytes=texture.Bytes,payloadSha=Convert.ToHexString(SHA256.HashData(bytes.AsSpan(texture.Offset,texture.Bytes))),policy="authored-whole-model-lod",lod=authoredLod});
                }
                models++;continue;
            }
            string stem=Path.GetFileNameWithoutExtension(path);int marker=stem.LastIndexOf("-tex",StringComparison.Ordinal);int limit=marker<0?256:int.Parse(stem.Substring(marker+4));
            string model=marker<0?stem:stem.Substring(0,marker);
            if(model.EndsWith("-lod1",StringComparison.Ordinal)){
                model=model.Substring(0,model.Length-5);
                if(limit!=128||!ModelLodCooker.Species.Contains(model,StringComparer.Ordinal))throw new InvalidDataException("Invalid geometric LOD texture variant: "+path);
            }
            TexturePolicy.ModelEdge(model,(TextureResolution)limit);
            if(model.EndsWith("-door",StringComparison.Ordinal)||model.EndsWith("-floor",StringComparison.Ordinal)||model.StartsWith("interior-",StringComparison.Ordinal))limit=64;
            if(TexturePolicy.IsVillagerModel(model))limit=Math.Min(limit,128);
            int start=Read(16+3*16+4),length=Read(16+3*16+8),count=Read(start),at=start+4;
            string sourceSha=Convert.ToHexString(SHA256.HashData(bytes));
            if(stem.EndsWith(TexturePolicy.BuildingVertexColorSuffix,StringComparison.Ordinal)){
                if(count!=0||length!=4)throw new InvalidDataException("Texture-free building contains texture data: "+path);
                buildingVertexColorModels++;
                records.Add(new{source="dvd:/"+Path.GetFileName(path),sourceSha,residentBytes=0,policy="building-vertex-colors"});
                continue;
            }
            for(int i=0;i<count;i++)
            {
                int width=Read(at),height=Read(at+4),levels=Read(at+8),size=Read(at+24);at+=28;
                if(width<4||height<4||width>limit||height>limit||size<0||at+size>start+length)throw new InvalidDataException("Model texture exceeds selected resolution: "+path);
                bool streamed=TexturePolicy.IsVillagerModel(model)&&marker>=0;
                if(streamed!=(Read(112)==ModelTextureMips.Marker))throw new InvalidDataException("Unexpected streaming marker: "+path);
                int expectedLevels=streamed?1:Math.Min(width,height)>=8?2:1;
                if(levels!=expectedLevels)throw new InvalidDataException("Model texture must carry base plus one half-size mip when dimensions allow: "+path);
                records.Add(new{source="dvd:/"+Path.GetFileName(path)+"#texture="+i,sourceSha,width,height,levels,format=Read(at-8)>1?14:6,residentBytes=size,payloadSha=Convert.ToHexString(SHA256.HashData(bytes.AsSpan(at,size)))});at+=size;
            }
            if(at!=start+length)throw new InvalidDataException("Model texture section trailing bytes");models++;
        }
        foreach(string model in VillagerAppearance.Models.Where(model=>!VillagerAuthoredModels.Contains(model)))foreach(int edge in new[]{64,128}){
            string name=ModelTextureMips.PageName(model,edge);
            byte[] page=File.ReadAllBytes(Path.Combine(root,"out/disc",name));
            records.Add(new{source="dvd:/"+name,width=edge,height=edge,levels=1,format=page.Length==edge*edge/2?14:6,bytes=page.Length,payloadSha=Convert.ToHexString(SHA256.HashData(page)),policy=page.Length==edge*edge/2?"optional-villager-cmpr":"optional-villager-rgba8"});
        }
        foreach(string path in Directory.GetFiles(Path.Combine(root,"out/disc"),"*.dndtex").Order())
        {
            byte[] bytes=File.ReadAllBytes(path);TexturePixels.Validate(bytes);int width=TexturePixels.Width(bytes),height=TexturePixels.Height(bytes);
            string filename=Path.GetFileName(path);
            int waterRole=WaterTextureCatalog.IndexOfDiscName(Path.GetFileName(path));
            if(waterRole>=0){
                WaterTextureCatalog.Validate(bytes,waterRole);
                string source=WaterTextureCatalog.Source(waterRole);
                records.Add(new {
                    source="dvd:/"+WaterTextureCatalog.DiscName(waterRole),artistSource=source,
                    sourceSha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,source)))),
                    width,height,format=WaterTextureCatalog.NativeFormat(waterRole),levels=1,
                    residentBytes=WaterTextureCatalog.NativeBytes(waterRole),
                    payloadSha=Convert.ToHexString(SHA256.HashData(bytes)),policy="shared-optional-water-map-repeat-v1"
                });continue;
            }
            if(Path.GetFileName(path).StartsWith("splash-",StringComparison.Ordinal)){
                if(width!=512||height!=256||TexturePixels.Int(bytes,8)!=4||bytes.Length!=32+SplashAssets.Bytes)throw new InvalidDataException("Splash texture exceeds one-shot RGB565 budget");
                records.Add(new{source="dvd:/"+Path.GetFileName(path),sourceSha=Convert.ToHexString(SHA256.HashData(bytes)),width,height,contentWidth=384,contentHeight=256,residentBytes=SplashAssets.Bytes,policy="private-one-shot-no-cache"});continue;
            }
            if(Path.GetFileName(path).StartsWith("floor-",StringComparison.Ordinal)||Path.GetFileName(path)=="cliff-soil.dndtex"||Path.GetFileName(path)==PathAssets.DiscName){
                if(filename.StartsWith("floor-",StringComparison.Ordinal)&&(width>64||height>64))
                    throw new InvalidDataException("Floor exceeds 64 pixels: "+filename);
                string policy=Path.GetFileName(path) switch {
                    PathAssets.DiscName=>"path64-mip2-repeat-demand-evict-v2",
                    NeutralFloorAssets.PreviewTexture=>"floor64-mip2-repeat-tinted-preview-v2",
                    FloorTexture.Outdoor32File=>"floor32-mip2-repeat-tinted",
                    "cliff-soil.dndtex"=>"cliff-soil-mip2-repeat-clamp-v1",
                    _=>"floor-indoor-native"
                };
                byte[] native=FloorTexture.Prepare(bytes);
                if(filename is NeutralFloorAssets.PreviewTexture or FloorTexture.Outdoor32File or PathAssets.DiscName){
                    if(TexturePixels.Int(bytes,24)!=2||!ReferenceEquals(bytes,native))throw new InvalidDataException("Ground/path package must match its two-level runtime upload without trimming: "+filename);
                }
                records.Add(new{source="dvd:/"+Path.GetFileName(path),sourceSha=Convert.ToHexString(SHA256.HashData(bytes)),width,height,runtimeWidth=TexturePixels.Width(native),runtimeHeight=TexturePixels.Height(native),format=TexturePixels.Int(native,8),levels=TexturePixels.Int(native,24),residentBytes=native.Length-32,policy});continue;
            }
            if(Path.GetFileName(path).StartsWith("dropped-",StringComparison.Ordinal)){
                string stem=Path.GetFileNameWithoutExtension(path);
                if(!DroppedItemAssets.Names.Contains(stem))throw new InvalidDataException("Unrecognized dropped-item texture: "+stem);
                if(width!=64||height!=64||TexturePixels.Int(bytes,8)!=5||TexturePixels.Int(bytes,24)!=7||bytes.Length!=11008)
                    throw new InvalidDataException("Dropped-item texture violates native budget: "+stem);
                records.Add(new{
                    source="dvd:/"+Path.GetFileName(path),
                    sourceSha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,"assets/textures/items",stem+".png")))),
                    width,height,format=5,levels=7,residentBytes=bytes.Length-32,
                    payloadSha=Convert.ToHexString(SHA256.HashData(bytes)),
                    policy="dropped-item-rgb5a3-alpha-weighted-mips-clamp-trilinear"
                });continue;
            }
            if(Path.GetFileName(path)==BrandTextureAssets.DiscName){
                if(width!=BrandTextureAssets.Width||height!=BrandTextureAssets.Height||TexturePixels.Int(bytes,8)!=5||
                   TexturePixels.Int(bytes,24)!=0||TexturePixels.Int(bytes,28)!=0||bytes.Length!=32+BrandTextureAssets.PixelBytes)
                    throw new InvalidDataException("Title logo violates its 256x128 RGB5A3 atlas budget");
                records.Add(new{
                    source="dvd:/"+BrandTextureAssets.DiscName,
                    sourceSha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,"assets/textures/branding/smalltown-forest-logo.png")))),
                    width,height,format=5,levels=1,pageWidth=128,pageHeight=128,pages=2,
                    residentBytes=BrandTextureAssets.PixelBytes,
                    payloadSha=Convert.ToHexString(SHA256.HashData(bytes)),
                    policy="shared-title-logo-rgb5a3-aspect-fit-release-before-gameplay"
                });continue;
            }
            if(filename=="gorditas-bold.dndtex"){
                byte[] metrics=File.ReadAllBytes(Path.ChangeExtension(path,"metrics"));
                if(width!=512||height!=256||TexturePixels.Int(bytes,8)!=2||bytes.Length!=32+128*1024||
                   metrics.Length!=784||!metrics.AsSpan(0,4).SequenceEqual("ATF3"u8))
                    throw new InvalidDataException("Gorditas must use the 128 KiB IA4 atlas and ATF3 metrics");
                var occupied=new bool[width*height];
                for(int at=16;at<metrics.Length;at+=8){
                    int page=metrics[at],x=metrics[at+1],y=metrics[at+2],w=metrics[at+3],h=metrics[at+4];
                    if(page>=8||x+w>128||y+h>128)throw new InvalidDataException("Glyph crosses an atlas page");
                    for(int row=y;row<y+h;row++)for(int col=x;col<x+w;col++){
                        int px=page%4*128+col,py=page/4*128+row,pixel=py*width+px;
                        int texel=bytes[32+(py/4*64+px/8)*32+py%4*8+px%8];
                        if(occupied[pixel]||(texel&15)!=15||
                           ((row==y||row==y+h-1||col==x||col==x+w-1)&&texel!=15))
                            throw new InvalidDataException("Overlapping glyphs or invalid IA4 filtering border");
                        occupied[pixel]=true;
                    }
                }
                if(HeadingAtlas.Slot(0,7)!=7)
                    throw new InvalidDataException("Variable headings must retain the full atlas");
                int mask=HeadingAtlas.MenuPages(metrics);
                var pages=Enumerable.Range(0,8).Where(i=>(mask&(1<<i))!=0).ToArray();
                if(pages.Length==0||pages.Length>3||pages.Length!=TextureAtlasStream.PageCount(mask))
                    throw new InvalidDataException("Fixed menu headings exceed the shared 48 KiB page budget");
                foreach(string title in HeadingAtlas.Tabs.Append(HeadingAtlas.Map).Append(HeadingAtlas.SaveQuit)){
                    foreach(char c in title){
                        int at=16+(c-32)*8;
                        if(metrics[at+3]==0||metrics[at+4]==0)continue;
                        int page=metrics[at],slot=HeadingAtlas.Slot(mask,page);
                        if((uint)slot>=pages.Length||pages[slot]!=page)
                            throw new InvalidDataException("Heading page mismatch for "+title);
                    }
                }
                records.Add(new{source="dvd:/"+filename,width,height,format=2,levels=1,pageWidth=128,pageHeight=128,
                    pages=8,residentBytes=bytes.Length-32,payloadSha=Convert.ToHexString(SHA256.HashData(bytes))});
                continue;
            }
            bool atlas=filename=="item-icons.dndtex"||filename.StartsWith("picker-",StringComparison.Ordinal)||filename=="saving-card.dndtex";
            if(atlas){
                var rgba=new byte[width*height*4];
                TexturePixels.Resample(bytes,0,0,width,height,rgba,width,height);
                if(!TexturePixels.Encode(rgba,width,height,5).AsSpan().SequenceEqual(bytes.AsSpan(32)))
                    throw new InvalidDataException("Noncanonical RGB5A3 atlas: "+filename);
            }
            if(filename=="item-icons.dndtex")CheckPocketIcons(bytes);
            records.Add(new{source="dvd:/"+Path.GetFileName(path),sourceSha=Convert.ToHexString(SHA256.HashData(bytes)),width,height,
                pageWidth=atlas?Math.Min(128,width):TexturePixels.FitWidth(width,height),pageHeight=atlas?Math.Min(128,height):TexturePixels.FitHeight(width,height),
                pages=atlas?((width+127)/128)*((height+127)/128):1});
        }
        for(int i=0;i<WaterTextureCatalog.Count;i++)if(!File.Exists(Path.Combine(root,"out/disc",WaterTextureCatalog.DiscName(i))))
            records.Add(new{source="generated:water-"+WaterTextureCatalog.Role(i),width=WaterTextureCatalog.Edge(i),height=WaterTextureCatalog.Edge(i),format=WaterTextureCatalog.NativeFormat(i),levels=1,residentBytes=WaterTextureCatalog.NativeBytes(i),policy="shared-procedural-water-map-repeat-v1"});
        byte[] treeDetail=LowPolyTree.DetailTexture();TexturePixels.Validate(treeDetail);
        records.Add(new{source="generated:tree-detail-noise-v1",sourceSha=Convert.ToHexString(SHA256.HashData(treeDetail)),width=TexturePixels.Width(treeDetail),height=TexturePixels.Height(treeDetail),format=TexturePixels.Int(treeDetail,8),levels=TexturePixels.Int(treeDetail,24),residentBytes=treeDetail.Length-32,policy="shared-all-tree-species-seasons-repeat-trilinear"});
        byte[] uiGrain=LowPolyTree.DetailTexture(UiNoiseSettings.DefaultPercent,uniform:true);
        records.Add(new{source="generated:ui-bubble-noise-v2",sourceSha=Convert.ToHexString(SHA256.HashData(uiGrain)),width=TexturePixels.Width(uiGrain),height=TexturePixels.Height(uiGrain),format=TexturePixels.Int(uiGrain,8),levels=TexturePixels.Int(uiGrain,24),residentBytes=uiGrain.Length-32,policy="shared-ui-uniform-position-repeat-rgb-only-session-intensity"});
        if(models+buildingVertexColorModels!=runtimeModels.Count)throw new InvalidDataException("Incomplete runtime model audit");
        if(buildingVertexColorModels!=BuildingCatalog.Count*7)throw new InvalidDataException("Expected texture-free models for all building parts");
        string originals=Path.Combine(root,"out/floor-sources.json");if(File.Exists(originals))records.Add(new{floorSourceProvenance=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(originals))});
        File.WriteAllLines(Path.Combine(root,"out/runtime-payload.txt"),DepotPackage.Payload(Path.Combine(root,"out/disc")));
        File.WriteAllText(Path.Combine(root,"out/texture-audit.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"Texture audit: {models} imported variants; generated villager atlases capped at 128px, authored bundles retain sampled maps and mip levels, floors and doors capped at 64px; generated trees share {LowPolyTree.DetailBytes} native texture bytes");
    }
}
