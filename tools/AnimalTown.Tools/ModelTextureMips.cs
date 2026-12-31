using System.Buffers.Binary;
using System.Text.RegularExpressions;
using AnimalTown;
using DolphinDotNet.Imaging;

// Villagers have one native GX atlas. The compatibility model is
// the full input on incremental builds. Both geometry variants share its pages.
internal static class ModelTextureMips
{
    internal const int Marker=0x41544d33; // ATM3 in the reserved DNMD header
    private static int Int(byte[] b,int at)=>BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at,4));
    private static void Put(byte[] b,int at,int n)=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at,4),n);
    private static bool Companion(string name)=>Regex.IsMatch(name,@"-tex(64|128)-mip[0-9]+\.(bin|dndtex)\z");
    internal static string PageName(string model,int edge)=>model+"-tex"+edge+"-mip0.bin";
    internal static byte[] Split(byte[] original,out byte[] mid,out byte[] high)
    {
        var sections=ModelLodCooker.Sections(original);
        VillagerLighting.RequireLit(sections[2]);
        byte[] tx=sections[3];
        bool cmpr=tx.Length>=32&&(Int(tx,24)&~1)==ModelTexture.Cmpr;
        int fine=ModelTexture.LevelBytes(128,128,cmpr),middle=ModelTexture.LevelBytes(64,64,cmpr);
        if(tx.Length!=32+fine+middle||Int(tx,0)!=1||Int(tx,4)!=128||Int(tx,8)!=128||Int(tx,12)!=2||Int(tx,28)!=fine+middle)
            throw new InvalidDataException("Expected one 128 + 64 native villager atlas");
        high=tx.AsSpan(32,fine).ToArray();
        mid=tx.AsSpan(32+fine,middle).ToArray();
        // Reuse the game's alpha-weighted sampler and tiled GX encoder.
        byte[] source=new byte[32+mid.Length],rgba=new byte[32*32*4];
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(8),cmpr?14:6);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(12),64);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(16),64);
        mid.CopyTo(source,32);
        TexturePixels.Resample(source,0,0,64,64,rgba,32,32);
        byte[] low=TexturePixels.Encode(rgba,32,32,6);
        tx=tx.AsSpan(0,32+low.Length).ToArray();
        Put(tx,24,Int(tx,24)&1);
        Put(tx,4,32);Put(tx,8,32);Put(tx,12,1);Put(tx,28,low.Length);
        low.CopyTo(tx,32);
        if(cmpr){
            var record=ModelTexture.Compress(tx.AsSpan(4));
            if(Int(record,20)<2)throw new InvalidDataException("Cannot mix texture formats in a GX mip chain.");
            Array.Resize(ref tx,4+record.Length);record.CopyTo(tx,4);
        }
        sections[3]=tx;
        byte[] result=ModelEyes.Preserve(original,ModelLodCooker.Package(sections,Int(original,4)));
        Put(result,112,Marker);
        Put(result,116,unchecked((int)ModelMemoryPlan.Hash(mid)));
        Put(result,120,unchecked((int)ModelMemoryPlan.Hash(high)));
        return result;
    }
    internal static void Run(string root,bool restore)
    {
        string directory=Path.Combine(root,"out/disc");
        if(restore){
            ModelTextureCook.Stage(directory);
            foreach(string path in Directory.GetFiles(directory))if(Companion(Path.GetFileName(path)))File.Delete(path);
        }
        foreach(string model in VillagerAppearance.Models){
            if(VillagerAuthoredModels.Contains(model))continue;
            string path=Path.Combine(directory,model+"-tex128.dndmodel");
            string source=Path.Combine(directory,model+".dndmodel");
            byte[] full=File.ReadAllBytes(source);
            if(restore){
                // Cooking both names uses exactly the same villager import limit.
                // Recreate LODs from the full model even with -SkipAssets.
                if(VillagerLighting.Normalize(full))File.WriteAllBytes(source,full);
                File.WriteAllBytes(path,full);
                continue;
            }
            byte[] low=Split(full,out var mid,out var high);
            File.WriteAllBytes(path,low);
            File.WriteAllBytes(Path.Combine(directory,PageName(model,64)),mid);
            File.WriteAllBytes(Path.Combine(directory,PageName(model,128)),high);
            if(!ModelLodCooker.Species.Contains(model))continue;
            string lod=Path.Combine(directory,model+"-lod1-tex128.dndmodel");
            byte[] coarse=Split(File.ReadAllBytes(lod),out var lodMid,out var lodHigh);
            if(!mid.SequenceEqual(lodMid)||!high.SequenceEqual(lodHigh))throw new InvalidDataException("LOD atlas differs for "+model);
            File.WriteAllBytes(lod,coarse);
        }
        if(!restore)Console.WriteLine($"Split {VillagerAppearance.Count-VillagerAuthoredModels.AppearanceCount} generated villager atlases into resident 32px and optional 64/128px levels");
    }
    internal static void Validate(string directory,string? cookDirectory=null)
    {
        AuthoredVillagerModels.Validate(directory);
        var expected=new HashSet<string>(StringComparer.Ordinal);
        foreach(string model in VillagerAppearance.Models){
            if(VillagerAuthoredModels.Contains(model))continue;
            byte[] Read(string name)=>File.ReadAllBytes(Path.Combine(directory,name));
            byte[] low=Split(File.ReadAllBytes(Path.Combine(cookDirectory??directory,model+".dndmodel")),out var mid,out var high);
            foreach(int edge in new[]{64,128}){
                string page=PageName(model,edge);expected.Add(page);
                if(!Read(page).SequenceEqual(edge==64?mid:high))throw new InvalidDataException("Mismatched villager texture "+page);
            }
            if(!Read(model+"-tex128.dndmodel").SequenceEqual(low))throw new InvalidDataException("Invalid low villager model "+model);
            if(!ModelLodCooker.Species.Contains(model))continue;
            byte[] lod=Read(model+"-lod1-tex128.dndmodel");
            var coarse=ModelLodCooker.Sections(lod);
            var fine=ModelLodCooker.Sections(low);
            if(!coarse[2].SequenceEqual(fine[2]))throw new InvalidDataException("Invalid LOD materials "+model);
            if(!coarse[3].SequenceEqual(fine[3])||
                !lod.AsSpan(112,12).SequenceEqual(low.AsSpan(112,12)))throw new InvalidDataException("Invalid LOD texture "+model);
            if(!(ModelTints.Read(lod)??[]).SequenceEqual(ModelTints.Read(low)??[]))throw new InvalidDataException("Inconsistent tints for "+model);
            if(!(ModelEyes.Read(lod)??[]).SequenceEqual(ModelEyes.Read(low)??[]))throw new InvalidDataException("Inconsistent eyes for "+model);
        }
        foreach(string path in Directory.GetFiles(directory)){
            string name=Path.GetFileName(path);
            if(Companion(name)&&!expected.Contains(name))throw new InvalidDataException("Orphan model mip "+name);
        }
    }
}
