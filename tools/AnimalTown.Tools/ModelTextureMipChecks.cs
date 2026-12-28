using System.Buffers.Binary;
using AnimalTown;

internal static class ModelTextureMipChecks
{
    internal static byte[] Fixture(bool emissionOnly=false)
    {
        byte[][] sections=ModelLodCooker.Sections(ModelLodChecks.Grid());
        // A single mesh referencing atlas 0, either directly or via emission.
        byte[] material=new byte[44];sections[2]=material;
        void Field(int at,int value)=>BinaryPrimitives.WriteInt32BigEndian(material.AsSpan(at),value);
        Field(0,1);
        for(int at=4;at<=16;at+=4)Field(at,BitConverter.SingleToInt32Bits(emissionOnly&&at<16?0:1));
        Field(20,emissionOnly?-1:0);Field(28,BitConverter.SingleToInt32Bits(.5f));Field(32,1);
        Field(36,emissionOnly?0:-1);Field(40,emissionOnly?2:0);
        byte[] tx=new byte[32+81920];sections[3]=tx;
        void Put(int at,int value)=>BinaryPrimitives.WriteInt32BigEndian(tx.AsSpan(at,4),value);
        Put(0,1);Put(4,128);Put(8,128);Put(12,2);Put(28,81920);
        for(int i=32;i<32+65536;i++)tx[i]=(byte)i;
        byte[] rgba=new byte[64*64*4];
        for(int i=0;i<64*64;i++){rgba[i*4]=(byte)(i%64*4);rgba[i*4+1]=(byte)(i/64*4);rgba[i*4+3]=255;}
        TexturePixels.Encode(rgba,64,64,6).CopyTo(tx,32+65536);
        return ModelLodCooker.Package(sections,2);
    }
    internal static void Run()
    {
        void Check(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
        byte[] original=Fixture(),low=ModelTextureMips.Split(original,out var mid,out var high);
        Check(ModelTextureCook.Cook(original)==original,"Smooth-alpha chain was compressed");
        var opaque=ModelLodCooker.Sections(original);
        for(int tile=32;tile<opaque[3].Length;tile+=64)
            for(int j=0;j<32;j+=2)opaque[3][tile+j]=255;
        byte[] packed=ModelTextureCook.Cook(ModelLodCooker.Package(opaque,2),streamed:true);
        Check(ModelTextureCook.Cook(packed,streamed:true)==packed,"Second cook changed the CMPR chain");
        byte[] resident=ModelTextureMips.Split(packed,out var medium,out var fine);
        var baseTexture=ModelLodCooker.Sections(resident)[3];
        Check(baseTexture.Length==32+512&&medium.Length==2048&&fine.Length==8192,"CMPR page dimensions");
        Check(BinaryPrimitives.ReadInt32BigEndian(baseTexture.AsSpan(24))==DolphinDotNet.Imaging.ModelTexture.Cmpr&&
            BinaryPrimitives.ReadUInt32BigEndian(resident.AsSpan(116))==ModelMemoryPlan.Hash(medium)&&
            BinaryPrimitives.ReadUInt32BigEndian(resident.AsSpan(120))==ModelMemoryPlan.Hash(fine),"CMPR descriptor or page hash");
        opaque[3][32+65536]=0;
        byte[] cutout=ModelLodCooker.Package(opaque,2);
        Check(ModelTextureCook.Cook(cutout,streamed:true)==cutout,"Filtered cutout chain lost coverage");
        byte[] emissive=Fixture(emissionOnly:true);
        try{ModelTextureMips.Split(emissive,out _,out _);throw new Exception("Unlit atlas accepted");}catch(InvalidDataException){}
        Check(VillagerLighting.Normalize(emissive)&&emissive.SequenceEqual(original),"Emission-only atlas should match the ordinary lit material exactly");
        Check(!VillagerLighting.Normalize(emissive)&&emissive.SequenceEqual(original),"Lit atlas changed on repeat cooking");
        var mixed=ModelLodCooker.Sections(original);
        void SetField(int at,int value)=>BinaryPrimitives.WriteInt32BigEndian(mixed[2].AsSpan(4+at),value);
        SetField(32,0);SetField(36,2);
        byte[] combined=ModelLodCooker.Package(mixed,2);
        Check(!VillagerLighting.Normalize(combined),"A material with its own lit base lost its emission");
        SetField(20,3); // alpha test and unlit
        byte[] flagged=ModelLodCooker.Package(mixed,2);
        SetField(20,1);
        Check(VillagerLighting.Normalize(flagged)&&flagged.SequenceEqual(ModelLodCooker.Package(mixed,2)),"Only the unlit flag should be cleared");
        byte[] record=new byte[EyeRecord.Length];
        "ATEY"u8.CopyTo(record);record[4]=1;record[6]=2;record[8]=6;record[9]=20;
        record[43]=record[51]=record[57]=record[59]=50;
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(68),2166136261);
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(92),EyeRecord.Hash(record));
        byte[] withEyes=ModelEyes.Import(original,record,0);
        byte[] reduced=ModelLodCooker.Simplify(withEyes,out _,out _);
        byte[] split=ModelTextureMips.Split(reduced,out _,out _);
        Check(ModelEyes.Read(split)!.SequenceEqual(record),"Eye profile lost during LOD or mip cooking");
        Check(EyeRecord.Resolve(record,20)==20&&EyeRecord.Resolve(record,-1)==6&&EyeRecord.Resolve(record,3)==6,"Eye policy");
        var palette=new byte[TintPalette.Length];
        "TNT1"u8.CopyTo(palette);palette[100]=123;palette[103]=65;palette[104]=65;
        BinaryPrimitives.WriteUInt32BigEndian(palette.AsSpan(124),TintPalette.Hash(palette,0));
        Check(TintPalette.Mask(palette,0)==129,"Stable slots");
        const int mask=129;
        Check(TintPalette.Next(mask,7,1)==0&&TintPalette.Next(mask,0,-1)==7&&TintPalette.Resolve(mask,4)==0,"Sparse tint navigation and fallback");
        Check(TintPalette.Neighbor(mask,1,1,0)==7&&TintPalette.Neighbor(mask,1,mask,7)==0,"Resident tint diversity");
        var state=new GameState(7319);
        using(var draft=new OnboardingDraft(state,2,true)){
            draft.SetSpecies(8);
            draft.SetTint(7,mask);
            Check(draft.State.Palette==7&&state.Palette==0,"Tint belongs to the onboarding draft");
            draft.SetSpecies(9);
            Check(draft.State.Palette==0,"Changing species resets the tint");
        }
        foreach(var source in new[]{original,withEyes}){
            byte[] painted=ModelTints.Attach(source,palette);
            var lod=ModelLodCooker.Simplify(painted,out _,out _);
            var mip=ModelTextureMips.Split(lod,out _,out _);
            Check(ModelTints.Read(mip)!.SequenceEqual(palette),"Tint table lost during LOD or mip cooking");
            Check((ModelEyes.Read(mip)??[]).SequenceEqual(ModelEyes.Read(source)??[]),"Tints changed the eye profile");
            mip[^1]^=1;
            try{ModelTints.Read(mip);throw new Exception("Damaged tints accepted");}catch(InvalidDataException){}
        }
        split[^1]^=1;
        try{ModelEyes.Read(split);throw new Exception("Damaged eye profile accepted");}catch(InvalidDataException){}
        var full=ModelLodCooker.Sections(original);var small=ModelLodCooker.Sections(low);
        for(int i=0;i<6;i++)if(i!=3)Check(full[i].SequenceEqual(small[i]),"Unexpected change outside the atlas");
        Check(high.Length==65536&&mid.Length==16384&&full[3].AsSpan(32).SequenceEqual(high.Concat(mid).ToArray()),"Authored mip pixels changed");
        Check(small[3].Length==32+4096&&original.Length-low.Length==77824,"32px payload must be independent");
        var image=small[3];BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(8),6);BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(12),32);
        for(int y=0;y<32;y++)for(int x=0;x<32;x++)
            Check(TexturePixels.Pixel(image,x,y)==((uint)(8*x+2)<<24|(uint)(8*y+2)<<16|255),"Wrong 2x2 filter or GX tile order");
        float band=VillagerLod.TextureBand;
        Check(VillagerLod.TextureAtOffset(0,0)==128&&VillagerLod.TextureAtOffset(0,-band+.01f)==128,"Near band");
        Check(VillagerLod.TextureAtOffset(band,0)==64&&VillagerLod.TextureAtOffset(-band,band)==64,"Middle band");
        Check(VillagerLod.TextureAtOffset(0,-2*band)==32&&VillagerLod.TextureAtOffset(0,-30)==32,"Far band");
        var plan=ModelMemoryPlan.Estimate(low);
        Check(plan.OneInstancePeak<ModelMemoryPlan.Estimate(original).OneInstancePeak-220000,"Low mip should reduce admission");
        Console.WriteLine("Villager mip checks passed for 32/64/128, tiled sampling, geometry preservation, equal distance bands and admission");
    }
}
