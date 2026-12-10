using System.Buffers.Binary;
using AnimalTown;

// Keep geometry once. The normal runtime package contains only the coarsest
// authored mip; optional AMIP companions contain only the missing base level.
internal static class ModelTextureMips
{
    // Not a runtime/debug option: re-enable only after memory and frame-time
    // qualification. Recovery stays available for old incremental staging.
    internal const bool Enabled=false;
    internal const int Marker=0x41544d32; // ATM2 in the DNMD reserved header.
    private static int Int(byte[] b,int at)=>BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at,4));
    private static void Put(byte[] b,int at,int n)=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at,4),n);
    internal static string PageName(string stem,int texture)=>stem.Replace("-lod1-tex128","-tex128",StringComparison.Ordinal)+"-mip"+texture+".bin";
    internal static uint Mask(byte[] b)=>b.Length>=160&&Int(b,112)==Marker?unchecked((uint)Int(b,116)):0;
    internal static void AssertNoCompanions(string directory)
    {
        foreach(string path in Directory.EnumerateFiles(directory)){
            string name=Path.GetFileName(path);
            if(System.Text.RegularExpressions.Regex.IsMatch(name,@"-tex128-mip[0-9]+\.(bin|dndtex)\z"))
                throw new InvalidDataException("Experimental model mip companion cannot be packaged while splitting is disabled: "+name);
        }
    }
    internal static void AssertNotSplit(string path)
    {
        if(!File.Exists(path))return; // Payload can also enumerate a fresh staging directory.
        using var stream=File.OpenRead(path);if(stream.Length<120)return;
        Span<byte> header=stackalloc byte[120];stream.ReadExactly(header);
        int marker=BinaryPrimitives.ReadInt32BigEndian(header.Slice(112,4));
        if(marker is 0x41544d31 or 0x41544d32)throw new InvalidDataException("Experimental split model cannot be packaged while splitting is disabled: "+Path.GetFileName(path));
    }
    private static byte[][] Sections(byte[] b)
    {
        if(b.Length<160||Int(b,0)!=0x444e444d||Int(b,8)!=b.Length||Int(b,12)!=6)throw new InvalidDataException("Invalid progressive model");
        var sections=new byte[6][];
        for(int i=0;i<6;i++){
            int at=16+i*16,start=Int(b,at+4),size=Int(b,at+8);
            if(Int(b,at)!=i+1||start<160||start%32!=0||size<4||start>b.Length-size)throw new InvalidDataException("Invalid progressive section");
            sections[i]=b.AsSpan(start,size).ToArray();
        }
        return sections;
    }
    private static byte[] Page(byte[] textures,int at)
    {
        int width=Int(textures,at),height=Int(textures,at+4),size=width*height*4,coarse=size/4;var result=new byte[32+size];
        Put(result,0,0x414d4950);Put(result,4,1);Put(result,8,width);Put(result,12,height);Put(result,16,size);
        Put(result,20,unchecked((int)ModelMemoryPlan.Hash(textures,at+28+size,coarse)));
        Put(result,24,unchecked((int)ModelMemoryPlan.Hash(textures,at+28,size)));
        textures.AsSpan(at+28,size).CopyTo(result.AsSpan(32));return result;
    }
    internal static byte[] Split(byte[] original,Action<int,byte[]> writePage,float renderScale=1)
    {
        if(Mask(original)!=0)throw new InvalidDataException("Restore progressive model before recooking");
        var sections=Sections(original);byte[] tx=sections[3];int count=Int(tx,0),at=4;uint mask=0;
        if(count>32)throw new InvalidDataException("Progressive model texture count exceeds 32");
        using var output=new MemoryStream();output.Write(tx,0,4);
        for(int i=0;i<count;i++){
            int width=Int(tx,at),height=Int(tx,at+4),levels=Int(tx,at+8),size=Int(tx,at+24);
            if(width>128||height>128||levels is not (1 or 2)||at+28>tx.Length-size)throw new InvalidDataException("Unsupported progressive texture");
            if(levels==2){
                writePage(i,Page(tx,at));mask|=1u<<i;
                int coarse=width*height; // half width/height RGBA8 = one byte per original texel.
                byte[] header=tx.AsSpan(at,28).ToArray();Put(header,0,width/2);Put(header,4,height/2);Put(header,8,1);Put(header,24,coarse);
                output.Write(header);output.Write(tx,at+28+width*height*4,coarse);
            }else output.Write(tx,at,28+size);
            at+=28+size;
        }
        if(at!=tx.Length)throw new InvalidDataException("Progressive texture trailing bytes");
        sections[3]=output.ToArray();byte[] result=ModelLodCooker.Package(sections,Int(original,4));
        if(mask!=0){
            Put(result,112,Marker);Put(result,116,unchecked((int)mask));
            float[] density=ModelLodCooker.CoarseTextureDensity(original,renderScale);float minimum=float.MaxValue;
            for(int i=0;i<density.Length;i++)if((mask&(1u<<i))!=0){if(i<8)Put(result,120+i*4,BitConverter.SingleToInt32Bits(density[i]));minimum=Math.Min(minimum,density[i]);}
            Put(result,152,BitConverter.SingleToInt32Bits(minimum));
        }
        return result;
    }
    internal static byte[] Restore(byte[] coarse,Func<int,byte[]> readPage)
    {
        uint mask=Mask(coarse);if(mask==0)return coarse;
        var sections=Sections(coarse);byte[] tx=sections[3];int count=Int(tx,0),at=4;
        if(count>32||(count<32&&mask>>count!=0))throw new InvalidDataException("Invalid progressive mask");
        using var output=new MemoryStream();output.Write(tx,0,4);
        for(int i=0;i<count;i++){
            int size=Int(tx,at+24);
            if((mask&(1u<<i))!=0){
                byte[] page=readPage(i);if(page.Length<32)throw new InvalidDataException("Truncated fine mip");
                int width=Int(page,8),height=Int(page,12);
                if(Int(page,0)!=0x414d4950||Int(page,4)!=1||Int(page,28)!=0||width!=Int(tx,at)*2||height!=Int(tx,at+4)*2||
                   Int(tx,at+8)!=1||page.Length!=32+size*4||Int(page,16)!=size*4||
                   unchecked((uint)Int(page,20))!=ModelMemoryPlan.Hash(tx,at+28,size)||unchecked((uint)Int(page,24))!=ModelMemoryPlan.Hash(page,32,size*4))
                    throw new InvalidDataException("Fine mip does not match its coarse owner");
                byte[] header=tx.AsSpan(at,28).ToArray();Put(header,0,width);Put(header,4,height);Put(header,8,2);Put(header,24,size*5);
                output.Write(header);output.Write(page,32,page.Length-32);output.Write(tx,at+28,size);
            }else output.Write(tx,at,28+size);
            at+=28+size;
        }
        sections[3]=output.ToArray();return ModelLodCooker.Package(sections,Int(coarse,4));
    }
    internal static string[] RuntimeModels(string directory)
    {
        var names=new SortedSet<string>(VillagerAppearance.Models.Select(n=>n+"-tex128"),StringComparer.Ordinal);
        BuildingCatalog.Configure(File.ReadAllBytes(Path.Combine(directory,"buildings.bin")));
        for(int i=0;i<BuildingCatalog.Count;i++){
            var d=BuildingCatalog.Get(i);
            foreach(string n in new[]{d.Exterior,d.Exterior+"-closed",d.Door,d.Floor,d.North,d.East,d.South,d.West})names.Add(n+"-tex128");
        }
        foreach(string name in ModelLodCooker.Species)names.Add(name+"-lod1-tex128");
        return names.ToArray();
    }
    internal static void Run(string root,bool restore)
    {
        if(!restore&&!Enabled)throw new InvalidOperationException("Model texture splitting is disabled pending memory and frame-time qualification");
        string directory=Path.Combine(root,"out/disc");long before=0,after=0;int pages=0;var expected=new HashSet<string>(StringComparer.Ordinal);
        foreach(string stem in RuntimeModels(directory)){
            string path=Path.Combine(directory,stem+".dndmodel");
            if(restore&&!File.Exists(path)&&stem.Contains("-lod1-",StringComparison.Ordinal))continue;
            byte[] original=File.ReadAllBytes(path);before+=original.Length;
            byte[] result=Restore(original,i=>File.ReadAllBytes(Path.Combine(directory,PageName(stem,i))));
            string model=stem.Replace("-lod1-tex128","",StringComparison.Ordinal).Replace("-tex128","",StringComparison.Ordinal);
            if(!restore)result=Split(result,(i,page)=>{string name=PageName(stem,i);expected.Add(name);File.WriteAllBytes(Path.Combine(directory,name),page);pages++;},TexturePolicy.IsVillagerModel(model)?VillagerLod.ModelHeight:1);
            File.WriteAllBytes(path,result);after+=result.Length;
        }
        foreach(string path in Directory.GetFiles(directory,"*-tex128-mip*")){
            string name=Path.GetFileName(path);
            if(System.Text.RegularExpressions.Regex.IsMatch(name,@"-tex128-mip[0-9]+\.(bin|dndtex)$")&&(restore||!expected.Contains(name)))File.Delete(path);
        }
        Console.WriteLine($"Progressive textures: {(restore?"restored for cooking":"coarse runtime packages")}, {before} -> {after} package bytes; {pages} optional exact mip chains");
    }
    internal static void AddPayload(string directory,ISet<string> files)
    {
        foreach(string stem in RuntimeModels(directory)){
            byte[] model=File.ReadAllBytes(Path.Combine(directory,stem+".dndmodel"));uint mask=Mask(model);
            Restore(model,i=>{string name=PageName(stem,i);files.Add(name);return File.ReadAllBytes(Path.Combine(directory,name));});
        }
    }
}
