using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AnimalTown;

internal static class DepotPackageChecks
{
    internal static void Run(string sourceRoot)
    {
        string root=Path.Combine(Path.GetTempPath(),"animaltown-depot-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        int checks=0;
        void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
        void Reject(Action action,string message){bool refused=false;try{action();}catch(InvalidDataException){refused=true;}Check(refused,message);}
        try{
            const string commit="0123456789abcdef0123456789abcdef01234567",version="1.2.3";
            string digest=new('A',64),disc=Path.Combine(root,"out/disc"),native=Path.Combine(root,"out/native-depot"),notices=Path.Combine(root,"out/depot-notices");
            Directory.CreateDirectory(disc);Directory.CreateDirectory(Path.Combine(native,"source"));Directory.CreateDirectory(notices);
            const string summary="A villager says \"hello\".";
            const string noticeMarkdown="## Villagers\n- A villager says **\"hello\"**.";
            var releaseHistory=new[]{new{version="1.2.2",summary,noticeMarkdown}};
            File.WriteAllText(Path.Combine(root,"out/version.json"),JsonSerializer.Serialize(new{commit,version,summary,noticeMarkdown,releaseHistory}));
            DepotPackage.Prepare(root,commit,version,digest,3,commit.Substring(0,12));
            string buildInfo=File.ReadAllText(Path.Combine(root,"out/BuildInfo.cs"));
            Check(buildInfo.Contains("ReleaseSummary="+JsonSerializer.Serialize(summary)+";",StringComparison.Ordinal),"console identity embeds the release summary as a literal");
            Check(buildInfo.Contains("ReleaseNoticeMarkdown="+JsonSerializer.Serialize(noticeMarkdown)+";",StringComparison.Ordinal),"console identity embeds formatted release notes separately");
            Check(buildInfo.Contains("new ReleasePost(\"1.2.2\","+JsonSerializer.Serialize(summary)+","+JsonSerializer.Serialize(noticeMarkdown)+")",StringComparison.Ordinal),"earlier release posts retain their version, text and formatting");
            File.WriteAllText(Path.Combine(root,"out/build-revisions.txt"),$"Version: {version}\nGame source: {commit}\nSource digest: {digest}\nRuntime profile: 3\nDirty: False\n");
            var dol=new byte[288];void Big(int at,uint value)=>BinaryPrimitives.WriteUInt32BigEndian(dol.AsSpan(at),value);
            Big(0,256);Big(0x48,0x80003100);Big(0x90,32);Big(0xe0,0x80003100);File.WriteAllBytes(Path.Combine(native,"Game.dol"),dol);
            File.WriteAllText(Path.Combine(native,"Makefile"),"CFLAGS += -DDND_CAPTURE_LAUNCH_ARGUMENTS\n");File.WriteAllText(Path.Combine(native,"source/generated_program.c"),"dnd_launch_count();");
            DepotPackage.Receipt(root);
            using(var output=File.Create(Path.Combine(disc,"buildings.bin")))using(var writer=new BinaryWriter(output)){
                void Text(string s){writer.Write(s.Length);writer.Write(Encoding.ASCII.GetBytes(s));}
                writer.Write(0x424c4447);writer.Write(2);writer.Write(1);Text("cottage_small");writer.Write(4);
                foreach(int n in new[]{973,3092,1536,3584,666,717,2867,922,1229})writer.Write(n);
                writer.Write(1);writer.Write(2048);writer.Write(2048);writer.Write(0);
                foreach(string part in new[]{"exterior","door","floor","north","east","south","west"})Text("cottage-"+part);
            }
            var floor=new byte[FloorStrips.Records];void Little(int at,int n)=>BinaryPrimitives.WriteInt32LittleEndian(floor.AsSpan(at),n);
            Little(0,0x32525441);Little(4,1);Little(8,TerrainTiles.SurfaceCount);Little(12,1);Little(16,FloorTexture.Maximum);
            for(int i=0;i<TerrainTiles.SurfaceCount;i++){Little(20+i*20,1);Little(28+i*20,-1);Little(32+i*20,-1);Little(36+i*20,-1);}
            File.Copy(Path.Combine(sourceRoot,"assets/models/furniture/furniture.bin"),Path.Combine(disc,"furniture.bin"));
            foreach(string shopFile in new[]{"shop0.bin","shop1.bin","shop2.bin","shop3.bin","shops.rgb"})File.WriteAllBytes(Path.Combine(disc,shopFile),new byte[]{65,84,83,49});
            foreach(string season in new[]{"spring","summer","fall","winter"})File.WriteAllBytes(Path.Combine(disc,"floor-"+season+".bin"),floor);
            foreach(string name in DepotPackage.Payload(disc)){
                if(name is "default.dol" or "content.id" or "version.json"||name=="buildings.bin"||name.EndsWith(".bin",StringComparison.Ordinal))continue;
                string directory=name.EndsWith("-LICENSE.txt",StringComparison.Ordinal)||name is "THIRD-PARTY-NOTICES.txt" or "DEPOT-README.txt"?notices:disc;
                byte[] bytes=name=="opening.bnr"?new byte[6496]:name=="savebanner.rgb5a3"?new byte[6144]:name=="saveicon.rgb5a3"?new byte[2048]:Encoding.ASCII.GetBytes(name=="version.md"?version:name);
                if(name=="opening.bnr")bytes=DiscBannerFile.Create(new byte[6144],version);if(name=="runtime.cfg")bytes=new byte[]{3};
                File.WriteAllBytes(Path.Combine(directory,name),bytes);
            }
            for(int part=0;part<BuildingMemoryCatalog.Parts;part++)
                foreach(bool plain in new[]{false,true})
                    File.WriteAllBytes(Path.Combine(disc,TexturePolicy.BuildingModelFile(BuildingMemoryCatalog.Name(BuildingCatalog.Get(0),part),plain)),ModelTextureMipChecks.Fixture());
            ModelMemoryCooker.Buildings(root,false);
            ModelMemoryCooker.Buildings(root,true);
            // Startup admission is part of the real runtime payload. Generate
            // its catalog and coarse models from valid, checksum-bearing DNMD
            // fixtures rather than supplying a placeholder .bin or weakening
            // package validation for these new assets.
            foreach(string species in VillagerAppearance.Models.Where(species=>!VillagerAuthoredModels.Contains(species))){
                byte[] fixture=ModelTextureMipChecks.Fixture();
                File.WriteAllBytes(Path.Combine(disc,species+"-tex128.dndmodel"),fixture);
                File.WriteAllBytes(Path.Combine(disc,species+".dndmodel"),fixture);
            }
            foreach(string species in VillagerAuthoredModels.Names)for(int lod=0;lod<VillagerAuthoredModels.Levels(species);lod++){
                string source=VillagerAuthoredModels.SourceFile(species,lod),destination=Path.Combine(root,source);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);File.Copy(Path.Combine(sourceRoot,source),destination);
            }
            AuthoredVillagerModels.Cook(root);
            ModelEyes.Apply(root);
            Check(File.ReadAllBytes(Path.Combine(disc,TintPalette.FileName)).All(b=>b==0),"No implicit villager palettes");
            ModelLodCooker.CookAll(root);ModelTextureMips.Run(root,false);ModelMemoryCooker.Cook(root);ModelMemoryCooker.Validate(root);
            using(var image=WaterTextureArtChecks.Fixture(1))File.WriteAllBytes(Path.Combine(disc,WaterTextureCatalog.DiscName(1)),WaterTextureArt.Encode(image,1));
            Check(DepotPackage.Payload(disc).Contains(WaterTextureCatalog.DiscName(1)),"valid optional water artwork enters the closed payload");
            foreach(string unwanted in new[]{"animal-town-updater.dol","roots.pem","entropy.bin","sunshine-water.dndtex","water-unknown.dndtex","source.glb","other.DOL"})File.WriteAllText(Path.Combine(disc,unwanted),"must not ship");
            string[] models=DepotPackage.Payload(disc).Where(n=>n.EndsWith(".dndmodel",StringComparison.Ordinal)&&!n.Contains("-tex",StringComparison.Ordinal)).Select(n=>Path.GetFileNameWithoutExtension(n)!).ToArray();
            foreach(string model in models)foreach(int edge in new[]{512,1024,2048}){
                string name=model+"-tex"+edge+".dndmodel";
                File.WriteAllText(Path.Combine(disc,name),"stale oversized model");File.WriteAllText(Path.Combine(disc,name+".deps.json"),"stale cooking receipt");
                Check(!DepotPackage.Payload(disc).Contains(name),"oversized world/model variants are outside the runtime whitelist: "+name);
            }
            string otherVariant=Path.Combine(disc,"building-tex128.dndmodel"),otherHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(otherVariant)));
            string uiSheet=Path.Combine(disc,"item-icons.dndtex"),uiHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(uiSheet)));
            Check(ModelVariants.Prune(root)==models.Length*3&&ModelVariants.Prune(root)==0,"incremental/SkipAssets staging removes every oversized world/model package and is idempotent");
            Check(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(otherVariant)))==otherHash,"pruning preserves supported model variants byte-for-byte");
            Check(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(uiSheet)))==uiHash,"pruning preserves UI texture sheets byte-for-byte");
            Check(File.Exists(Path.Combine(disc,"source.glb")),"pruning never deletes artist source files");
            foreach(string model in models)foreach(int edge in new[]{512,1024,2048})
                Check(!File.Exists(Path.Combine(disc,model+"-tex"+edge+".dndmodel.deps.json")),"obsolete cooking receipts retire with their generated models");
            string music=Path.Combine(root,"assets/music"),bank=Path.Combine(disc,MusicBank.Name);
            Directory.CreateDirectory(music);
            File.WriteAllText(bank,"stale");
            MusicBank.Build(root);
            Check(!File.Exists(bank)&&!DepotPackage.Payload(disc).Contains(MusicBank.Name),"no bank without tracks");
            string song=Path.Combine(music,"fixture.atm");
            byte[] track=new byte[MusicTrack.Header+2048];
            "ATM1"u8.CopyTo(track);
            void Field(int at,uint value)=>BinaryPrimitives.WriteUInt32BigEndian(track.AsSpan(at),value);
            Field(4,1);Field(8,32000);Field(12,1);Field(16,1024);Field(20,2048);
            File.WriteAllBytes(song,track);
            Reject(()=>MusicBank.Build(root),"reject damaged music before staging");
            Field(24,MusicTrack.Checksum(track));
            File.WriteAllBytes(song,track);
            MusicBank.Build(root);
            "ATM2"u8.CopyTo(track);
            Field(28,173);
            Field(24,MusicTrack.Checksum(track));
            File.WriteAllBytes(song,track);
            MusicBank.Build(root);
            string zip=Path.Combine(root,"AnimalTown-1.2.3-depot.zip");DepotPackage.Build(root,zip);
            File.Delete(bank);
            Reject(()=>DepotPackage.Verify(root,zip),"reject a stale Depot bank");
            MusicBank.Build(root);
            string splitCandidate=Path.Combine(disc,"fox-tex128.dndmodel");byte[] originalCandidate=File.ReadAllBytes(splitCandidate);
            try{
                foreach(int marker in new[]{0x41544d31,0x41544d32}){
                    var marked=(byte[])originalCandidate.Clone();BinaryPrimitives.WriteInt32BigEndian(marked.AsSpan(112,4),marker);File.WriteAllBytes(splitCandidate,marked);
                    Reject(()=>ModelTextureMips.Validate(disc),"reject stale model metadata");
                }
            }finally{File.WriteAllBytes(splitCandidate,originalCandidate);}
            string page=Path.Combine(disc,ModelTextureMips.PageName("fox",64));
            byte[] pristine=File.ReadAllBytes(page);
            try{
                File.WriteAllBytes(page,new byte[pristine.Length]);
                Reject(()=>ModelTextureMips.Validate(disc),"reject mismatched mid mip");
            }finally{File.WriteAllBytes(page,pristine);}
            string orphan=Path.Combine(disc,"orphan-tex128-mip0.bin");File.WriteAllBytes(orphan,pristine);
            Reject(()=>ModelTextureMips.Validate(disc),"reject orphan mip");File.Delete(orphan);
            using(var archive=ZipFile.OpenRead(zip)){
                Check(archive.GetEntry("Games/AnimalTown/"+MusicBank.Name)?.Length==track.Length+16,"the music bank ships on SD");
                foreach(int edge in new[]{64,128})Check(archive.GetEntry("Games/AnimalTown/"+ModelTextureMips.PageName("fox",edge))?.Length==edge*edge*4,"independent mip in Depot");
                Check(archive.Entries.All(e=>e.FullName.StartsWith("Games/AnimalTown/",StringComparison.Ordinal)),"exact installed app directory");
                Check(archive.Entries.Count(e=>e.FullName.EndsWith(".dol",StringComparison.OrdinalIgnoreCase))==1,"exactly one playable executable");
                Check(archive.GetEntry("Games/AnimalTown/mbedTLS-LICENSE.txt")==null&&
                      archive.GetEntry("Games/AnimalTown/Jitterentropy-LICENSE.txt")==null,"standard packages omit the optional networking notices");
                Check(!archive.Entries.Any(e=>e.FullName.Contains("updater",StringComparison.Ordinal)||e.FullName.Contains("sunshine",StringComparison.Ordinal)||e.FullName.EndsWith(".pem",StringComparison.Ordinal)),"credentials, updater and retired assets are excluded");
                Check(archive.GetEntry("Games/AnimalTown/"+WaterTextureCatalog.DiscName(1))!=null&&archive.GetEntry("Games/AnimalTown/water-unknown.dndtex")==null,"only declared optional water maps ship in the real Depot archive");
                foreach(string species in new[]{"fox","bunny","giraffe","cat","hamster","spaniel"}){
                    Check(archive.GetEntry("Games/AnimalTown/"+species+"-tex128.dndmodel")!=null,"gameplay villager package is included: "+species);
                    Check(archive.GetEntry("Games/AnimalTown/"+species+"-lod1-tex128.dndmodel")!=null,"coarse villager package is included: "+species);
                }
                foreach(string species in VillagerAuthoredModels.Names){
                    for(int lod=0;lod<VillagerAuthoredModels.Levels(species);lod++){
                        string name=VillagerAuthoredModels.ModelFile(species,lod);var entry=archive.GetEntry("Games/AnimalTown/"+name);
                        Check(entry!=null,"authored LOD is included: "+name);
                        using var input=entry!.Open();using var bytes=new MemoryStream();input.CopyTo(bytes);
                        Check(bytes.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(disc,name))),"authored LOD bytes match the disc: "+name);
                    }
                    foreach(int edge in new[]{64,128})Check(archive.GetEntry("Games/AnimalTown/"+ModelTextureMips.PageName(species,edge))==null,"authored LOD has no interchangeable atlas page");
                }
                Check(!archive.Entries.Any(e=>ModelVariants.Oversized(e.FullName)),"all oversized world/model variants are excluded from the standalone package");
                var memoryEntry=archive.GetEntry("Games/AnimalTown/"+ModelMemoryCooker.DiscName);Check(memoryEntry!=null&&memoryEntry.Length==16+ModelMemoryCatalog.Count*ModelMemoryCatalog.Stride,"package-bound startup memory catalog is included");
                Check(archive.GetEntry("Games/AnimalTown/"+ModelMemoryCooker.AuthoredDiscName)?.Length==8+8*VillagerAuthoredModels.TotalLevels,"all authored LOD memory plans are included");
            }
            File.WriteAllText(Path.Combine(disc,"mbedTLS-LICENSE.txt"),"mbedTLS fixture");
            Reject(()=>DepotPackage.Payload(disc),"reject a partial set of networking notices");
            File.WriteAllText(Path.Combine(disc,"Jitterentropy-LICENSE.txt"),"Jitterentropy fixture");
            Reject(()=>DepotPackage.Payload(disc),"reject a networking installation without trust roots");
            File.WriteAllText(Path.Combine(disc,"online-roots.pem"),"trust root fixture");File.WriteAllText(Path.Combine(disc,"online-roots.txt"),"root provenance fixture");
            var networkingNotices=new[]{"mbedTLS-LICENSE.txt","Jitterentropy-LICENSE.txt","online-roots.pem","online-roots.txt"};
            foreach(string name in networkingNotices)File.Copy(Path.Combine(disc,name),Path.Combine(notices,name));
            string pairingZip=Path.Combine(root,"pairing-depot.zip");
            DepotPackage.Build(root,pairingZip);
            using(var archive=ZipFile.OpenRead(pairingZip)){
                Check(networkingNotices.All(name=>archive.GetEntry("Games/AnimalTown/"+name)!=null),"pairing packages include both native networking notices");
            }
            Reject(()=>DepotPackage.Verify(root,zip),"pairing disc requires pairing notices in its Depot package");
            foreach(string name in networkingNotices)File.Delete(Path.Combine(disc,name));
            // Fresh PowerShell processes can serialize hashtable properties in
            // another order. Equal snapshots remain equal; new fields do not.
            string versionFile=Path.Combine(root,"out/version.json");
            File.WriteAllText(versionFile,JsonSerializer.Serialize(new{version,commit,summary,noticeMarkdown,releaseHistory}));
            DepotPackage.Verify(root,zip);Check(true,"version metadata object order does not change the source snapshot");
            File.WriteAllText(versionFile,JsonSerializer.Serialize(new{commit,version,summary,noticeMarkdown,releaseHistory,mainCommit="another snapshot"}));
            Reject(()=>DepotPackage.Verify(root,zip),"version snapshot differences are still rejected");
            File.WriteAllText(versionFile,JsonSerializer.Serialize(new{commit,version,summary,noticeMarkdown,releaseHistory}));
            void Mutated(string entry,byte[]? bytes=null,int? attributes=null){
                string changed=Path.Combine(root,"bad.zip");File.Copy(zip,changed,true);
                using(var archive=ZipFile.Open(changed,ZipArchiveMode.Update)){
                    archive.GetEntry(entry)?.Delete();var item=archive.CreateEntry(entry);if(attributes.HasValue)item.ExternalAttributes=attributes.Value;
                    using var output=item.Open();output.Write(bytes??new byte[]{1});
                }
                Reject(()=>DepotPackage.Verify(root,changed),"reject malformed package: "+entry);
            }
            Mutated("../outside");Mutated("/Games/AnimalTown/default.dol");Mutated("games/animaltown/extra.txt");Mutated("Games/AnimalTown/DEFAULT.DOL");
            Mutated("Games/AnimalTown/other.dol");Mutated("Games/AnimalTown/wordmark.dndtex");Mutated("Games/AnimalTown/version.md",Encoding.ASCII.GetBytes("1.2.4"));
            Mutated("Games/AnimalTown/"+BuildingMemoryCatalog.FileName);
            Mutated("Games/AnimalTown/"+ModelMemoryCooker.DiscName);
            foreach(string species in ModelLodCooker.Species)Mutated("Games/AnimalTown/"+species+"-lod1-tex128.dndmodel");
            foreach(string file in AuthoredVillagerModels.Files())Mutated("Games/AnimalTown/"+file);
            Mutated("Games/AnimalTown/"+ModelMemoryCooker.AuthoredDiscName);
            // An attacker or stale packaging step can recompute the ZIP's own
            // manifest. It still cannot remove an authored LOD or replace its
            // UVs while claiming the same disc/source identity.
            foreach(bool remove in new[]{true,false}){
                string changed=Path.Combine(root,"bad-authored.zip"),name=VillagerAuthoredModels.ModelFile("raccoon",1);File.Copy(zip,changed,true);
                using(var archive=ZipFile.Open(changed,ZipArchiveMode.Update)){
                    archive.GetEntry("Games/AnimalTown/"+name)!.Delete();
                    var entry=archive.GetEntry("Games/AnimalTown/depot-package.json")!;
                    System.Text.Json.Nodes.JsonNode manifest;
                    using(var input=entry.Open())manifest=System.Text.Json.Nodes.JsonNode.Parse(input)!;
                    if(remove)manifest["Files"]!.AsObject().Remove(name);
                    else{
                        byte[] bytes=File.ReadAllBytes(Path.Combine(disc,name));
                        int mesh=BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(36)),size=BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(40));
                        bytes[mesh+48+24]^=1;
                        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(44),ModelMemoryPlan.Hash(bytes,mesh,size));
                        using(var output=archive.CreateEntry("Games/AnimalTown/"+name).Open())output.Write(bytes);
                        manifest["Files"]![name]=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    }
                    entry.Delete();using var metadata=archive.CreateEntry("Games/AnimalTown/depot-package.json").Open();metadata.Write(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
                }
                Reject(()=>DepotPackage.Verify(root,changed),remove?"self-consistent manifest cannot omit an authored LOD":"self-consistent manifest cannot substitute authored UVs");
            }
            string understatedCatalog=Path.Combine(root,"understated-authored-memory.zip");File.Copy(zip,understatedCatalog,true);
            using(var archive=ZipFile.Open(understatedCatalog,ZipArchiveMode.Update)){
                string name=ModelMemoryCooker.AuthoredDiscName;byte[] bytes=File.ReadAllBytes(Path.Combine(disc,name));
                int peak=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12),peak-ModelMemoryPlan.LoadGuardBytes);
                archive.GetEntry("Games/AnimalTown/"+name)!.Delete();
                using(var output=archive.CreateEntry("Games/AnimalTown/"+name).Open())output.Write(bytes);
                var entry=archive.GetEntry("Games/AnimalTown/depot-package.json")!;
                System.Text.Json.Nodes.JsonNode manifest;
                using(var input=entry.Open())manifest=System.Text.Json.Nodes.JsonNode.Parse(input)!;
                manifest["Files"]![name]=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                entry.Delete();using var metadata=archive.CreateEntry("Games/AnimalTown/depot-package.json").Open();metadata.Write(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
            }
            Reject(()=>DepotPackage.Verify(root,understatedCatalog),"self-consistent manifest cannot understate authored LOD memory admission");
            Mutated("Games/AnimalTown/"+WaterTextureCatalog.DiscName(1));Mutated("Games/AnimalTown/water-unknown.dndtex");
            // Even a self-consistent manifest must retain the same optional art
            // as the ISO; removing it cannot silently select a different look.
            string withoutWater=Path.Combine(root,"without-water.zip");File.Copy(zip,withoutWater);
            using(var archive=ZipFile.Open(withoutWater,ZipArchiveMode.Update)){
                string name=WaterTextureCatalog.DiscName(1);archive.GetEntry("Games/AnimalTown/"+name)!.Delete();
                var entry=archive.GetEntry("Games/AnimalTown/depot-package.json")!;
                System.Text.Json.Nodes.JsonNode manifest;
                using(var input=entry.Open())manifest=System.Text.Json.Nodes.JsonNode.Parse(input)!;
                manifest["Files"]!.AsObject().Remove(name);entry.Delete();
                using var output=archive.CreateEntry("Games/AnimalTown/depot-package.json").Open();output.Write(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
            }
            Reject(()=>DepotPackage.Verify(root,withoutWater),"manifested missing optional art still rejects ISO/Depot mismatch");
            foreach(string model in models)foreach(int edge in new[]{512,1024,2048})Mutated("Games/AnimalTown/"+model+"-tex"+edge+".dndmodel");
            Mutated("Games/AnimalTown/link",attributes:unchecked((int)0xa1ff0000));
            Mutated("Games/AnimalTown/opening.bnr",new byte[6496]);Mutated("Games/AnimalTown/depot-package.json",Encoding.ASCII.GetBytes("{}"));
            string runtimeZip=zip;zip=Path.Combine(root,"with-reports.zip");File.Copy(runtimeZip,zip);
            var reportFiles=new Dictionary<string,byte[]>{
                {"BUILD.txt",Encoding.UTF8.GetBytes("release build report")},
                {"terrain-materials-mips-auto.png",new byte[]{137,80,78,71,13,10,26,10}},
                {"terrain-materials-water-river-legacy-frozen-b.png",new byte[]{137,80,78,71,13,10,26,10,1}},
                {"terrain-materials-report.json",JsonSerializer.SerializeToUtf8Bytes(new{scenario="terrain-materials",passed=true})},
                {"terrain-materials-build.json",JsonSerializer.SerializeToUtf8Bytes(new{commit,version})}
            };
            reportFiles.Add("daylight-build.json",JsonSerializer.SerializeToUtf8Bytes(new{commit,version}));
            foreach(string name in new[]{"build","smoothing-aa-option","options-title-options","options-title-options-load","unsupported-title-options-unsupported"})
                reportFiles.Add("video-options-"+name+".json",JsonSerializer.SerializeToUtf8Bytes(new{commit,version,passed=true}));
            foreach(string name in new[]{"smoothing-aa-initial-home","smoothing-aa-menu-on","smoothing-aa-menu-off","smoothing-aa-menu-restored","smoothing-aa-576p-rejected","options-options-restored","options-options-delete-default","unsupported-options-unsupported"})
                reportFiles.Add("video-options-"+name+".png",new byte[]{137,80,78,71,13,10,26,10});
            reportFiles.Add("scenarios/jobs/jobs-delivery-result.png",new byte[]{137,80,78,71,13,10,26,10});
            reportFiles.Add("scenarios/jobs/jobs-delivery-state.json",JsonSerializer.SerializeToUtf8Bytes(new{mode="delivery",passed=true}));
            reportFiles.Add("scenarios/villager-visuals/visuals-world-0-11.png",new byte[]{137,80,78,71,13,10,26,10});
            reportFiles.Add("scenarios/villager-visuals/villager-visuals-report.json",JsonSerializer.SerializeToUtf8Bytes(new{scenario="villager-visuals",passed=true}));
            reportFiles.Add("scenarios/winter-memory/winter-memory.json",JsonSerializer.SerializeToUtf8Bytes(new{scenario="winter-memory",passed=true}));
            reportFiles.Add("scenarios/winter-memory/winter-memory-build.json",JsonSerializer.SerializeToUtf8Bytes(new{commit,version}));
            foreach(string state in new[]{"on","off","restored"})for(int cycle=0;cycle<3;cycle++)
                reportFiles.Add("scenarios/winter-memory/winter-clouds-"+state+"-"+cycle+".png",new byte[]{137,80,78,71,13,10,26,10});
            reportFiles.Add("scenarios/online/online-play-report.json",JsonSerializer.SerializeToUtf8Bytes(new{scenario="online-play",passed=true,physical_hardware=false}));
            foreach(string phase in new[]{"noon","dawn","dusk","night"}){
                reportFiles.Add("daylight-"+phase+"-report.json",JsonSerializer.SerializeToUtf8Bytes(new{passed=true}));
                foreach(string shot in new[]{"a","b"})reportFiles.Add("daylight-"+phase+"-"+shot+".png",new byte[]{137,80,78,71,13,10,26,10});
            }
            var reportHashes=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(var pair in reportFiles)reportHashes.Add(pair.Key,Convert.ToHexString(SHA256.HashData(pair.Value)).ToLowerInvariant());
            var reportManifest=new{schema=1,commit,version,files=reportHashes};
            using(var archive=ZipFile.Open(zip,ZipArchiveMode.Update)){
                foreach(var pair in reportFiles){using var output=archive.CreateEntry("release/"+pair.Key).Open();output.Write(pair.Value);}
                using(var output=archive.CreateEntry("release/manifest.json").Open())output.Write(JsonSerializer.SerializeToUtf8Bytes(reportManifest));
            }
            DepotPackage.Verify(root,zip);Check(true,"terrain PNGs and exact build/report JSON names pass the release report whitelist");
            using(var original=ZipFile.OpenRead(runtimeZip))using(var bundled=ZipFile.OpenRead(zip)){
                Check(original.Entries.Select(e=>e.FullName).Order(StringComparer.Ordinal).SequenceEqual(bundled.Entries.Where(e=>e.FullName.StartsWith("Games/AnimalTown/",StringComparison.Ordinal)).Select(e=>e.FullName).Order(StringComparer.Ordinal)),"release evidence does not add installed app files");
                foreach(var entry in original.Entries){
                    using var before=entry.Open();using var after=bundled.GetEntry(entry.FullName)!.Open();
                    Check(SHA256.HashData(before).SequenceEqual(SHA256.HashData(after)),"release evidence preserves runtime entry bytes: "+entry.FullName);
                }
            }
            // Supply a correct hash and manifest entry, so these failures test
            // the report allowlist rather than merely an untracked ZIP entry.
            void UnsupportedReport(string name){
                string changed=Path.Combine(root,"bad-report.zip");File.Copy(zip,changed,true);
                byte[] bytes=Encoding.UTF8.GetBytes("not authorized supplementary content");
                var hashes=new SortedDictionary<string,string>(reportHashes,StringComparer.Ordinal){[name]=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()};
                using(var archive=ZipFile.Open(changed,ZipArchiveMode.Update)){
                    using(var output=archive.CreateEntry("release/"+name).Open())output.Write(bytes);
                    archive.GetEntry("release/manifest.json")!.Delete();
                    using var manifestOutput=archive.CreateEntry("release/manifest.json").Open();manifestOutput.Write(JsonSerializer.SerializeToUtf8Bytes(new{schema=1,commit,version,files=hashes}));
                }
                Reject(()=>DepotPackage.Verify(root,changed),"reject manifested unsupported report: "+name);
            }
            foreach(string name in new[]{"terrain-materials.png","terrain-materials-Frame.png","terrain-materials-frame.PNG","terrain-materials-unlisted.json","terrain-materials-source.cs","terrain-materials-frame.png/source.py","scenarios/terrain-materials/frame.png"})UnsupportedReport(name);
            foreach(string name in new[]{"daylight-noon.py","daylight-noon-a.PNG","daylight-Night-a.png","daylight-midnight-a.png","daylight-night-extra.json","daylight-night-extra.png","daylight-build.json/source.py","daylight/night-a.png"})UnsupportedReport(name);
            foreach(string name in new[]{"video-options-extra.json","video-options-smoothing-extra.json","video-options-build.py","video-options-smoothing-source.cs","video-options-smoothing-aa-menu-on.PNG","video-options-smoothing-aa-menu-on.png.cs","video-options-unknown-frame.png","video-options-build.json/source.py","video-options/smoothing/frame.png"})UnsupportedReport(name);
            foreach(string name in new[]{"source.cs","frame.png","winter-memory.log","winter-clouds-off-3.png","winter-clouds-off-0.PNG","winter-memory.json/source.py","../winter-memory.json"})UnsupportedReport("scenarios/winter-memory/"+name);
            Mutated("release/BUILD.txt",Encoding.UTF8.GetBytes("corrupt report"));
            Mutated("release/terrain-materials-mips-auto.png",Encoding.UTF8.GetBytes("corrupt capture"));
            Mutated("release/daylight-night-a.png",Encoding.UTF8.GetBytes("corrupt night capture"));
            Mutated("release/video-options-smoothing-aa-menu-on.png",Encoding.UTF8.GetBytes("corrupt video capture"));
            Mutated("release/scenarios/winter-memory/winter-clouds-off-0.png",Encoding.UTF8.GetBytes("corrupt winter capture"));
            Mutated("release/animal-town-updater.dol");Mutated("release/source.cs");Mutated("release/scenarios/performance/source.py");
            Mutated("release/scenarios/performance/../bad.txt");Mutated("release/scenarios/performance/link.txt",attributes:unchecked((int)0xa1ff0000));
            Mutated("release/manifest.json",JsonSerializer.SerializeToUtf8Bytes(new{schema=1,commit=new string('b',40),version,files=reportManifest.files}));
            Mutated("release/manifest.json",JsonSerializer.SerializeToUtf8Bytes(new{schema=1,commit,version="1.2.4",files=reportManifest.files}));
            Mutated("release/manifest.json",new byte[1024*1024+1]);
            zip=runtimeZip;
            string changedDol=Path.Combine(native,"Game.dol");dol[256]=1;File.WriteAllBytes(changedDol,dol);
            Reject(()=>DepotPackage.Verify(root,zip),"stale app build receipt rejects another executable");
            Console.WriteLine($"{checks} Depot package checks passed: clean extraction, strict paths/case, closed payload, source identity and corruption rejection");
        }finally{Directory.Delete(root,true);}
    }
}
