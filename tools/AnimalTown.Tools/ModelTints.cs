using AnimalTown;
using System.Buffers.Binary;

internal static class ModelTints
{
    internal static byte[]? Read(byte[] model)
    {
        int end=ModelEyes.End(model);
        int size=model.Length-end;
        if(size==0||size==EyeRecord.Length)return null;
        if(end<160||(size!=TintPalette.Length&&size!=EyeRecord.Length+TintPalette.Length)||
           !TintPalette.Valid(model,model.Length-TintPalette.Length))
            throw new InvalidDataException("Invalid villager tint record.");
        return model[^TintPalette.Length..];
    }

    internal static byte[] Attach(byte[] model,byte[] record)
    {
        if(record.Length!=TintPalette.Length||!TintPalette.Valid(record,0))
            throw new InvalidDataException("Invalid villager tint palette.");
        int end=ModelEyes.End(model)+(ModelEyes.Read(model)?.Length??0);
        var result=new byte[end+TintPalette.Length];
        model.AsSpan(0,end).CopyTo(result);
        record.CopyTo(result,end);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(8),result.Length);
        return result;
    }

    internal static void Extract(string root,string key,string path)
    {
        int id=Array.IndexOf(VillagerAppearance.Models,key);
        if(id<0)throw new InvalidDataException("Unknown villager model key.");
        byte[] model=File.ReadAllBytes(path);
        ModelLodCooker.Sections(model);
        if(ModelEyes.Read(model) is { } eyes&&eyes[5]!=id)throw new InvalidDataException("Eye profile does not match "+key);
        var palette=Read(model)??throw new InvalidDataException("No approved tints in this model.");
        string directory=Path.Combine(root,"assets/models/villagers/tints");
        Directory.CreateDirectory(directory);
        string file=Path.Combine(directory,key+".tints");
        File.WriteAllBytes(file,palette);
        Console.WriteLine("Saved "+file);
    }
}
