using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnimalTown;
using DolphinDotNet.Imaging;

// Whole authored UV/material/texture bundles. Source exports stay untouched;
// staging normalizes Scene scale, native triangle winding and body lighting.
internal static class AuthoredVillagerModels
{
    internal sealed record TextureInfo(int Width,int Height,int Levels,int Bytes,int Offset);
    internal sealed record PackageInfo(int Vertices,int Triangles,TextureInfo[] Textures);
    private static int Int(byte[] b,int at)=>BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at,4));
    private static void Put(byte[] b,int at,int value)=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at,4),value);
    private static float Float(byte[] b,int at)
    {
        float value=BitConverter.Int32BitsToSingle(Int(b,at));
        return float.IsFinite(value)?value:throw new InvalidDataException("Nonfinite authored model value.");
    }
    private static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static byte[] ReadRequired(string directory,string file)
    {
        string path=Path.Combine(directory,file);
        if(!File.Exists(path))throw new InvalidDataException("Missing authored villager model: "+file);
        return File.ReadAllBytes(path);
    }
    private static bool Duck(string name)=>name==VillagerAuthoredModels.Shopkeeper;
    private static int Profile(string name)=>Duck(name)?VillagerAuthoredModels.ShopkeeperProfile:VillagerAuthoredModels.AppearanceIds[Array.IndexOf(VillagerAuthoredModels.Names,name)];
    private static int Edge(string name,int lod)=>Duck(name)?128>>Math.Max(0,lod-1):name=="axolotl"?256>>lod:lod==2?64:128;
    private static int Mips(string name,int lod)=>Duck(name)?6-Math.Max(0,lod-1):name=="raccoon"?3:2;

    internal static bool TryFile(string file,out string name,out int lod)
    {
        foreach(string candidate in VillagerAuthoredModels.Names){
            if(!Duck(candidate)&&file==candidate+".dndmodel"){name=candidate;lod=0;return true;}
            for(int level=0;level<VillagerAuthoredModels.Levels(candidate);level++)if(file==VillagerAuthoredModels.ModelFile(candidate,level)){
                name=candidate;lod=level;return true;
            }
        }
        name="";lod=-1;return false;
    }

    internal static IEnumerable<string> Files()
    {
        foreach(string name in VillagerAuthoredModels.Names){
            for(int lod=0;lod<VillagerAuthoredModels.Levels(name);lod++)yield return VillagerAuthoredModels.ModelFile(name,lod);
        }
    }

    internal static PackageInfo Inspect(byte[] package,string name,int lod,bool normalized=true)
    {
        if(!VillagerAuthoredModels.Contains(name)||(uint)lod>=VillagerAuthoredModels.Levels(name))throw new ArgumentOutOfRangeException(nameof(name));
        byte[][] sections=ModelLodCooker.Sections(package);
        if(package.AsSpan(112,48).IndexOfAnyExcept((byte)0)>=0)
            throw new InvalidDataException("Authored models must retain their v3 package without streamed-atlas metadata: "+name);
        byte[] trailer=ModelEyes.Trailer(package);
        if(trailer.Length!=EyeRecord.Length+(Duck(name)?0:ModelEyes.TintLength)||trailer[5]!=Profile(name))
            throw new InvalidDataException("Missing or mismatched authored eye/tint records: "+name);

        byte[] nodes=sections[0];int count=Int(nodes,0);
        if(count<2||nodes.Length!=4+count*108||Int(nodes,4)!=-1||
           Encoding.ASCII.GetString(nodes,8,64).TrimEnd('\0')!="Scene")
            throw new InvalidDataException("Authored models require one Scene normalization root.");
        for(int i=1;i<count;i++)if(Int(nodes,4+i*108)<0)throw new InvalidDataException("Authored model has an unparented node.");
        float rootScale=normalized?2:1;
        for(int i=0;i<10;i++){
            float expected=i==6?1:i>=7?rootScale:0;
            if(Float(nodes,72+i*4)!=expected)throw new InvalidDataException("Unexpected authored Scene transform.");
        }

        byte[] textures=sections[3];int edge=Edge(name,lod),levels=Mips(name,lod),at=4;
        int mapCount=normalized?1:2;
        if(Int(textures,0)!=mapCount)throw new InvalidDataException("Unexpected authored texture count.");
        var maps=new TextureInfo[mapCount];
        for(int i=0;i<maps.Length;i++){
            if(at>textures.Length-28)throw new InvalidDataException("Truncated authored texture descriptor.");
            int width=Int(textures,at),height=Int(textures,at+4),mips=Int(textures,at+8),size=Int(textures,at+24),expected=0;
            int filter=Int(textures,at+20);
            bool compressed=(filter&~1)==ModelTexture.Cmpr;
            for(int level=0;level<levels;level++)expected+=ModelTexture.LevelBytes(edge>>level,edge>>level,compressed);
            if(width!=edge||height!=edge||mips!=levels||size!=expected||at>textures.Length-28-size||
               Int(textures,at+12) is <0 or >2||Int(textures,at+16) is <0 or >2||(filter&~1)!=0&&(!normalized||!compressed))
                throw new InvalidDataException("Authored texture layout differs from its declared LOD: "+name+"/"+lod);
            maps[i]=new(width,height,mips,size,Int(package,68)+at+28);at+=28+size;
        }
        if(at!=textures.Length)throw new InvalidDataException("Authored texture section has trailing bytes.");
        byte[] materials=sections[2];int materialCount=Int(materials,0);
        if(materialCount<1||materials.Length!=4+materialCount*40)throw new InvalidDataException("Invalid authored v2 materials.");
        if(normalized)VillagerLighting.RequireLit(materials);
        for(int i=0;i<materialCount;i++){
            int start=4+i*40,texture=Int(materials,start+16),mode=Int(materials,start+20),twoSided=Int(materials,start+28),secondary=Int(materials,start+32),combiner=Int(materials,start+36);
            if(texture< -1||texture>=maps.Length||secondary< -1||secondary>=maps.Length||combiner is <0 or >2||
               ((combiner==0)!=(secondary==-1))||twoSided is <0 or >1||mode<0||(mode&~0x7ff)!=0||
               ((mode&0x7e0)!=0&&(mode&16)==0)||((mode&16)!=0&&((mode&4)==0||(mode&8)!=0))||
               ((mode&8)!=0&&(mode&4)==0)||((mode&4)!=0&&(mode&1)!=0))
                throw new InvalidDataException("Invalid authored material combiner.");
            foreach(int offset in new[]{0,4,8,12,24})if(Float(materials,start+offset) is <0 or >1)throw new InvalidDataException("Invalid authored material color/cutoff.");
        }
        byte[] meshes=sections[1];at=4;int vertices=0,triangles=0;
        for(int i=0;i<Int(meshes,0);i++){
            var mesh=new ModelMeshLayout(meshes,at,meshes.Length);
            if((uint)Int(meshes,at+8)>=materialCount||mesh.Skin<0||mesh.Stride!=32)
                throw new InvalidDataException("Expected a packed skinned villager mesh.");
            var data=new ModelVertices(meshes,mesh);
            for(int v=0;v<mesh.Vertices;v++){
                _=data.Position(v);_=data.Normal(v);
                var weights=data.Record(v)[28..];
                if(weights[0]+weights[1]+weights[2]+weights[3]!=255)
                    throw new InvalidDataException("Invalid authored skin weights.");
            }
            for(int k=0;k<mesh.Indices;k++)_=mesh.Index(meshes,k);
            vertices+=mesh.Vertices;triangles+=mesh.Indices/3;at=mesh.End;
        }
        if(at!=meshes.Length||vertices==0||Int(sections[4],0)==0||Int(sections[5],0)==0)throw new InvalidDataException("Incomplete authored geometry/rig/animations.");
        ValidateAnimationRoot(sections[5],count);
        if(Duck(name)){
            byte[] animations=sections[5];
            var clips=new HashSet<string>();
            for(int i=0,pos=4;i<Int(animations,0);i++){
                clips.Add(Encoding.ASCII.GetString(animations,pos,64).TrimEnd('\0'));
                pos+=72+Int(animations,pos+68);
            }
            if(!clips.Contains(ShopkeeperDuty.Idle)||!clips.Contains(ShopkeeperDuty.Walk))
                throw new InvalidDataException("Duck shopkeeper requires idle and walking animations.");
        }
        var bounds=ModelLodCooker.BindBounds(package);float multiplier=normalized?1:2;
        if(Math.Abs(bounds.Minimum.Y)>.00001f||Math.Abs((bounds.Maximum.Y-bounds.Minimum.Y)*multiplier-1)>.00001f||
           Math.Abs((bounds.Maximum.X-bounds.Minimum.X)*multiplier-(Duck(name)?ShopkeeperDuty.ModelWidth:VillagerCollision.ModelWidth(Profile(name))))>.00001f)
            throw new InvalidDataException("Authored model dimensions differ from the existing villager cylinder: "+name);
        var plan=ModelMemoryPlan.Estimate(package);
        if(plan.SharedBytes>ModelMemoryPlan.MaximumSharedBytes||plan.InstanceBytes>ModelMemoryPlan.MaximumInstanceBytes)
            throw new InvalidDataException("Authored model exceeds the native loader budget.");
        return new(vertices,triangles,maps);
    }

    private static void ValidateAnimationRoot(byte[] clips,int nodes)
    {
        int at=4;
        for(int clip=0;clip<Int(clips,0);clip++){
            if(at>clips.Length-72)throw new InvalidDataException("Truncated authored animation.");
            float duration=Float(clips,at+64);int length=Int(clips,at+68);at+=72;
            if(duration<=0||length<4||at>clips.Length-length)throw new InvalidDataException("Invalid authored animation bounds.");
            int end=at+length,tracks=Int(clips,at);at+=4;
            if(tracks<1||tracks>nodes*3)throw new InvalidDataException("Invalid authored animation tracks.");
            for(int track=0;track<tracks;track++){
                if(at>end-16)throw new InvalidDataException("Truncated authored animation track.");
                int node=Int(clips,at),property=Int(clips,at+4),mode=Int(clips,at+8),keys=Int(clips,at+12);at+=16;
                if(node<=0||node>=nodes||property is <0 or >2||mode is <0 or >2||keys<1)
                    throw new InvalidDataException("Authored animation must preserve the Scene normalization root.");
                int width=(property==1?4:3)*(mode==2?3:1);
                if(keys>(end-at)/(4+width*4))throw new InvalidDataException("Truncated authored animation keys.");
                float previous=-1;
                for(int key=0;key<keys;key++){
                    float time=Float(clips,at);at+=4;
                    if(time<0||time<=previous||time>duration)throw new InvalidDataException("Invalid authored animation time.");
                    previous=time;
                    for(int scalar=0;scalar<width;scalar++){Float(clips,at);at+=4;}
                }
            }
            if(at!=end)throw new InvalidDataException("Authored animation track has trailing bytes.");
        }
        if(at!=clips.Length)throw new InvalidDataException("Authored animation section has trailing bytes.");
    }

    private static void Cohort(string name,byte[][] packages,bool normalized)
    {
        byte[][] first=ModelLodCooker.Sections(packages[0]);byte[] trailer=ModelEyes.Trailer(packages[0]);
        for(int lod=0;lod<VillagerAuthoredModels.Levels(name);lod++){
            Inspect(packages[lod],name,lod,normalized);
            byte[][] sections=ModelLodCooker.Sections(packages[lod]);
            foreach(int section in new[]{4,5})if(!sections[section].SequenceEqual(first[section]))
                throw new InvalidDataException("Authored LODs must share the same nodes, skin and animation clips: "+name);
            byte[] baseline=first[0],nodes=sections[0];
            if(nodes.Length!=baseline.Length||Int(nodes,0)!=Int(baseline,0))throw new InvalidDataException("Authored LOD node counts disagree: "+name);
            for(int node=0;node<Int(nodes,0);node++){
                int at=4+node*108;
                if(!nodes.AsSpan(at,4).SequenceEqual(baseline.AsSpan(at,4))||!nodes.AsSpan(at+68,40).SequenceEqual(baseline.AsSpan(at+68,40)))
                    throw new InvalidDataException("Authored LOD node parents/transforms disagree: "+name);
                string originalName=Encoding.ASCII.GetString(baseline,at+4,64).TrimEnd('\0'),lodName=Encoding.ASCII.GetString(nodes,at+4,64).TrimEnd('\0');
                // Exporters name the mesh attachment for its LOD. Joint names,
                // indices and all transforms still have to match exactly.
                if(originalName!=lodName&&(originalName!="LOD0_model"||lodName!="LOD"+lod+"_model"))
                    throw new InvalidDataException("Authored LOD joint names disagree: "+name);
            }
            if(!ModelEyes.Trailer(packages[lod]).SequenceEqual(trailer))throw new InvalidDataException("Authored LOD eye/tint records disagree: "+name);
        }
    }

    // Inspect has already checked every source track, including its stride,
    // key times and bounds. Compare the three translation scalars bitwise.
    // Retaining the first complete key leaves the clip's time range intact.
    private static byte[] CompactTranslations(byte[] clips)
    {
        var result=new byte[clips.Length];
        int read=0,write=0;
        void Copy(int length)
        {
            Array.Copy(clips,read,result,write,length);
            read+=length;write+=length;
        }
        Copy(4);
        for(int clip=0;clip<Int(clips,0);clip++){
            Copy(72);
            int payload=write,tracks=Int(clips,read);
            Copy(4);
            for(int track=0;track<tracks;track++){
                int property=Int(clips,read+4),mode=Int(clips,read+8),keys=Int(clips,read+12);
                int stride=4+4*(property==1?4:3)*(mode==2?3:1);
                Copy(16);
                bool constant=property==0&&mode==1&&keys>1;
                for(int i=1;constant&&i<keys;i++)
                    constant=clips.AsSpan(read+4,12).SequenceEqual(clips.AsSpan(read+i*stride+4,12));
                if(constant){
                    Put(result,write-4,1);
                    Copy(stride);
                    read+=(keys-1)*stride;
                }else Copy(keys*stride);
            }
            Put(result,payload-4,write-payload);
        }
        return result.AsSpan(0,write).ToArray();
    }

    private static byte[] Normalize(byte[] source,string name,int lod,out int flipped)
    {
        Inspect(source,name,lod,false);
        byte[] result=source.ToArray();int nodes=Int(result,20),length=Int(result,24);
        for(int i=0;i<3;i++)Put(result,nodes+100+i*4,BitConverter.SingleToInt32Bits(2));
        Put(result,28,unchecked((int)ModelMemoryPlan.Hash(result,nodes,length)));
        VillagerLighting.Normalize(result);
        flipped=NativeModelWinding.Normalize(result);
        if(NativeModelWinding.Normalize(result)!=0)throw new InvalidDataException("Authored model winding is not stable.");
        result=ModelTextureCook.Cook(result,true);
        byte[][] sections=ModelLodCooker.Sections(result);
        sections[5]=CompactTranslations(sections[5]);
        result=ModelEyes.Preserve(result,ModelLodCooker.Package(sections));
        Inspect(result,name,lod);
        return result;
    }

    private static void RemoveLegacy(string directory)
    {
        var wanted=Files().ToHashSet(StringComparer.Ordinal);
        foreach(string path in Directory.GetFiles(directory)){
            string file=Path.GetFileName(path);
            foreach(string name in VillagerAuthoredModels.Names){
                bool model=Regex.IsMatch(file,"^"+name+@"(?:-lod[0-9]+)?(?:-tex[0-9]+)?\.dndmodel(?:\.deps\.json)?$");
                bool page=Regex.IsMatch(file,"^"+name+@"-tex[0-9]+-mip[0-9]+\.(?:bin|dndtex)(?:\.deps\.json)?$");
                if(page||(model&&!wanted.Contains(file))){File.Delete(path);break;}
            }
        }
    }

    internal static void Cook(string root)
    {
        string directory=Path.Combine(root,"out/disc");var staged=new Dictionary<string,byte[]>(StringComparer.Ordinal);var reports=new List<object>();
        foreach(string name in VillagerAuthoredModels.Names){
            byte[][] source=Enumerable.Range(0,VillagerAuthoredModels.Levels(name)).Select(lod=>ReadRequired(root,VillagerAuthoredModels.SourceFile(name,lod))).ToArray();
            Cohort(name,source,false);
            for(int lod=0;lod<source.Length;lod++){
                byte[] package=Normalize(source[lod],name,lod,out int flipped);
                staged.Add(VillagerAuthoredModels.ModelFile(name,lod),package);
                if(lod==0&&!Duck(name))staged.Add(name+".dndmodel",package);
                var info=Inspect(package,name,lod);var plan=ModelMemoryPlan.Estimate(package);
                reports.Add(new{eyeProfile=Profile(name),name,lod,source=VillagerAuthoredModels.SourceFile(name,lod),runtime=VillagerAuthoredModels.ModelFile(name,lod),sourceSha256=Hash(source[lod]),packageSha256=Hash(package),packageBytes=package.Length,info.Vertices,info.Triangles,rootScale=2,flippedTriangles=flipped,textures=info.Textures,plan.SharedBytes,plan.InstanceBytes,plan.OneInstancePeak});
            }
        }
        Directory.CreateDirectory(directory);RemoveLegacy(directory);
        foreach(var file in staged)File.WriteAllBytes(Path.Combine(directory,file.Key),file.Value);
        Validate(directory);ValidateSources(root);
        File.WriteAllText(Path.Combine(root,"out/authored-model-audit.json"),JsonSerializer.Serialize(new{schema=1,models=reports},new JsonSerializerOptions{WriteIndented=true})+"\n");
        Console.WriteLine($"Staged {reports.Count} authored villager LOD packages with normalized Scene roots, native winding, lit materials and native textures and preserved UV/eye/tint data.");
    }

    internal static void Validate(string directory)
    {
        foreach(string name in VillagerAuthoredModels.Names){
            byte[][] packages=Enumerable.Range(0,VillagerAuthoredModels.Levels(name)).Select(lod=>ReadRequired(directory,VillagerAuthoredModels.ModelFile(name,lod))).ToArray();
            Cohort(name,packages,true);
            if(!Duck(name)&&File.Exists(Path.Combine(directory,name+".dndmodel"))&&!ReadRequired(directory,name+".dndmodel").SequenceEqual(packages[0]))throw new InvalidDataException("Authored LOD0 compatibility alias differs: "+name);
        }
    }

    internal static void ValidateSources(string root)
    {
        foreach(string name in VillagerAuthoredModels.Names)for(int lod=0;lod<VillagerAuthoredModels.Levels(name);lod++){
            byte[] expected=Normalize(ReadRequired(root,VillagerAuthoredModels.SourceFile(name,lod)),name,lod,out _);
            if(!ReadRequired(Path.Combine(root,"out/disc"),VillagerAuthoredModels.ModelFile(name,lod)).SequenceEqual(expected))
                throw new InvalidDataException("Staged authored model differs from its source: "+name+"/"+lod);
        }
    }

    internal static void VerifyMatchingPayload(string directory,string packaged)
    {
        foreach(string file in Files().Append(ModelMemoryCooker.AuthoredDiscName))if(!ReadRequired(directory,file).SequenceEqual(ReadRequired(packaged,file)))
            throw new InvalidDataException("Authored model differs between disc and Depot: "+file);
    }

    internal static void Check(string root)
    {
        string temporary=Path.Combine(Path.GetTempPath(),"animaltown-authored-check-"+Guid.NewGuid().ToString("N"));
        int checks=0;
        void Check(bool value,string message){checks++;if(!value)throw new InvalidDataException("Authored model check: "+message);}
        void CheckAnimations(byte[] source,byte[] cooked)
        {
            Check(Int(source,0)==Int(cooked,0),"clip count changed");
            int a=4,b=4;
            for(int clip=0;clip<Int(source,0);clip++){
                Check(source.AsSpan(a,68).SequenceEqual(cooked.AsSpan(b,68)),"clip name or duration changed");
                int sourceEnd=a+72+Int(source,a+68),cookedEnd=b+72+Int(cooked,b+68);
                a+=72;b+=72;
                int tracks=Int(source,a);
                Check(tracks==Int(cooked,b),"track count changed");
                a+=4;b+=4;
                for(int track=0;track<tracks;track++){
                    Check(source.AsSpan(a,12).SequenceEqual(cooked.AsSpan(b,12)),"track binding or interpolation changed");
                    int property=Int(source,a+4),mode=Int(source,a+8),keys=Int(source,a+12),retained=Int(cooked,b+12);
                    int stride=4+(property==1?16:12)*(mode==2?3:1);
                    a+=16;b+=16;
                    if(retained!=keys){
                        Check(property==0&&mode==1&&retained==1,"only linear translations can lose keys");
                        for(int k=1;k<keys;k++)
                            Check(source.AsSpan(a+k*stride+4,12).SequenceEqual(cooked.AsSpan(b+4,12)),"removed a changing translation");
                    }
                    Check(source.AsSpan(a,retained*stride).SequenceEqual(cooked.AsSpan(b,retained*stride)),"key time or value changed");
                    a+=keys*stride;b+=retained*stride;
                }
                Check(a==sourceEnd&&b==cookedEnd,"clip data length changed unexpectedly");
            }
            Check(a==source.Length&&b==cooked.Length,"unverified animation data");
        }
        void Reject(Action action,string message){bool refused=false;try{action();}catch(InvalidDataException){refused=true;}Check(refused,message);}
        try{
            foreach(string name in VillagerAuthoredModels.Names)for(int lod=0;lod<VillagerAuthoredModels.Levels(name);lod++){
                string source=VillagerAuthoredModels.SourceFile(name,lod),destination=Path.Combine(temporary,source);Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(Path.Combine(root,source),destination);
            }
            string disc=Path.Combine(temporary,"out/disc");Directory.CreateDirectory(disc);
            string[] stale={"raccoon-tex128-mip0.bin","axolotl-tex64-mip0.bin","raccoon-tex512.dndmodel","axolotl-tex128.dndmodel.deps.json"};
            foreach(string file in stale)File.WriteAllBytes(Path.Combine(disc,file),[1,2,3]);
            Cook(temporary);foreach(string file in stale)Check(!File.Exists(Path.Combine(disc,file)),"stale generated output survived staging: "+file);
            var first=Files().ToDictionary(file=>file,file=>File.ReadAllBytes(Path.Combine(disc,file)),StringComparer.Ordinal);
            Cook(temporary);foreach(var file in first)Check(File.ReadAllBytes(Path.Combine(disc,file.Key)).SequenceEqual(file.Value),"staging is not deterministic");
            foreach(string name in VillagerAuthoredModels.Names)for(int lod=0;lod<VillagerAuthoredModels.Levels(name);lod++){
                string sourcePath=VillagerAuthoredModels.SourceFile(name,lod);byte[] source=File.ReadAllBytes(Path.Combine(root,sourcePath)),cooked=first[VillagerAuthoredModels.ModelFile(name,lod)];
                Check(source.SequenceEqual(File.ReadAllBytes(Path.Combine(temporary,sourcePath))),"source export changed");
                byte[][] original=ModelLodCooker.Sections(source),result=ModelLodCooker.Sections(cooked);
                Check(original[4].SequenceEqual(result[4]),"skin changed");
                CheckAnimations(original[5],result[5]);
                Check(result[5].Length<original[5].Length,"expected constant translations in authored model");
                Check(CompactTranslations(result[5]).SequenceEqual(result[5]),"animation compaction is not idempotent");
                int second=4+28+Int(original[3],28);
                byte[] encoded=ModelTexture.Compress(original[3].AsSpan(second));
                Check(Int(result[3],0)==1&&result[3].AsSpan(4).SequenceEqual(encoded),"incorrect body atlas retained");
                // The supplied bundles use atlas 1 for the body. Keep the
                // default material, opacity, cutoff and face flags byte-exact.
                byte[] expected=original[2].ToArray();
                const int body=4+40;
                Check(Int(expected,0)==2&&Int(expected,body+32)==1&&Int(expected,body+36)==2,"unexpected source body material");
                for(int channel=0;channel<3;channel++)Put(expected,body+4*channel,BitConverter.SingleToInt32Bits(1));
                Put(expected,body+16,0);Put(expected,body+32,-1);Put(expected,body+36,0);
                Check(expected.SequenceEqual(result[2]),"authored body should use its original color map as lit albedo");
                Check(original[0].AsSpan(0,100).SequenceEqual(result[0].AsSpan(0,100))&&original[0].AsSpan(112).SequenceEqual(result[0].AsSpan(112)),"a non-root rig transform changed");
                int at=4;
                for(int mesh=0;mesh<Int(original[1],0);mesh++){
                    var layout=new ModelMeshLayout(original[1],at,original[1].Length);
                    int length=layout.IndexStart-at;
                    Check(original[1].AsSpan(at,length).SequenceEqual(result[1].AsSpan(at,length)),"mesh header or attributes changed");
                    for(int i=0;i<layout.Indices;i+=3){
                        int a=layout.Index(original[1],i),b=layout.Index(original[1],i+1),c=layout.Index(original[1],i+2);
                        int x=layout.Index(result[1],i),y=layout.Index(result[1],i+1),z=layout.Index(result[1],i+2);
                        Check(x==a&&((y==b&&z==c)||(y==c&&z==b)),"triangle topology changed");
                    }
                    at=layout.End;
                }
                Check(ModelEyes.Trailer(source).SequenceEqual(ModelEyes.Trailer(cooked)),"authored eye or TNT1 bytes changed");
                byte[] rebuilt=ModelEyes.Preserve(cooked,ModelLodCooker.Package(result));
                Check(ModelEyes.Trailer(rebuilt).SequenceEqual(ModelEyes.Trailer(cooked)),"package rebuild lost TNT1");
                byte[] imported=ModelEyes.Import(cooked,ModelEyes.Read(cooked)!,Profile(name));
                Check(ModelEyes.Trailer(imported).SequenceEqual(ModelEyes.Trailer(cooked)),"eye reimport changed authored metadata");
                byte[] corrupt=cooked.ToArray();corrupt[^1]^=1;
                Reject(()=>Inspect(corrupt,name,lod),"damaged metadata checksum accepted");
                corrupt=cooked.ToArray();corrupt[Int(corrupt,68)+32]^=1;
                Reject(()=>Inspect(corrupt,name,lod),"damaged material texture accepted");
            }
            // Exercise the real incremental postprocessing order with compact
            // generated fixtures alongside the complete authored exports.
            foreach(string name in VillagerAppearance.Models.Where(name=>!VillagerAuthoredModels.Contains(name))){
                byte[] fixture=ModelTextureMipChecks.Fixture(emissionOnly:true);File.WriteAllBytes(Path.Combine(disc,name+".dndmodel"),fixture);
            }
            ModelEyes.Apply(temporary);ModelTextureMips.Run(temporary,true);ModelLodCooker.CookAll(temporary);ModelTextureMips.Run(temporary,false);
            ModelTextureMips.Validate(disc);ModelMemoryCooker.Cook(temporary);ModelMemoryCooker.Validate(temporary);
            byte[] lit=ModelTextureMipChecks.Fixture();
            foreach(string name in VillagerAppearance.Models.Where(name=>!VillagerAuthoredModels.Contains(name)))
                Check(File.ReadAllBytes(Path.Combine(disc,name+".dndmodel")).SequenceEqual(lit),"unlit compatibility package: "+name);
            foreach(var file in first)Check(File.ReadAllBytes(Path.Combine(disc,file.Key)).SequenceEqual(file.Value),"legacy postprocessing changed an authored LOD");
            foreach(string name in VillagerAuthoredModels.Names)foreach(int edge in new[]{64,128})Check(!File.Exists(Path.Combine(disc,ModelTextureMips.PageName(name,edge))),"authored package gained an atlas companion");
            string missing=Path.Combine(disc,VillagerAuthoredModels.ModelFile(VillagerAuthoredModels.Shopkeeper,3));File.Delete(missing);
            Reject(()=>Validate(disc),"missing authored LOD accepted");
            Console.WriteLine($"Authored villager checks passed: {checks} preservation, staging, trailer, whole-LOD payload and memory assertions.");
        }finally{if(Directory.Exists(temporary))Directory.Delete(temporary,true);}
    }
}
