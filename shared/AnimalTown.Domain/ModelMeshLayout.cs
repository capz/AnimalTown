using System.Buffers.Binary;

namespace AnimalTown;

// Offsets in a v3 geometry section or in an aligned package containing it.
// All counts and byte ranges are checked before exposing any vertex or index.
public readonly struct ModelMeshLayout
{
    public readonly int Skin, Vertices, Indices, Stride, Data, IndexStart, IndexSize, End;
    public ModelMeshLayout(byte[] bytes,int header,int end)
    {
        if(header<0||end>bytes.Length||header>end-48)throw new InvalidDataException("Truncated DNDM mesh header");
        int Read(int offset)=>BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(header+offset,4));
        Skin=Read(4);Vertices=Read(12);Indices=Read(16);Stride=Read(44);
        if(Skin < -1||Vertices is <1 or >1000000||Indices is <3 or >3000000||Indices%3!=0||
           !(Stride==80||(Skin<0?Stride is 16 or 24:Stride==32)))
            throw new InvalidDataException("Invalid DNDM vertex layout");
        Data=checked(header+48+31)&~31;
        IndexSize=Vertices<=65536?2:4;
        IndexStart=checked(Data+Vertices*Stride);
        End=checked(IndexStart+Indices*IndexSize);
        if(End>end)throw new InvalidDataException("Truncated DNDM mesh payload");
    }
    public int Index(byte[] bytes,int i)
    {
        if((uint)i>=Indices)throw new ArgumentOutOfRangeException(nameof(i));
        var s=bytes.AsSpan(IndexStart+i*IndexSize,IndexSize);
        int value=IndexSize==2?BinaryPrimitives.ReadUInt16BigEndian(s):BinaryPrimitives.ReadInt32BigEndian(s);
        if((uint)value>=Vertices)throw new InvalidDataException("Invalid DNDM vertex index");
        return value;
    }
}
