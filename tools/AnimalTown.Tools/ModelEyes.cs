using AnimalTown;
using System.Buffers.Binary;

// Take just the eye record from a TexelDolphin export. The game's own
// normalized model, winding, idle clips and progressive GX atlas stay intact.
internal static class ModelEyes
{
    private static int Int(byte[] b,int at)=>BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at));
    internal static int End(byte[] b)=>checked((Int(b,100)+Int(b,104)+31)&~31);

    internal static byte[]? Read(byte[] model)
    {
        if(model.Length<160)throw new InvalidDataException("Truncated model header.");
        int end=End(model);
        int length=model.Length-(ModelTints.Read(model)?.Length??0);
        if(end==length)return null;
        if(end<160||length-end!=EyeRecord.Length)throw new InvalidDataException("Unexpected model trailer.");
        var record=model[end..length];
        if(!EyeRecord.Valid(record,Int(model,Int(model,20))))throw new InvalidDataException("Invalid villager eye profile.");
        return record;
    }

    private static byte[] Append(byte[] model,byte[] record)
    {
        var result=new byte[End(model)+EyeRecord.Length];
        model.AsSpan(0,End(model)).CopyTo(result);
        record.CopyTo(result,result.Length-record.Length);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(8),result.Length);
        return result;
    }

    internal static byte[] Preserve(byte[] original,byte[] rebuilt)
    {
        if(Read(original) is { } eyes)rebuilt=Append(rebuilt,eyes);
        return ModelTints.Read(original) is { } palette?ModelTints.Attach(rebuilt,palette):rebuilt;
    }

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
        var result=Append(original,record);
        return ModelTints.Read(original) is { } palette?ModelTints.Attach(result,palette):result;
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
