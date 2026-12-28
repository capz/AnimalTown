using System.Buffers.Binary;
using AnimalTown;

// DNMD v2 adds emission after diffuse lighting. Several villager exports put
// their entire atlas there over a black, untextured base. Bind that same atlas
// as albedo so both the normal lighting and local lights see the body color.
internal static class VillagerLighting
{
    private const int Stride=40,Unlit=2,Emission=2;
    private static int Int(byte[] b,int at)=>BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at));
    private static void Put(byte[] b,int at,int value)=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at),value);

    private static bool EmissionOnly(byte[] materials,int at)=>
        Int(materials,at+36)==Emission&&Int(materials,at+16)==-1&&Int(materials,at+32)>=0&&
        Int(materials,at)==0&&Int(materials,at+4)==0&&Int(materials,at+8)==0;

    private static void CheckLayout(byte[] materials)
    {
        if(Int(materials,0)<1||materials.Length!=4L+Stride*(long)Int(materials,0))
            throw new InvalidDataException("Invalid villager v2 material table.");
    }

    internal static void RequireLit(byte[] materials)
    {
        CheckLayout(materials);
        for(int at=4;at<materials.Length;at+=Stride)
            if((Int(materials,at+20)&Unlit)!=0||EmissionOnly(materials,at))
                throw new InvalidDataException("Villager material bypasses diffuse lighting.");
    }

    internal static bool Normalize(byte[] package)
    {
        var sections=ModelLodCooker.Sections(package);
        if(Int(package,4)!=2)throw new InvalidDataException("Expected a v2 villager model.");
        byte[] materials=sections[2];
        CheckLayout(materials);
        bool changed=false;
        for(int at=4;at<materials.Length;at+=Stride){
            int mode=Int(materials,at+20);
            if((mode&Unlit)!=0){Put(materials,at+20,mode&~Unlit);changed=true;}
            if(!EmissionOnly(materials,at))continue;
            int atlas=Int(materials,at+32);
            if(atlas>=Int(sections[3],0))throw new InvalidDataException("Missing villager color atlas.");
            for(int channel=0;channel<3;channel++)Put(materials,at+4*channel,BitConverter.SingleToInt32Bits(1));
            Put(materials,at+16,atlas);
            Put(materials,at+32,-1);
            Put(materials,at+36,0);
            changed=true;
        }
        if(changed){
            materials.CopyTo(package,Int(package,52));
            Put(package,60,unchecked((int)ModelMemoryPlan.Hash(materials)));
        }
        return changed;
    }
}
