using System.Buffers.Binary;
using System.Text.Json;
using AnimalTown;

internal static class ModelMemoryCooker
{
    internal const string DiscName="villager-memory.bin";
    internal const string AuthoredDiscName="villager-authored-memory.bin";
    private static void ValidateCaps(ModelMemoryPlan plan)
    {
        if(plan.SharedBytes>ModelMemoryPlan.MaximumSharedBytes||plan.InstanceBytes>ModelMemoryPlan.MaximumInstanceBytes)
            throw new InvalidDataException("Villager native allocation plan exceeds its model/instance loader cap");
    }
    private static byte[] Create(string root,out object[] records)
    {
        var bytes=new byte[16+ModelMemoryCatalog.Count*ModelMemoryCatalog.Stride];
        void Put(int at,int value)=>BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at,4),value);
        Put(0,ModelMemoryCatalog.Magic);Put(4,ModelMemoryCatalog.Version);Put(8,ModelMemoryCatalog.Count);Put(12,ModelMemoryCatalog.Stride);
        records=new object[ModelMemoryCatalog.Count];
        for(int species=0;species<ModelMemoryCatalog.Count;species++){
            string name=VillagerSpecies.Models[species];byte[] package=File.ReadAllBytes(Path.Combine(root,"out/disc",name+"-tex128.dndmodel"));ModelMemoryPlan plan=ModelMemoryPlan.Estimate(package);ValidateCaps(plan);int at=16+species*ModelMemoryCatalog.Stride;
            Put(at,plan.PackageBytes);Put(at+4,unchecked((int)plan.PackageHash));Put(at+8,plan.SharedBytes);Put(at+12,plan.InstanceBytes);Put(at+16,plan.OneInstancePeak);Put(at+20,plan.TwoInstancePeak);
            records[species]=new{species=name,packageBytes=plan.PackageBytes,packageFnv32=plan.PackageHash,sharedNativeUpperBytes=plan.SharedBytes,instanceNativeUpperBytes=plan.InstanceBytes,startupOneInstancePeakBytes=plan.OneInstancePeak,startupTwoInstancePeakBytes=plan.TwoInstancePeak};
        }
        var catalog=new ModelMemoryCatalog(bytes);for(int species=0;species<ModelMemoryCatalog.Count;species++)catalog.ValidatePackage(species,BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16+species*ModelMemoryCatalog.Stride,4)));
        return bytes;
    }
    internal static void Buildings(string root,bool validate)
    {
        string disc=Path.Combine(root,"out/disc"),path=Path.Combine(disc,BuildingMemoryCatalog.FileName);
        BuildingCatalog.Configure(File.ReadAllBytes(Path.Combine(disc,"buildings.bin")));
        using var buffer=new MemoryStream();
        using var output=new BinaryWriter(buffer);
        output.Write(BuildingMemoryCatalog.Magic);
        output.Write(BuildingCatalog.Count);
        for(int type=0;type<BuildingCatalog.Count;type++)
        for(int part=0;part<BuildingMemoryCatalog.Parts;part++){
            string name=BuildingMemoryCatalog.Name(BuildingCatalog.Get(type),part);
            foreach(bool plain in new[]{false,true}){
                string file=TexturePolicy.BuildingModelFile(name,plain);
                var plan=ModelMemoryPlan.Estimate(File.ReadAllBytes(Path.Combine(disc,file)));
                if(plan.SharedBytes>256*1024||plan.InstanceBytes>16*1024)
                    throw new InvalidDataException("Building exceeds loader limits: "+file);
                output.Write(plan.PackageBytes);
                output.Write(plan.OneInstancePeak);
            }
        }
        byte[] bytes=buffer.ToArray();
        _=new BuildingMemoryCatalog(bytes);
        if(!validate)File.WriteAllBytes(path,bytes);
        else if(!bytes.SequenceEqual(File.ReadAllBytes(path)))
            throw new InvalidDataException("Building memory plan differs from packaged models");
    }
    internal static void Cook(string root)
    {
        byte[] bytes=Create(root,out object[] records);File.WriteAllBytes(Path.Combine(root,"out/disc",DiscName),bytes);
        File.WriteAllText(Path.Combine(root,"out/model-memory-audit.json"),JsonSerializer.Serialize(new{schema=1,loadGuardBytes=ModelMemoryPlan.LoadGuardBytes,model=records},new JsonSerializerOptions{WriteIndented=true})+"\n");
        Console.WriteLine("Villager memory admission: "+ModelMemoryCatalog.Count+" package-bound native allocation plans, "+bytes.Length+" runtime bytes");
        File.WriteAllBytes(Path.Combine(root,"out/disc/villager-appearance-memory.bin"),Appearances(root));
        File.WriteAllBytes(Path.Combine(root,"out/disc",AuthoredDiscName),Authored(root));
    }
    internal static void Validate(string root)
    {
        byte[] expected=Create(root,out _),actual=File.ReadAllBytes(Path.Combine(root,"out/disc",DiscName));
        if(!expected.SequenceEqual(actual))throw new InvalidDataException("Villager memory plan differs from the actual packaged 128px models");
        if(!Appearances(root).SequenceEqual(File.ReadAllBytes(Path.Combine(root,"out/disc/villager-appearance-memory.bin"))))throw new InvalidDataException("Appearance memory plan differs from packaged models");
        if(!Authored(root).SequenceEqual(File.ReadAllBytes(Path.Combine(root,"out/disc",AuthoredDiscName))))throw new InvalidDataException("Authored LOD memory plan differs from packaged models");
    }
    private static byte[] Authored(string root)
    {
        int count=VillagerAuthoredModels.TotalLevels;
        var bytes=new byte[8+count*8];
        BinaryPrimitives.WriteInt32LittleEndian(bytes,0x41414d31);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4),count);
        int index=0;
        foreach(string name in VillagerAuthoredModels.Names)for(int lod=0;lod<VillagerAuthoredModels.Levels(name);lod++){
            var plan=ModelMemoryPlan.Estimate(File.ReadAllBytes(Path.Combine(root,"out/disc",VillagerAuthoredModels.ModelFile(name,lod))));
            ValidateCaps(plan);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8+index*8),plan.PackageBytes);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12+index*8),plan.OneInstancePeak);index++;
        }
        return bytes;
    }
    private static byte[] Appearances(string root)
    {
        var bytes=new byte[8+VillagerAppearance.Count*8];
        BinaryPrimitives.WriteInt32LittleEndian(bytes,0x41564d31);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4),VillagerAppearance.Count);
        for(int id=0;id<VillagerAppearance.Count;id++){
            var plan=ModelMemoryPlan.Estimate(File.ReadAllBytes(Path.Combine(root,"out/disc",VillagerAppearance.Models[id]+"-tex128.dndmodel")));
            ValidateCaps(plan);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8+id*8),plan.PackageBytes);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12+id*8),plan.OneInstancePeak);
        }
        return bytes;
    }
    internal static void Check()
    {
        byte[] source=ModelLodChecks.Grid();ModelMemoryPlan plan=ModelMemoryPlan.Estimate(source);
        foreach(int version in new[]{1,2}){
            byte[] obsolete=(byte[])source.Clone();
            BinaryPrimitives.WriteInt32BigEndian(obsolete.AsSpan(4),version);
            bool memoryRejected=false,lodRejected=false;
            try{_ = ModelMemoryPlan.Estimate(obsolete);}catch(InvalidOperationException){memoryRejected=true;}
            try{_ = ModelLodCooker.Sections(obsolete);}catch(InvalidDataException){lodRejected=true;}
            if(!memoryRejected||!lodRejected)throw new InvalidDataException($"Accepted DNDM v{version} input");
        }
        if(plan.PackageBytes!=source.Length||plan.PackageHash!=ModelMemoryPlan.Hash(source)||plan.SharedBytes<source.Length||plan.InstanceBytes<512||plan.TwoInstancePeak<=plan.OneInstancePeak)throw new InvalidDataException("Invalid model memory estimate");
        var bytes=new byte[16+ModelMemoryCatalog.Count*ModelMemoryCatalog.Stride];
        void Put(int at,int value)=>BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at,4),value);
        Put(0,ModelMemoryCatalog.Magic);Put(4,ModelMemoryCatalog.Version);Put(8,ModelMemoryCatalog.Count);Put(12,ModelMemoryCatalog.Stride);
        for(int i=0;i<ModelMemoryCatalog.Count;i++){int at=16+i*ModelMemoryCatalog.Stride;Put(at,plan.PackageBytes);Put(at+4,unchecked((int)plan.PackageHash));Put(at+8,plan.SharedBytes);Put(at+12,plan.InstanceBytes);Put(at+16,plan.OneInstancePeak);Put(at+20,plan.TwoInstancePeak);}
        var catalog=new ModelMemoryCatalog(bytes);if(catalog.StartupPeak(0,false)!=plan.OneInstancePeak||catalog.StartupPeak(0,true)!=plan.TwoInstancePeak)throw new InvalidDataException("Model memory catalog roundtrip failed");
        if(catalog.FilePeak(0,1,false)!=plan.SharedBytes+plan.InstanceBytes+ModelMemoryPlan.LoadGuardBytes||
            catalog.FilePeak(0,2,true)!=plan.TwoInstancePeak)throw new InvalidDataException("Incorrect direct file or retained player peak");
        var memory=new VisualMemoryPressure();
        memory.Observe(VisualMemoryPressure.SafetyBytes+217*1024,0,0,0);
        memory.RequestReclamation(935*1024,0);
        if(memory.WaitingPeakBytes!=935*1024||memory.BlockedBytes(0)!=0||memory.ReservedBytes!=0)
            throw new InvalidDataException("A background estimate appeared as a foreground allocation");
        if(memory.TryReserve(220*1024,0,true,out _)||memory.BlockedBytes(0)!=220*1024||
            !memory.TryReserve(205*1024,0,true,out int compactTicket))
            throw new InvalidDataException("Building fallback did not fit the available headroom");
        memory.Cancel(compactTicket);
        memory=new VisualMemoryPressure();
        memory.Observe(VisualMemoryPressure.SafetyBytes+4096,0,0,0);
        if(!memory.UnderPressure||memory.BlockedBytes(0)!=0||memory.SpendableBytes!=4096)throw new InvalidDataException("Low watermark reported as a stall");
        if(!memory.TryReserve(1024,0,true,out int ticket)||memory.TryReserve(4096,0,true,out _)||
            memory.BlockedBytes(1)!=4096||memory.SpendableBytes!=3072)throw new InvalidDataException("Missing essential memory wait");
        memory.Cancel(ticket);memory.Observe(VisualMemoryPressure.SafetyBytes+4096,0,0,2);
        if(memory.BlockedBytes(2)!=0)throw new InvalidDataException("Recovered wait was not cleared");
        memory.AllocationFailed(2048,3);
        if(memory.BlockedBytes(4)!=2048||memory.BlockedBytes(3+VisualMemoryPressure.FailureBackoffUs)!=0)throw new InvalidDataException("Incorrect allocator failure wait");
        bool rejected=false;try{catalog.ValidatePackage(0,source.Length+32);}catch(InvalidOperationException){rejected=true;}if(!rejected)throw new InvalidDataException("Mismatched model package accepted");
        Put(16+16,plan.OneInstancePeak-1);rejected=false;try{_ = new ModelMemoryCatalog(bytes);}catch(InvalidOperationException){rejected=true;}if(!rejected)throw new InvalidDataException("Understated model allocation plan accepted");
        source[170]^=1;rejected=false;try{_ = ModelMemoryPlan.Estimate(source);}catch(InvalidOperationException){rejected=true;}if(!rejected)throw new InvalidDataException("Corrupt model memory source accepted");
        foreach(int vertices in new[]{26000,40000}){
            byte[] fixture=ModelLodChecks.Grid(splitSkin:true);var sections=new byte[6][];
            for(int i=0;i<6;i++){int directory=16+i*16,start=BinaryPrimitives.ReadInt32BigEndian(fixture.AsSpan(directory+4,4)),size=BinaryPrimitives.ReadInt32BigEndian(fixture.AsSpan(directory+8,4));sections[i]=fixture.AsSpan(start,size).ToArray();}
            byte[] original=sections[1];int oldVertices=BinaryPrimitives.ReadInt32BigEndian(original.AsSpan(16,4)),indices=BinaryPrimitives.ReadInt32BigEndian(original.AsSpan(20,4));var expanded=new byte[64+vertices*32+indices*2];original.AsSpan(0,64).CopyTo(expanded);BinaryPrimitives.WriteInt32BigEndian(expanded.AsSpan(16,4),vertices);
            for(int i=0;i<vertices;i++)original.AsSpan(64+(i%oldVertices)*32,32).CopyTo(expanded.AsSpan(64+i*32));original.AsSpan(64+oldVertices*32).CopyTo(expanded.AsSpan(64+vertices*32));sections[1]=expanded;
            rejected=false;try{ValidateCaps(ModelMemoryPlan.Estimate(ModelLodCooker.Package(sections)));}catch(InvalidDataException){rejected=true;}if(!rejected)throw new InvalidDataException("A model/instance loader cap could be exceeded by an emitted memory plan");
        }
        Console.WriteLine("Model memory cooking checks passed: bounded plans, schema roundtrip, tampering and mismatched packages");
    }
}
