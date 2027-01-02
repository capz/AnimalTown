namespace AnimalTown;

// One section spans two fine cells. Blocks and single-section ramps both have
// a 2x2m footprint and a 2m rise. A second tier uses the same shapes at a 2m
// base. Existing modes 0..9 retain their meaning in saved towns.
public static class TerrainElevation
{
    public const float Section=2,Height=2;
    public const byte Flat=0,Block=1,RampNorth=2,RampEast=3,RampSouth=4,RampWest=5;
    public const byte CornerUpLeft=6,CornerUpRight=7,CornerDownLeft=8,CornerDownRight=9,TierStride=10,MaximumMode=19;
    public const float MaximumHeight=Height*2;
    public static int Shape(int mode)=>mode%TierStride;
    public static float Base(int mode)=>mode/TierStride*Height;
    public static bool IsCorner(int mode)=>Shape(mode)>=CornerUpLeft;
    public static bool IsLevel(int mode)=>Shape(mode)<=Block;
    public static byte Mode(Town town,int x,int z)=>town.Inside(x,z)?town.Elevation[z*Town.Width+x]:(byte)0;
    public static float AtCell(Town town,int cellX,int cellZ,float x,float z)
    {
        int terrain=town.At(cellX,cellZ);if(terrain==(int)Terrain.Water)return BaseAtCell(town,cellX,cellZ,x,z)+WaterTerrain.RiverHeight;if(WaterTerrain.IsSea(town,cellX,cellZ))return BaseAtCell(town,cellX,cellZ,x,z)+WaterSurface.Height;if(WaterTerrain.IsCoast(terrain))return Height;if(terrain==(int)Terrain.Beach)return BeachAtCell(town,cellX,cellZ,x,z);return BaseAtCell(town,cellX,cellZ,x,z);
    }
    // Match the floor's two triangles (A-B-C, A-C-D), including corner
    // beaches. Bilinear interpolation would float feet over the diagonal.
    private static float BeachAtCell(Town town,int cx,int cz,float x,float z)
    {
        float u=Math.Max(0,Math.Min(1,x-cx)),v=Math.Max(0,Math.Min(1,z-cz));
        float a=BeachCorner(town,cx,cz,cx,cz),b=BeachCorner(town,cx,cz,cx+1,cz);
        float c=BeachCorner(town,cx,cz,cx+1,cz+1),d=BeachCorner(town,cx,cz,cx,cz+1);
        return u>=v?a+(b-a)*u+(c-b)*v:a+(c-d)*u+(d-a)*v;
    }
    private static float BeachCorner(Town town,int cx,int cz,int x,int z)
    {
        bool shore=WaterTerrain.IsSea(town,x-1,z-1)||WaterTerrain.IsSea(town,x,z-1)||WaterTerrain.IsSea(town,x-1,z)||WaterTerrain.IsSea(town,x,z);
        return shore?WaterSurface.Height:BaseAtCell(town,cx,cz,x,z);
    }
    private static float BaseAtCell(Town town,int cellX,int cellZ,float x,float z)
    {
        int encoded=Mode(town,cellX,cellZ),mode=Shape(encoded);float bottom=Base(encoded);if(mode==0)return bottom;if(mode==Block)return bottom+Height;
        float lx=Math.Max(0,Math.Min(2,x-cellX/2*2)),lz=Math.Max(0,Math.Min(2,z-cellZ/2*2));
        if(mode>=CornerUpLeft)return bottom+(TerrainCliffGeometry.Raised(mode-2,lx,lz)?Height:0);
        return bottom+(mode==RampNorth?2-lz:mode==RampEast?lx:mode==RampSouth?lz:mode==RampWest?2-lx:0);
    }
    public static float At(Town town,float x,float z)=>x<0||z<0?0:AtCell(town,(int)x,(int)z,x,z);
    public static bool Traverse(Town town,float ax,float az,float bx,float bz)
    {
        if(!town.Inside((int)ax,(int)az)||!town.Inside((int)bx,(int)bz)||ax<0||az<0||bx<0||bz<0)return false;
        // Sloped banks are still water footprints. Clip exactly so a short
        // diagonal cannot slip through a wet corner between height samples.
        for(int cz=(int)Math.Min(az,bz);cz<=(int)Math.Max(az,bz);cz++)for(int cx=(int)Math.Min(ax,bx);cx<=(int)Math.Max(ax,bx);cx++){
            if(!WaterSurface.IsWater(town,cx,cz))continue;float lo=0,hi=1,dx=bx-ax,dz=bz-az;
            if(!Clip(ax,dx,cx,cx+1,ref lo,ref hi)||!Clip(az,dz,cz,cz+1,ref lo,ref hi)||hi-lo<.000001f)continue;
            float mid=(lo+hi)*.5f;if((int)(ax+dx*mid)==cx&&(int)(az+dz*mid)==cz)return false;
        }
        // Exact clipping catches even a very short passage through a high
        // triangle at a corner; sampling alone can tunnel across its tip.
        for(int oz=(int)Math.Min(az,bz)/2*2;oz<=(int)Math.Max(az,bz)/2*2;oz+=2)for(int ox=(int)Math.Min(ax,bx)/2*2;ox<=(int)Math.Max(ax,bx)/2*2;ox+=2){
            int mode=Shape(Mode(town,ox,oz));if(mode<CornerUpLeft)continue;
            float lo=0,hi=1,dx=bx-ax,dz=bz-az;
            if(!Clip(ax,dx,ox,ox+2,ref lo,ref hi)||!Clip(az,dz,oz,oz+2,ref lo,ref hi))continue;
            float a=Side(mode,ax+dx*lo-ox,az+dz*lo-oz),b=Side(mode,ax+dx*hi-ox,az+dz*hi-oz);
            if(Math.Min(a,b)<-.00001f&&Math.Max(a,b)>=0)return false;
        }
        float distance=(float)Math.Sqrt((bx-ax)*(bx-ax)+(bz-az)*(bz-az));int steps=Math.Max(1,(int)Math.Ceiling(distance/.2f));float previous=At(town,ax,az);
        for(int i=1;i<=steps;i++){float x=ax+(bx-ax)*i/steps,z=az+(bz-az)*i/steps;if(!town.Walkable((int)x,(int)z))return false;float height=At(town,x,z);if(Math.Abs(height-previous)>distance/steps*1.1f+.04f)return false;previous=height;}return true;
    }
    private static float Side(int mode,float x,float z)=>mode==6?x+z-2:mode==7?z-x:mode==8?x-z:2-x-z;
    private static bool Clip(float a,float d,float min,float max,ref float lo,ref float hi)
    {if(Math.Abs(d)<.000001f)return a>=min&&a<=max;float p=(min-a)/d,q=(max-a)/d;if(p>q){float v=p;p=q;q=v;}lo=Math.Max(lo,p);hi=Math.Min(hi,q);return lo<=hi;}
    public static void Generate(Town town)=>CliffGeneration.Generate(town);
}

