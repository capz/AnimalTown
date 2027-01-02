using AnimalTown;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using DolphinDotNet.Imaging;

// Convert the authoring banks to independent DNDM v3 draw parts. One package per
// wall preserves camera culling. Identical GX textures share the SDK pixel cache.
internal static class RoomModels
{
    internal static IEnumerable<string> Files()
    {
        foreach(var item in Catalog.Items.Where(i=>(i.Flags&ItemFlags.Place)!=0))
            yield return $"furniture-{item.Id}.dndmodel";
        for(int room=0;room<4;room++)for(int part=0;part<4;part++)
            yield return $"interior-{room}-{part}.dndmodel";
    }

    internal static void Cook(string root)
    {
        string models=Path.Combine(root,"assets/models"),disc=Path.Combine(root,"out/disc");
        using var bank=new BinaryReader(File.OpenRead(Path.Combine(models,"furniture/furniture.bin")));
        if(bank.ReadUInt32()!=0x32465441)throw new InvalidDataException("Invalid furniture bank");
        foreach(var item in Catalog.Items.Where(i=>(i.Flags&ItemFlags.Place)!=0)){
            if(bank.ReadUInt16()!=item.Id)throw new InvalidDataException("Unexpected furniture order");
            Write(bank,disc,$"furniture-{item.Id}",null);
        }
        End(bank);
        string directory=Path.Combine(models,"interiors/shops");
        var texture=ShopTexture(File.ReadAllBytes(Path.Combine(directory,"shops.rgb")));
        for(int room=0;room<4;room++){
            using var shop=new BinaryReader(File.OpenRead(Path.Combine(directory,$"shop{room}.bin")));
            if(shop.ReadUInt32()!=0x31535441)throw new InvalidDataException("Invalid shop bank");
            for(int part=0;part<4;part++)Write(shop,disc,$"interior-{room}-{part}",texture);
            End(shop);
        }
        File.WriteAllLines(Path.Combine(root,"out/room-assets.txt"),Files());
        foreach(string name in new[]{"furniture.bin","shop0.bin","shop1.bin","shop2.bin","shop3.bin","shops.rgb"})
            File.Delete(Path.Combine(disc,name));
    }

    static void End(BinaryReader r)
    {
        if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Trailing room geometry");
    }

    static void Put(byte[] bytes,int at,int value)=>BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(at),value);
    static void Float(byte[] bytes,int at,float value)=>Put(bytes,at,BitConverter.SingleToInt32Bits(value));

    static byte[] ShopTexture(byte[] rgb565)
    {
        if(rgb565.Length!=64*64*2)throw new InvalidDataException("Invalid shop palette");
        var source=new byte[32+rgb565.Length];
        foreach(var (offset,value) in new[]{(8,4),(12,64),(16,64)})
            BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(offset),value);
        rgb565.CopyTo(source,32);
        var record=new byte[28+(64*64+32*32)*4];
        Put(record,0,64);Put(record,4,64);Put(record,8,2);Put(record,20,1);Put(record,24,record.Length-28);
        int at=28;
        foreach(int edge in new[]{64,32}){
            var rgba=new byte[edge*edge*4];
            TexturePixels.Resample(source,0,0,64,64,rgba,edge,edge);
            TexturePixels.Encode(rgba,edge,edge,6).CopyTo(record,at);
            at+=rgba.Length;
        }
        var compressed=ModelTexture.Compress(record);
        var section=new byte[4+compressed.Length];Put(section,0,1);compressed.CopyTo(section,4);
        return section;
    }

    static void Write(BinaryReader input,string disc,string name,byte[]? texture)
    {
        int count=input.ReadUInt16(),indices=input.ReadUInt16();
        if(count<3||count>5000||indices<3||indices>15000||indices%3!=0)
            throw new InvalidDataException("Invalid room mesh "+name);
        var node=new byte[112];Put(node,0,1);Put(node,4,-1);
        Encoding.ASCII.GetBytes(name).CopyTo(node,8);
        for(int i=96;i<112;i+=4)Float(node,i,1); // identity quaternion W and scale
        // One mesh. The 4-byte count, 44-byte header and stride tag occupy
        // 52 bytes, so the first GX vertex starts at byte 64.
        const int start=64,stride=16;
        int indexStart=start+count*stride;
        var mesh=new byte[indexStart+indices*2];
        Put(mesh,0,1);Put(mesh,8,-1);Put(mesh,16,count);Put(mesh,20,indices);Put(mesh,48,stride);
        var min=new Vector3(float.MaxValue);var max=new Vector3(float.MinValue);
        for(int i=0;i<count;i++){
            int at=start+stride*i;
            short x=input.ReadInt16(),y=input.ReadInt16(),z=input.ReadInt16();
            var p=new Vector3(x,y,z)*.001f;
            min=Vector3.Min(min,p);max=Vector3.Max(max,p);
            BinaryPrimitives.WriteInt16BigEndian(mesh.AsSpan(at),x);
            BinaryPrimitives.WriteInt16BigEndian(mesh.AsSpan(at+2),y);
            BinaryPrimitives.WriteInt16BigEndian(mesh.AsSpan(at+4),z);
            if(texture!=null){
                BinaryPrimitives.WriteUInt16BigEndian(mesh.AsSpan(at+8),input.ReadUInt16());
                BinaryPrimitives.WriteUInt16BigEndian(mesh.AsSpan(at+10),input.ReadUInt16());
                mesh[at+12]=mesh[at+13]=mesh[at+14]=input.ReadByte();
            }else for(int c=0;c<3;c++)mesh[at+12+c]=input.ReadByte();
            mesh[at+15]=255;
        }
        for(int c=0;c<3;c++){Float(mesh,24+c*4,min[c]);Float(mesh,36+c*4,max[c]);}
        for(int i=0;i<indices;i++){
            ushort index=input.ReadUInt16();
            if(index>=count)throw new InvalidDataException("Invalid index in "+name);
            // The textured shop banks retain glTF CCW triangles. Convert
            // to GX clockwise here while preserving baked lighting and UVs.
            int slot=i;
            if(texture!=null&&i%3!=0)slot+=i%3==1?1:-1;
            BinaryPrimitives.WriteUInt16BigEndian(mesh.AsSpan(indexStart+2*slot),index);
        }
        var material=new byte[44];Put(material,0,1);
        for(int i=4;i<=16;i+=4)Float(material,i,1);
        Put(material,20,texture==null?-1:0);Put(material,24,2); // baked, unlit
        Put(material,32,1);Put(material,36,-1); // two sided, no secondary
        byte[] empty=new byte[4];
        var package=ModelLodCooker.Package([node,mesh,material,texture??empty,empty,empty]);
        if(package.Length+16384>128*1024)throw new InvalidDataException("Room part exceeds budget "+name);
        File.WriteAllBytes(Path.Combine(disc,name+".dndmodel"),package);
    }
}
