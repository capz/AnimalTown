using System.Buffers.Binary;
using AnimalTown;
using DolphinDotNet.Imaging;

// Operate on staged runtime packages only. Material baking and lighting
// normalization must finish before deciding which maps are still reachable.
internal static class ModelTextureCook
{
    static int Read(byte[] data,int at)=>BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));
    static void Put(byte[] data,int at,int value)=>BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(at),value);

    internal static byte[] Cook(byte[] input,bool prune=false,bool streamed=false)
    {
        byte[][] sections=ModelLodCooker.Sections(input);
        byte[] source=sections[3], materials=sections[2];
        int count=Read(source,0),cursor=4;
        if(count<0||count>(source.Length-4)/28)throw new InvalidDataException("Invalid texture table.");
        var used=new bool[count];
        var references=new List<int>();
        if(prune){
            if(Read(input,4)!=2||materials.Length!=4L+Read(materials,0)*40L)
                throw new InvalidDataException("Expected v2 authored material records.");
            for(int start=4;start<materials.Length;start+=40)
                foreach(int offset in new[]{start+16,start+32}){
                    int index=Read(materials,offset);
                    if(index==-1)continue;
                    if((uint)index>=count)throw new InvalidDataException("Invalid texture reference.");
                    references.Add(offset);used[index]=true;
                }
        }else Array.Fill(used,true);
        var remap=new int[count];var records=new List<byte[]>();
        for(int i=0;i<count;i++){
            if(cursor>source.Length-28)throw new InvalidDataException("Truncated model texture.");
            int size=Read(source,cursor+24);
            if(size<0||size>source.Length-cursor-28)throw new InvalidDataException("Invalid texture range.");
            if(used[i]){
                var record=source.AsSpan(cursor,28+size);
                byte[] encoded=ModelTexture.Compress(record);
                // The runtime builds one GX chain. Filtering a binary mask down
                // to the resident level can introduce fractional coverage.
                if(streamed&&encoded.Length<record.Length){
                    for(int tile=28;tile<record.Length;tile+=64)
                        for(int j=0;j<32;j+=2)
                            if(record[tile+j]!=255)return input;
                }
                int index=prune?records.FindIndex(other=>other.AsSpan().SequenceEqual(encoded)):-1;
                if(index<0){index=records.Count;records.Add(encoded);}
                remap[i]=index;
            }
            cursor+=28+size;
        }
        if(cursor!=source.Length)throw new InvalidDataException("Unexpected texture trailer.");
        foreach(int offset in references)Put(materials,offset,remap[Read(materials,offset)]);
        byte[] output=new byte[4+records.Sum(record=>record.Length)];
        Put(output,0,records.Count);cursor=4;
        foreach(byte[] record in records){record.CopyTo(output,cursor);cursor+=record.Length;}
        if(output.AsSpan().SequenceEqual(source))return input;
        sections[3]=output;
        return ModelEyes.Preserve(input,ModelLodCooker.Package(sections,Read(input,4)));
    }

    internal static void Stage(string directory)
    {
        foreach(string file in Directory.EnumerateFiles(directory,"*.dndmodel")){
            string stem=Path.GetFileNameWithoutExtension(file);
            if(AuthoredVillagerModels.TryFile(Path.GetFileName(file),out _,out _)||
                stem.Contains("-lod",StringComparison.Ordinal)||
                (stem.EndsWith("-tex128",StringComparison.Ordinal)&&TexturePolicy.IsVillagerModel(stem[..^7])))continue;
            byte[] original=File.ReadAllBytes(file),cooked=Cook(original,streamed:TexturePolicy.IsVillagerModel(stem));
            if(cooked!=original)File.WriteAllBytes(file,cooked);
        }
    }
}
