using AnimalTown;
using System.Buffers.Binary;

// Normalize cooked DNMD faces to the same clockwise GX convention as generated
// terrain. Outward authored normals choose the face direction, including mixed
// winding within one mesh. Never change source GLBs, vertices, UVs, skins or clips.
internal static class NativeModelWinding
{
    internal static void ConvertFile(string path)
    {var bytes=File.ReadAllBytes(path);Normalize(bytes);if(Normalize(bytes)!=0)throw new InvalidDataException("Unstable model winding");File.WriteAllBytes(path,bytes);}
    internal static int Normalize(byte[] bytes)
    {
        int Read(int at)=>checked((int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at,4)));
        uint Hash(int at,int length){uint h=2166136261;for(int i=at;i<at+length;i++)h=unchecked((h^bytes[i])*16777619);return h;}
        if(bytes.Length<160||Read(0)!=0x444e444d||Read(4)!=3||Read(8)!=bytes.Length||Read(12)!=6)throw new InvalidDataException("Invalid model package");
        const int directory=32;int start=Read(directory+4),length=Read(directory+8);
        if(start<160||start%32!=0||length<4||start>bytes.Length-length||BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(directory+12,4))!=Hash(start,length))throw new InvalidDataException("Invalid model mesh section");
        int count=Read(start),at=start+4,changed=0;if(count<1||count>4096)throw new InvalidDataException("Model mesh count");
        for(int mesh=0;mesh<count;mesh++){
            var layout=new ModelMeshLayout(bytes,at,start+length);
            var vertices=new ModelVertices(bytes,layout);
            for(int i=0;i<layout.Indices;i+=3){
                int ia=layout.Index(bytes,i),ib=layout.Index(bytes,i+1),ic=layout.Index(bytes,i+2);
                var a=vertices.Position(ia);var b=vertices.Position(ib);var c=vertices.Position(ic);
                var na=vertices.Normal(ia);var nb=vertices.Normal(ib);var nc=vertices.Normal(ic);
                double ux=(double)b.X-a.X,uy=(double)b.Y-a.Y,uz=(double)b.Z-a.Z;
                double vx=(double)c.X-a.X,vy=(double)c.Y-a.Y,vz=(double)c.Z-a.Z;
                double nx=(double)na.X+nb.X+nc.X,ny=(double)na.Y+nb.Y+nc.Y,nz=(double)na.Z+nb.Z+nc.Z;
                double dot=(uy*vz-uz*vy)*nx+(uz*vx-ux*vz)*ny+(ux*vy-uy*vx)*nz;
                if(!double.IsFinite(dot))throw new InvalidDataException("Non-finite model triangle");
                if(dot>0){
                    int width=layout.IndexSize,p=layout.IndexStart+(i+1)*width;
                    for(int j=p;j<p+width;j++)(bytes[j],bytes[j+width])=(bytes[j+width],bytes[j]);
                    changed++;
                }
            }
            at=layout.End;
        }
        if(at!=start+length)throw new InvalidDataException("Model mesh trailing bytes");
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(directory+12,4),Hash(start,length));return changed;
    }
}