// Original NH-inspired heightfield generation, using the existing shared cliff
// kit. Grow connected patches across acre boundaries, then select edge shapes.
// Only new towns call this; the save codecs persist the resulting field.
internal static class CliffGeneration
{
    private const int Columns=Town.Width/2,Rows=Town.Height/2,Cells=Columns*Rows;
    private static int Next(ref uint random,int limit)
    {random=unchecked(random*1664525u+1013904223u);return (int)((random>>8)%(uint)limit);}
    private static int Neighbor(int cell,int direction)=>cell+(direction==0?-Columns:direction==1?1:direction==2?Columns:-1);
    private static void Section(Town town,int cell,int mode)
    {int x=cell%Columns*2,z=cell/Columns*2;for(int dz=0;dz<2;dz++)for(int dx=0;dx<2;dx++)town.Elevation[(z+dz)*Town.Width+x+dx]=(byte)mode;}
    private static bool Clear(Town town,int cell,int mode)
    {
        int x=cell%Columns*2,z=cell/Columns*2;
        if(x<2||z<2||x>=Town.Width-2||z>=Town.Height-42)return false;
        for(int dz=0;dz<2;dz++)for(int dx=0;dx<2;dx++)
            if(town.At(x+dx,z+dz)!=(int)Terrain.Grass||town.InReserve(x+dx,z+dz)||town.Helipad.ArrivalLaneContains(x+dx,z+dz)||x+dx<80&&z+dz<42||TerrainElevation.Mode(town,x+dx,z+dz)!=mode)return false;
        return true;
    }
    internal static void Generate(Town town)
    {
        Array.Clear(town.Elevation,0,town.Elevation.Length);
        uint random=unchecked((uint)town.Seed^0xb5297a4du);
        var allowed=new bool[Cells];var mask=new bool[Cells];var list=new int[Cells];var seen=new bool[Cells];var queue=new int[Cells];
        int placed=0;
        for(int attempt=0;attempt<48&&placed<3;attempt++){
            for(int z=1;z<Rows-1;z++)for(int x=1;x<Columns-1;x++){
                int cell=z*Columns+x;bool clear=true;
                // A section of lower land separates cliffs from rivers,
                // services, the coast and other independently grown patches.
                for(int dz=-1;dz<=1&&clear;dz++)for(int dx=-1;dx<=1;dx++)if(!Clear(town,cell+dz*Columns+dx,0)){clear=false;break;}
                allowed[cell]=clear;
            }
            int count=Grow(allowed,mask,list,64+Next(ref random,49),ref random);
            if(count<24||!FillHoles(allowed,mask,seen,queue))continue;
            Paint(town,mask,0);
            if(!Ramp(town,mask,0,ref random)){Restore(town,mask,0);continue;}
            placed++;
            // Erode the lower platform before growing its upper tier. The
            // setback leaves a walkable ledge and avoids stacked sheer walls.
            Array.Clear(allowed,0,allowed.Length);
            for(int z=2;z<Rows-2;z++)for(int x=2;x<Columns-2;x++){
                int cell=z*Columns+x;bool clear=true;
                for(int dz=-1;dz<=1&&clear;dz++)for(int dx=-1;dx<=1;dx++)if(!mask[cell+dz*Columns+dx]||!Clear(town,cell+dz*Columns+dx,TerrainElevation.Block)){clear=false;break;}
                allowed[cell]=clear;
            }
            count=Grow(allowed,mask,list,12+Next(ref random,17),ref random);
            if(count<4||!FillHoles(allowed,mask,seen,queue))continue;
            Paint(town,mask,1);
            if(!Ramp(town,mask,1,ref random))Restore(town,mask,TerrainElevation.Block);
        }
    }
    private static int Grow(bool[] allowed,bool[] mask,int[] list,int target,ref uint random)
    {
        Array.Clear(mask,0,mask.Length);int root=-1,candidates=0;
        for(int z=1;z<Rows-2;z++)for(int x=1;x<Columns-2;x++){
            int cell=z*Columns+x;
            if(allowed[cell]&&allowed[cell+1]&&allowed[cell+Columns]&&allowed[cell+Columns+1]&&Next(ref random,++candidates)==0)root=cell;
        }
        if(root<0)return 0;
        int count=0;
        for(int attempt=0;attempt<800&&count<target;attempt++){
            int cell=count==0?root:list[Next(ref random,count)],x=cell%Columns-Next(ref random,2),z=cell/Columns-Next(ref random,2);
            if(x<1||z<1||x>=Columns-2||z>=Rows-2||Math.Abs(x-root%Columns)>9||Math.Abs(z-root/Columns)>7)continue;
            cell=z*Columns+x;
            if(!allowed[cell]||!allowed[cell+1]||!allowed[cell+Columns]||!allowed[cell+Columns+1])continue;
            for(int dz=0;dz<2;dz++)for(int dx=0;dx<2;dx++){
                int next=cell+dz*Columns+dx;if(mask[next])continue;mask[next]=true;list[count++]=next;
            }
        }
        return count;
    }
    private static bool FillHoles(bool[] allowed,bool[] mask,bool[] seen,int[] queue)
    {
        Array.Clear(seen,0,seen.Length);int front=0,back=1;queue[0]=0;seen[0]=true;
        while(front<back){int cell=queue[front++],x=cell%Columns,z=cell/Columns;
            for(int d=0;d<4;d++){
                if(d==0&&z==0||d==1&&x==Columns-1||d==2&&z==Rows-1||d==3&&x==0)continue;
                int next=Neighbor(cell,d);if(!seen[next]&&!mask[next]){seen[next]=true;queue[back++]=next;}
            }
        }
        for(int cell=0;cell<Cells;cell++)if(!seen[cell]&&!mask[cell]){if(!allowed[cell])return false;mask[cell]=true;}
        return true;
    }
    private static void Paint(Town town,bool[] mask,int tier)
    {
        for(int z=1;z<Rows-1;z++)for(int x=1;x<Columns-1;x++){
            int cell=z*Columns+x;if(!mask[cell])continue;
            bool n=mask[cell-Columns],e=mask[cell+1],s=mask[cell+Columns],w=mask[cell-1];int shape=TerrainElevation.Block;
            if(!n&&!w&&s&&e)shape=TerrainElevation.CornerUpLeft;
            else if(!n&&!e&&s&&w)shape=TerrainElevation.CornerUpRight;
            else if(!s&&!w&&n&&e)shape=TerrainElevation.CornerDownLeft;
            else if(!s&&!e&&n&&w)shape=TerrainElevation.CornerDownRight;
            Section(town,cell,tier*TerrainElevation.TierStride+shape);
        }
    }
    private static void Restore(Town town,bool[] mask,int mode)
    {for(int cell=0;cell<Cells;cell++)if(mask[cell])Section(town,cell,mode);}
    private static bool Ramp(Town town,bool[] mask,int tier,ref uint random)
    {
        int chosen=-1,direction=0,candidates=0,low=tier==0?0:TerrainElevation.Block,high=tier*TerrainElevation.TierStride+TerrainElevation.Block;
        for(int z=2;z<Rows-2;z++)for(int x=2;x<Columns-2;x++){
            int cell=z*Columns+x;if(mask[cell]||!Clear(town,cell,low))continue;
            for(int d=0;d<4;d++){
                int inside=Neighbor(cell,d);if(!mask[inside]||!Clear(town,inside,high)||!Clear(town,Neighbor(cell,(d+2)%4),low))continue;
                if(!Clear(town,Neighbor(cell,(d+1)%4),low)||!Clear(town,Neighbor(cell,(d+3)%4),low))continue;
                if(Next(ref random,++candidates)==0){chosen=cell;direction=d;}
            }
        }
        if(chosen<0)return false;
        Section(town,chosen,tier*TerrainElevation.TierStride+TerrainElevation.RampNorth+direction);return true;
    }
}
