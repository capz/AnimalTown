using System.Buffers.Binary;
using AnimalTown;

internal static class ModelTextureMipChecks
{
    internal static byte[] Fixture()
    {
        byte[][] sections=ModelLodCooker.Sections(ModelLodChecks.Grid());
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
        var full=ModelLodCooker.Sections(original);var small=ModelLodCooker.Sections(low);
        for(int i=0;i<6;i++)if(i!=3)Check(full[i].SequenceEqual(small[i]),"Unexpected change outside the atlas");
        Check(high.Length==65536&&mid.Length==16384&&full[3].AsSpan(32).SequenceEqual(high.Concat(mid).ToArray()),"Authored mip pixels changed");
        Check(small[3].Length==32+4096&&original.Length-low.Length==77824,"32px payload must be independent");
        var image=small[3];BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(8),6);BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(12),32);
        for(int y=0;y<32;y++)for(int x=0;x<32;x++)
            Check(TexturePixels.Pixel(image,x,y)==((uint)(8*x+2)<<24|(uint)(8*y+2)<<16|255),"Wrong 2x2 filter or GX tile order");
        var plan=ModelMemoryPlan.Estimate(low);
        Check(plan.OneInstancePeak<ModelMemoryPlan.Estimate(original).OneInstancePeak-220000,"Low mip should reduce admission");
        Check(VillagerLod.TextureEdge(59.9f,32)==32&&VillagerLod.TextureEdge(60,32)==64,"64 px upgrade threshold");
        Check(VillagerLod.TextureEdge(99.9f,64)==64&&VillagerLod.TextureEdge(100,64)==128,"128 px upgrade threshold");
        Check(VillagerLod.TextureEdge(53.9f,64)==32&&VillagerLod.TextureEdge(54,64)==64,"64 px hysteresis");
        Check(VillagerLod.TextureEdge(91.9f,128)==64&&VillagerLod.TextureEdge(92,128)==128,"128 px hysteresis");
        Check(VillagerLod.TextureEdge(50,128)==32&&VillagerLod.TextureEdge(100,32)==128,"Projected LOD can cross both thresholds");
        Console.WriteLine("Villager mip checks passed for 32/64/128, tiled sampling, geometry preservation, hysteresis and admission");
    }
}
