using AnimalTown;
using System.Buffers.Binary;

// Eye overrides and immutable authored packages share the ATEY trailer.
// An optional TNT1 palette follows it and must survive every package rebuild.
internal static class ModelEyes
{
    internal const int TintLength=128;
    private static int Int(byte[] b,int at)=>BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at));
    internal static int End(byte[] b)
    {
        if(b.Length<160)throw new InvalidDataException("Truncated model header.");
        long end=((long)Int(b,100)+Int(b,104)+31)&~31L;
        if(Int(b,100)<160||Int(b,104)<4||end<160||end>b.Length)throw new InvalidDataException("Invalid model trailer offset.");
        return (int)end;
    }

    internal static byte[] Trailer(byte[] model)
    {
        int end=End(model),remaining=model.Length-end,at=end;
        if(remaining==0)return [];
        if(remaining>=EyeRecord.Length&&Int(model,at)==0x41544559){
            int nodes=Int(model,20);
            if(nodes<160||nodes>model.Length-4||!EyeRecord.Valid(model.AsSpan(at,EyeRecord.Length).ToArray(),Int(model,nodes)))
                throw new InvalidDataException("Invalid villager eye profile.");
            at+=EyeRecord.Length;remaining-=EyeRecord.Length;
        }
        if(remaining!=0){
            if(remaining!=TintLength||Int(model,at)!=0x544e5431||
               ModelMemoryPlan.Hash(model,at,124)!=unchecked((uint)Int(model,at+124)))
                throw new InvalidDataException("Invalid villager tint palette.");
            for(int slot=0;slot<7;slot++){
                int entry=at+4+slot*16;
                bool used=Int(model,entry)!=0;
                if(used&&(model[entry+3]==0||model[entry+4]==0))throw new InvalidDataException("Invalid villager tint slot.");
                bool ended=!used;
                for(int i=4;i<16;i++){
                    byte value=model[entry+i];
                    if(value==0){ended=true;continue;}
                    if(ended||value<32||value>126)throw new InvalidDataException("Invalid villager tint label.");
                }
            }
            for(int i=116;i<124;i++)if(model[at+i]!=0)throw new InvalidDataException("Invalid villager tint reserved bytes.");
        }
        return model[end..];
    }

    internal static byte[]? Read(byte[] model)
    {
        byte[] trailer=Trailer(model);
        return trailer.Length>=EyeRecord.Length&&Int(trailer,0)==0x41544559?trailer[..EyeRecord.Length]:null;
    }

    internal static byte[]? Tint(byte[] model)
    {
        byte[] trailer=Trailer(model);
        return trailer.Length>=TintLength?trailer[^TintLength..]:null;
    }

    private static byte[] Append(byte[] model,byte[] trailer)
    {
        var result=new byte[End(model)+trailer.Length];
        model.AsSpan(0,End(model)).CopyTo(result);
        trailer.CopyTo(result,result.Length-trailer.Length);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(8),result.Length);
        return result;
    }

    internal static byte[] Preserve(byte[] original,byte[] rebuilt)
        =>Append(rebuilt,Trailer(original));

    // GLTFLoader removes punctuation such as the colon in mixamorig:Head.
    // Key by canonical name since export and normalization can reorder nodes.
    private static int Find(byte[] nodes,uint key)
    {
        int found=-1;
        for(int i=0;i<Int(nodes,0);i++){
            uint hash=2166136261;
            foreach(byte c in nodes.AsSpan(8+i*108,64)){
                if(c==0)break;
                if(c is >=65 and <=90 or >=97 and <=122 or >=48 and <=57)
                    hash=unchecked((hash^(uint)(c is >=65 and <=90?c+32:c))*16777619);
            }
            if(hash!=key)continue;
            if(found>=0)throw new InvalidDataException("Ambiguous eye attachment joint.");
            found=i;
        }
        if(found<0)throw new InvalidDataException("Missing eye attachment joint.");
        return found;
    }

    internal static byte[] Import(byte[] original,byte[] profile,int appearance)
    {
        var nodes=ModelLodCooker.Sections(original)[0];
        if(!EyeRecord.Valid(profile,1024)||profile[5]!=appearance)
            throw new InvalidDataException("Eye profile does not match "+VillagerAppearance.Models[appearance]);
        byte[] record=profile.ToArray();
        void Bind(int at,int key)=>BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(at),(ushort)Find(nodes,EyeRecord.Word(record,key)));
        Bind(30,68);
        if(record[34]>0)Bind(32,72);
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(92),EyeRecord.Hash(record));
        byte[]? tint=Tint(original);
        return Append(original,tint is null?record:record.Concat(tint).ToArray());
    }

    // Optional source override. Keep the 96-byte authoring copy under source
    // control without redistributing the entire editor export.
    internal static void Extract(string root,string path)
    {
        byte[] model=File.ReadAllBytes(path);
        ModelLodCooker.Sections(model);
        var record=Read(model)??throw new InvalidDataException("No TexelDolphin eye profile.");
        string directory=Path.Combine(root,"assets/models/villagers/eyes");
        Directory.CreateDirectory(directory);
        string file=Path.Combine(directory,VillagerAppearance.Models[record[5]]+".eyes");
        File.WriteAllBytes(file,record);
        Console.WriteLine("Saved "+file);
    }

    internal static void Apply(string root)
    {
        string directory=Path.Combine(root,"assets/models/villagers/eyes");
        var catalog=new byte[VillagerAppearance.Count*TintPalette.Length];
        for(int id=0;id<VillagerAppearance.Count;id++){
            string key=VillagerAppearance.Models[id];
            // Embedded authoring records are part of these supplied packages.
            // A legacy .eyes file must not replace them or erase their palette.
            if(VillagerAuthoredModels.Contains(key))continue;
            string path=Path.Combine(root,"out/disc",key+".dndmodel");
            byte[] original=File.ReadAllBytes(path);
            ModelLodCooker.Sections(original);
            Read(original);
            string file=Path.Combine(directory,key+".eyes");
            // Reconstruct from the normalized model on every incremental build.
            byte[] result=original[..End(original)];
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(8),result.Length);
            if(File.Exists(file))result=Import(result,File.ReadAllBytes(file),id);
            string palettePath=Path.Combine(root,"assets/models/villagers/tints",key+".tints");
            if(File.Exists(palettePath)){
                var palette=File.ReadAllBytes(palettePath);
                result=ModelTints.Attach(result,palette);
                palette.CopyTo(catalog,id*TintPalette.Length);
            }
            if(!original.SequenceEqual(result))File.WriteAllBytes(path,result);
        }
        File.WriteAllBytes(Path.Combine(root,"out/disc",TintPalette.FileName),catalog);
    }
}
