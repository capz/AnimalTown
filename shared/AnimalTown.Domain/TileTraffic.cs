namespace AnimalTown;

// Anonymous outdoor tile entries, not frames spent standing on a tile. No
// actor IDs, timestamps or individual routes are retained. Visibility milestones
// are exact; only excess above full opacity is renormalized on overflow.
public sealed class TileTraffic
{
    public const int Bytes=Town.Cells,RefreshTicks=90;
    // Keep the native I4 conversion in tools/native-path-mask.h in sync.
    public const int MinimumVisits=35,FullOpacityVisits=100;
    public readonly byte[] Visits=new byte[Bytes];
    public SnowWear? Snow {get;private set;}
    public bool SnowSuppressed {get;private set;}
    public bool Winter=>!SnowSuppressed&&Snow?.Winter==true;
    // Keep saved wear dormant during a debug override. Only a real season
    // change should discard the town's winter checkpoint.
    public void UpdateSnow(bool winter,bool enabled)
    {
        SnowSuppressed=!enabled;
        if(!winter){if(Snow!=null)SetWinter(false);}
        else if(enabled&&!Winter)SetWinter(true);
    }
    public void SetWinter(bool winter)
    {
        if(winter){Snow??=new SnowWear();Snow.SetWinter(true);}
        else if(Snow!=null){Snow.SetWinter(false);Snow=null;}
    }
    public void ResetSnowForTownEntry(){if(Snow!=null){Snow.SetWinter(false);Snow=null;}}
    private readonly ushort[] histogram=new ushort[256];
    private bool dirty;
    private int ticks;
    public int EligibleVisited {get;private set;}
    public int HighOutliers {get;private set;}
    public int Cutoff {get;private set;}
    public int Normalizations {get;private set;}
    public int OpacityRevision {get;private set;}
    public int CoverageRevision {get;private set;}
    public static int OpacityLevel(int visits)=>visits<MinimumVisits?0:visits>=FullOpacityVisits?15:2+(visits-MinimumVisits)*13/(FullOpacityVisits-MinimumVisits);
    public static int VisitEdgeLevel(int visits)=>visits<=0?0:visits<10?1:visits<MinimumVisits?2:visits<FullOpacityVisits?3:4;
    public void Enter(Town town,int x,int z)
    {
        if(!town.Walkable(x,z))return;
        if(Winter)Snow!.Enter(town,x,z);
        int cell=z*Town.Width+x;
        int before=Visits[cell];
        if(Visits[cell]==255){
            for(int i=0;i<Visits.Length;i++)if(Visits[i]>FullOpacityVisits)
                Visits[i]=(byte)(FullOpacityVisits+(Visits[i]-FullOpacityVisits+1)/2);
            Normalizations++;
        }
        Visits[cell]++;dirty=true;
        if(town.Paths.At(x,z)!=0){
            if(OpacityLevel(before)!=OpacityLevel(Visits[cell]))OpacityRevision++;
            // Snow coverage only distinguishes hidden from visible paths;
            // increasing an already-visible path's alpha leaves it intact.
            if((before<MinimumVisits)!=(Visits[cell]<MinimumVisits))CoverageRevision++;
        }
    }
    // Movement callers pass only successful steps, never spawn/portal/debug
    // relocations. DDA also records intermediate cells if a step spans a tile.
    public void Traverse(Town town,float ax,float az,float bx,float bz)
    {
        if(!(ax>=0&&az>=0&&bx>=0&&bz>=0&&ax<Town.Width&&bx<Town.Width&&az<Town.Height&&bz<Town.Height))return;
        int x=(int)Math.Floor(ax),z=(int)Math.Floor(az),endX=(int)Math.Floor(bx),endZ=(int)Math.Floor(bz);
        if(!town.Inside(x,z)||!town.Inside(endX,endZ))return;
        float dx=bx-ax,dz=bz-az;
        int sx=dx>0?1:-1,sz=dz>0?1:-1;
        float stepX=dx==0?float.PositiveInfinity:1/Math.Abs(dx),stepZ=dz==0?float.PositiveInfinity:1/Math.Abs(dz);
        float nextX=dx==0?float.PositiveInfinity:(dx>0?x+1-ax:ax-x)*stepX;
        float nextZ=dz==0?float.PositiveInfinity:(dz>0?z+1-az:az-z)*stepZ;
        for(int n=0;n<Town.Width+Town.Height&&(x!=endX||z!=endZ);n++){
            if(nextX<nextZ){x+=sx;nextX+=stepX;}
            else if(nextZ<nextX){z+=sz;nextZ+=stepZ;}
            else{x+=sx;z+=sz;nextX+=stepX;nextZ+=stepZ;}
            Enter(town,x,z);
        }
    }
    public void Tick(Town town)
    {if(dirty&&++ticks>=RefreshTicks)Refresh(town);}
    private static bool Eligible(Town town,int cell)
    {
        // Town.At also applies the service-building overlay. Reading Tiles
        // directly would let traffic beneath that footprint become a path.
        int terrain=town.At(cell%Town.Width,cell/Town.Width);
        return (terrain==(int)Terrain.Grass||terrain==(int)Terrain.Camp)&&!TerrainElevation.IsCorner(town.Elevation[cell]);
    }
    private int Quantile(int population,int percent)
    {
        int rank=(population*percent+99)/100,seen=0;
        for(int i=1;i<256;i++){seen+=histogram[i];if(seen>=rank)return i;}
        return 0;
    }
    public void Refresh(Town town)
    {
        var visits=Visits;int length=visits.Length;var bins=histogram;
        Array.Clear(bins,0,bins.Length);int count=0;bool qualified=false;
        for(int i=0;i<length;i++){
            int value=visits[i];
            if(value!=0&&Eligible(town,i)){bins[value]++;count++;if(value>=MinimumVisits)qualified=true;}
        }
        EligibleVisited=count;HighOutliers=0;Cutoff=0;
        if(count>0){
            int q1=Quantile(count,25),q3=Quantile(count,75),fence=q3+(q3-q1)*3/2;
            for(int i=Math.Min(255,fence)+1;i<256;i++)HighOutliers+=bins[i];
            int quota=(count-HighOutliers+4)/5,above=0;
            for(int i=Math.Min(255,fence);i>0;i--){if(above+bins[i]>=quota){Cutoff=i;break;}above+=bins[i];}
            var paths=town.Paths;var packed=paths.Packed;
            if(!qualified){
                // Ordinary new traffic cannot paint a path yet. Inspect four
                // saved styles per packed byte, clearing only actual old bits.
                // Clear() would change the revision/Unconnected semantics.
                int packedLength=packed.Length;
                for(int at=0;at<packedLength;at++){
                    int old=packed[at];if(old==0)continue;
                    for(int offset=0;offset<4;offset++)if(((old>>(offset*2))&3)!=0){
                        int cell=(at<<2)+offset;paths.Set(cell%Town.Width,cell/Town.Width,0);
                    }
                }
            }else{
                int cutoff=Cutoff,ties=quota-above,oldTies=0;
                // Ties below the visibility gate cannot produce painted pixels.
                // Keep their ranking statistics without a second town-wide scan.
                if(cutoff>=MinimumVisits)
                    for(int i=0;i<length;i++)if(visits[i]==cutoff&&((packed[i>>2]>>((i&3)*2))&3)!=0&&Eligible(town,i))oldTies++;
                int keep=Math.Min(ties,oldTies),add=ties-keep;
                for(int i=0;i<length;i++){
                    int old=(packed[i>>2]>>((i&3)*2))&3,value=visits[i];
                    bool paint=false;
                    if(value>=MinimumVisits){
                        if(value>cutoff)paint=Eligible(town,i);
                        else if(value==cutoff&&Eligible(town,i)){
                            if(old!=0&&keep>0){paint=true;keep--;}
                            else if(old==0&&add>0){paint=true;add--;}
                        }
                    }
                    // Most cells remain unpainted. Avoid the coordinate checks,
                    // packed lookup and revision dispatch of Set for those cells.
                    int next=paint?1:0;
                    if(old!=next)paths.Set(i%Town.Width,i/Town.Width,next);
                }
            }
        }else town.Paths.Clear();
        // Paths have their own revision. A footstep never invalidates the
        // immutable terrain archive or any shadow receiver geometry.
        ticks=0;dirty=false;
    }
}
