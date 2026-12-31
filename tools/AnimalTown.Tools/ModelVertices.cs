using AnimalTown;
using System.Buffers.Binary;
using System.Numerics;

// Views over the v3 package. Only unpack the components needed by the offline
// checks. LOD generation copies surviving records without another rounding pass.
internal sealed class ModelVertices(byte[] bytes,ModelMeshLayout layout)
{
    internal ReadOnlySpan<byte> Record(int i)
    {
        if((uint)i>=layout.Vertices)throw new InvalidDataException("Invalid mesh vertex");
        return bytes.AsSpan(layout.Data+i*layout.Stride,layout.Stride);
    }
    private static float Scalar(ReadOnlySpan<byte> v,int at)
    {
        float f=BinaryPrimitives.ReadSingleBigEndian(v[at..]);
        return float.IsFinite(f)?f:throw new InvalidDataException("Nonfinite mesh attribute");
    }
    internal Vector3 Position(int i)
    {
        var v=Record(i);
        return layout.Stride==16?
            new Vector3(BinaryPrimitives.ReadInt16BigEndian(v),BinaryPrimitives.ReadInt16BigEndian(v[2..]),BinaryPrimitives.ReadInt16BigEndian(v[4..]))*.001f:
            new Vector3(Scalar(v,0),Scalar(v,4),Scalar(v,8));
    }
    internal Vector3 Normal(int i)
    {
        var v=Record(i);
        if(layout.Stride==16)return Vector3.UnitY;
        if(layout.Stride==80)return new(Scalar(v,12),Scalar(v,16),Scalar(v,20));
        if(v.Slice(12,3).Contains((byte)128))throw new InvalidDataException("Invalid signed normal");
        return new Vector3((sbyte)v[12],(sbyte)v[13],(sbyte)v[14])/127f;
    }
    internal Vector2 Uv(int i)
    {
        var v=Record(i);
        if(layout.Stride==80)return new(Scalar(v,24),Scalar(v,28));
        int at=layout.Stride==16?8:16;
        return new Vector2(BinaryPrimitives.ReadUInt16BigEndian(v[at..]),BinaryPrimitives.ReadUInt16BigEndian(v[(at+2)..]))/65535f;
    }
    internal ReadOnlySpan<byte> Color(int i)=>layout.Stride==80?Record(i).Slice(32,16):Record(i).Slice(layout.Stride==16?12:20,4);
    internal int Joint(int i,int slot)=>layout.Skin<0?0:layout.Stride==32?Record(i)[24+slot]:BinaryPrimitives.ReadInt32BigEndian(Record(i)[(48+slot*4)..]);
    internal float Weight(int i,int slot)=>layout.Skin<0?0:layout.Stride==32?Record(i)[28+slot]/255f:Scalar(Record(i),64+slot*4);
}
