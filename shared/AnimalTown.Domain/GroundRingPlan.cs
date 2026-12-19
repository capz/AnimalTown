namespace AnimalTown;

// A bounded window over a reusable toroidal vertex allocation. Logical cells
// keep their slot while inside the window; only entering rows/columns change.
public sealed class GroundRingPlan
{
    // Keep the forward origin. The near clip guard reaches six rows behind
    // the camera focus, leaving spare coverage even at a tile boundary.
    public const int Columns=64,Rows=44,Ahead=36;
    public const int VertexCount=Columns*Rows*4,IndexCount=Columns*Rows*6;
    public readonly int[] EnteringRows=new int[Rows],EnteringColumns=new int[Columns];
    public int MinX {get;private set;}
    public int MinZ {get;private set;}
    public int RowCount {get;private set;}
    public int ColumnCount {get;private set;}
    public bool Reset {get;private set;}
    private bool ready;
    public static int Wrap(int value,int length){int n=value%length;return n<0?n+length:n;}
    public static int Vertex(int x,int z)=>(Wrap(z,Rows)*Columns+Wrap(x,Columns))*4;
    public void Prepare(float x,float z,bool invalidate=false)
    {
        int nx=(int)Math.Floor(x)-Columns/2,nz=(int)Math.Floor(z)-Ahead;
        Reset=invalidate||!ready||Math.Abs(nx-MinX)>=Columns||Math.Abs(nz-MinZ)>=Rows;
        RowCount=ColumnCount=0;
        for(int row=nz;row<nz+Rows;row++)if(Reset||row<MinZ||row>=MinZ+Rows)EnteringRows[RowCount++]=row;
        for(int col=nx;col<nx+Columns;col++)if(Reset||col<MinX||col>=MinX+Columns)EnteringColumns[ColumnCount++]=col;
        MinX=nx;MinZ=nz;ready=true;
    }
    // Other materials and every height/shore transition retain patch geometry.
    public static bool Uses(Town town,int x,int z,int material,int sharedMaterial)
    {
        int kind=town.At(x,z);
        return sharedMaterial>=0&&material==sharedMaterial&&TerrainElevation.Mode(town,x,z)==0&&kind!=(int)Terrain.Beach&&!WaterTerrain.IsCoast(kind)&&!WaterSurface.IsWater(town,x,z);
    }
}

    
// Compact index prefixes over the same toroidal vertex slots. The base draw
// keeps only required cells; the full prefix also includes proven snow-covered
// cells. Each partition remains in original physical-slot order.
public sealed class GroundRingIndices
{
    private readonly byte[] membership=new byte[GroundRingPlan.VertexCount/4];
    public readonly ushort[] Indices=new ushort[GroundRingPlan.IndexCount];
    private bool dirty=true;
    public int BaseCount {get;private set;}
    public int FullCount {get;private set;}
    public int ResidentBytes=>membership.Length+Indices.Length*2;
    public bool Active(int vertex)=>membership[vertex/4]!=0;
    public void SetActive(int vertex,bool active)
    {
        int cell=vertex/4;byte old=membership[cell],next=active?(old==0?(byte)1:old):(byte)0;
        if(next!=old){membership[cell]=next;dirty=true;}
    }
    public void SetCovered(int vertex,bool covered)
    {
        int cell=vertex/4;byte old=membership[cell];if(old==0)return;
        byte next=covered?(byte)2:(byte)1;if(next!=old){membership[cell]=next;dirty=true;}
    }
    public bool Rebuild()
    {
        if(!dirty)return false;
        int n=0;
        for(int pass=1;pass<=2;pass++){
            for(int cell=0;cell<membership.Length;cell++)if(membership[cell]==pass){
                int v=cell*4;
                Indices[n++]=(ushort)v;Indices[n++]=(ushort)(v+1);Indices[n++]=(ushort)(v+2);
                Indices[n++]=(ushort)v;Indices[n++]=(ushort)(v+2);Indices[n++]=(ushort)(v+3);
            }
            if(pass==1)BaseCount=n;
        }
        FullCount=n;dirty=false;return true;
    }
}

