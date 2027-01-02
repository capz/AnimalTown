using AnimalTown.Jobs;

namespace AnimalTown;

public sealed partial class Town
{
    public const int LocalResidentCount=5, VisitorCount=2, NpcActorCount=LocalResidentCount+VisitorCount;
    // Preserve the original sixth slot in archives, including its cottage and job identity.
    public const int SavedVillagerCount=6;
    internal const int PlayerStartX=18, PlayerStartZ=38;
    private const int PopulationColumns=4, PopulationRows=2, PopulationLandDepth=Height-40;
    private const int PopulationSectors=PopulationColumns*PopulationRows;
    private sealed class VisitorSlots
    {
        internal readonly bool KeepLegacyResident;
        internal readonly bool Scheduled;
        internal readonly SavedVisitor[] Records=new SavedVisitor[VisitorCount];
        internal readonly Villager?[] Actors=new Villager?[VisitorCount];
        internal VisitorSlots(bool keepLegacyResident,bool scheduled){KeepLegacyResident=keepLegacyResident;Scheduled=scheduled;}
    }
    private VisitorSlots? visitors;

    internal bool VisitorRoster=>visitors!=null;
    internal bool LegacyResidentPresent=>visitors?.KeepLegacyResident??true;

    public Villager NpcAt(int npc)
    {
        if((uint)(npc-LocalResidentCount)<VisitorCount&&visitors?.Actors[npc-LocalResidentCount] is Villager visitor)return visitor;
        if((uint)npc<SavedVillagerCount)return Residents[npc];
        throw new ArgumentOutOfRangeException(nameof(npc));
    }

    internal SavedVisitor? VisitorAt(int npc,long now)
    {
        int slot=npc-LocalResidentCount;
        if((uint)slot>=VisitorCount||visitors?.Actors[slot]==null)return null;
        var saved=visitors.Records[slot];
        return !visitors.Scheduled||Jobs.ActiveVisit(saved.Identity,now)!=null?saved:null;
    }

    internal void ConfigureVisitors(GameState state,SavedVisitor[] candidates,bool keepLegacy,bool scheduled=false,int hostedHumans=0)
    {
        var current=new VisitorSlots(keepLegacy,scheduled);
        visitors=current;
        int slot=keepLegacy?1:0;
        int limit=VisitorCount-Math.Max(state.Visiting?1:0,hostedHumans)-(keepLegacy?1:0);
        for(int i=0,count=0;i<candidates.Length&&count<limit&&slot<VisitorCount;i++){
            var saved=candidates[i];
            if(saved.TownId==0||saved.TownId==Jobs.TownId||(uint)saved.Slot>=SavedVillagerCount||
                !saved.Identity.IsValid||(uint)saved.Species>=ModelResidencyDemand.SpeciesCount||string.IsNullOrEmpty(saved.Name))continue;
            if(Jobs.FindNpc(saved.Identity)>=0||Jobs.FindPlayer(saved.Identity)>=0||Jobs.PermanentlyRemoved(saved.Identity))continue;
            var first=current.Records[0];
            if(slot>0&&(first.Identity==saved.Identity||first.TownId==saved.TownId&&first.Slot==saved.Slot))continue;
            if(!TryVisitorSpawn(state,out int x,out int z))break;
            var visitor=new Villager{Name=saved.Name,Phrase=saved.Catchphrase,HomeX=-1,HomeZ=-1};
            SetOutdoor(visitor,x,z);
            current.Records[slot]=saved;
            current.Actors[slot]=visitor;
            slot++;count++;
        }
    }

    // Use the same sectors for cottages and their residents. Leave the starting
    // sector free for player plots and place buildings before cliffs and trees.
    private int PlotSector(int npc)
    {
        int offset=(int)((uint)Seed%(PopulationSectors-1));
        int sector=(npc+offset)%(PopulationSectors-1);
        return sector>=Sector(PlayerStartX,PlayerStartZ)?sector+1:sector;
    }

    private void PlaceTownPlots()
    {
        const int width=Width/PopulationColumns,depth=PopulationLandDepth/PopulationRows;
        const int columns=width-10,rows=depth-12;
        uint random=unchecked((uint)Seed^0xd3c58a71u);
        // The last non-player sector gets the pad after all cottage draws.
        for(int plot=0;plot<=SavedVillagerCount;plot++){
            bool pad=plot==SavedVillagerCount;
            int sector=PlotSector(plot);
            int w=pad?HelipadSite.Width:3,depthWithApproach=pad?HelipadSite.Depth+4:5;
            random=unchecked(random*1664525u+1013904223u);
            int start=(int)((random>>8)%(columns*rows));
            // Walk every candidate once, spreading retries across the sector.
            for(int attempt=0;;attempt++){
                if(attempt==columns*rows)throw new InvalidOperationException("No clear town plot");
                int cell=(start+attempt*37)%(columns*rows);
                int x=sector%PopulationColumns*width+4+cell%columns;
                int z=sector/PopulationColumns*depth+4+cell/columns;
                if(!ClearTownPlot(x,z,w,depthWithApproach))continue;
                if(pad)helipad=new HelipadPlot(x,z);
                else{Residents[plot].HomeX=x;Residents[plot].HomeZ=z;}
                Building(x,z,w,pad?HelipadSite.Depth:3);
                break;
            }
        }
    }

    private bool ClearTownPlot(int x,int z,int width,int depthWithApproach)
    {
        for(int j=z-2;j<=z+depthWithApproach;j++)for(int i=x-2;i<=x+width+1;i++)
            if(At(i,j)!=(int)Terrain.Grass||InReserve(i,j)||Koban.Contains(i,j-2)||
                (Math.Abs(i-43)<2&&Math.Abs(j-13)<2))return false;
        return true;
    }

    private void DistributeNewPopulation()
    {
        for(int npc=0;npc<SavedVillagerCount;npc++){
            int sector=PlotSector(npc);
            if(TrySpawn(sector,null,out int x,out int z))SetOutdoor(Residents[npc],x,z);
        }
    }

    private bool TryVisitorSpawn(GameState state,out int bestX,out int bestZ)
    {
        float playerX=state.Space==0?state.X:PlayerStartX,playerZ=state.Space==0?state.Z:PlayerStartZ;
        int occupied=playerZ<PopulationLandDepth?1<<Sector((int)playerX,(int)playerZ):0;
        for(int npc=0;npc<NpcActorCount;npc++){
            if(!state.NpcPresent(npc))continue;
            var other=NpcAt(npc);
            if(other.Space==0&&other.Z<PopulationLandDepth)occupied|=1<<Sector(other.X,other.Z);
        }

        bool foundEmpty=false;
        float bestSeparation=-1;
        bestX=bestZ=0;
        int offset=(int)((uint)Seed%PopulationSectors);
        for(int i=0;i<PopulationSectors;i++){
            int sector=(i+offset)%PopulationSectors;
            bool empty=(occupied&(1<<sector))==0;
            if(foundEmpty&&!empty||!TrySpawn(sector,state,out int x,out int z))continue;

            float separation=DistanceSquared(x+.5f,z+.5f,playerX,playerZ);
            for(int npc=0;npc<NpcActorCount;npc++){
                if(!state.NpcPresent(npc))continue;
                var other=NpcAt(npc);
                if(other.Space==0)separation=Math.Min(separation,DistanceSquared(x+.5f,z+.5f,other.PosX,other.PosZ));
            }
            if(separation<1||empty==foundEmpty&&separation<=bestSeparation)continue;
            foundEmpty=empty;
            bestSeparation=separation;
            bestX=x;bestZ=z;
        }
        return bestSeparation>=0;
    }

    private static int Sector(int x,int z)=>z*PopulationRows/PopulationLandDepth*PopulationColumns+x*PopulationColumns/Width;

    private bool TrySpawn(int sector,GameState? state,out int x,out int z)
    {
        int column=sector%PopulationColumns,row=sector/PopulationColumns;
        int left=column*Width/PopulationColumns,right=(column+1)*Width/PopulationColumns;
        int top=row*PopulationLandDepth/PopulationRows,bottom=(row+1)*PopulationLandDepth/PopulationRows;
        int centerX=(left+right)/2,centerZ=(top+bottom)/2;
        float bestDistance=float.MaxValue;
        x=z=0;
        for(int rowZ=Math.Max(2,top);rowZ<bottom;rowZ++)for(int colX=Math.Max(2,left);colX<Math.Min(Width-2,right);colX++){
            float distance=DistanceSquared(colX,rowZ,centerX,centerZ);
            if(distance>=bestDistance||!ClearSpawn(colX,rowZ,state))continue;
            bestDistance=distance;x=colX;z=rowZ;
        }
        return bestDistance<float.MaxValue;
    }

    private bool ClearSpawn(int x,int z,GameState? state)
    {
        if(Helipad.ArrivalLaneContains(x,z)||(state==null?InReserve(x,z):state.AnyHomeReservationContains(x,z))||At(x,z)!=(int)Terrain.Grass||TerrainElevation.Mode(this,x,z)>1)return false;
        if(!Walkable(x-1,z)||!Walkable(x+1,z)||!Walkable(x,z-1)||!Walkable(x,z+1))return false;
        return state==null?FindGround(x,z,3)<0:state.CanWalk(x+.5f,z+.5f,0);
    }

    private static float DistanceSquared(float x,float z,float otherX,float otherZ)
    {float dx=x-otherX,dz=z-otherZ;return dx*dx+dz*dz;}

    private static void SetOutdoor(Villager villager,int x,int z)
    {villager.X=x;villager.Z=z;villager.PosX=x+.5f;villager.PosZ=z+.5f;}
}

public sealed partial class GameState
{
    private long npcVisitNow;
    private JobIdentity hostedNpcAway;
    private int hostedOvernightResidents;
    private bool hostedNpcRoster;
    internal int NpcGuestCapacity=>Town.VisitorCount-(Visiting||Town.Jobs.Trip.Pending&&!Town.Jobs.Trip.HomeSide?1:0)-(KeepLegacyResident()?1:0);
    public int NpcVisitSeatLimit(long now)=>Math.Max(0,NpcGuestCapacity-Town.Jobs.ActiveVisitCount(now));

    public void AdvanceNpcVisitClock(long now)=>npcVisitNow=Math.Max(npcVisitNow,now);

    public void LoadNpcVisits(long now)
    {
        hostedNpcAway=default;
        hostedOvernightResidents=0;
        hostedNpcRoster=false;
        AdvanceNpcVisitClock(Math.Max(now,Town.Jobs.Watermark));
        Town.ConfigureVisitors(this,Town.Jobs.ActiveVisitors(npcVisitNow),KeepLegacyResident(),scheduled:true);
    }

    public void SetTownVisitors(SavedVisitor[] visitors)
    {
        hostedNpcAway=default;
        hostedOvernightResidents=0;
        hostedNpcRoster=false;
        Town.ConfigureVisitors(this,visitors,KeepLegacyResident());
    }

    internal JobIdentity HostedNpcAway => hostedNpcAway;
    internal int HostedOvernightResidents => hostedOvernightResidents;
    public bool ResidentOnOvernightTrip(int npc) => (uint)npc < Town.LocalResidentCount &&
        (hostedOvernightResidents & (1 << npc)) != 0;

    public void SetHostedNpcVisitors(SavedVisitor[] visitors,JobIdentity away,int humanGuests,bool? keepLegacy=null,int overnightResidents=0)
    {
        hostedNpcAway=away;
        hostedOvernightResidents=overnightResidents & ((1 << Town.LocalResidentCount) - 1);
        hostedNpcRoster=true;
        Town.ConfigureVisitors(this,visitors,keepLegacy??KeepLegacyResident(),hostedHumans:Math.Clamp(humanGuests,0,Town.VisitorCount));
    }

    public SavedVisitor? NpcVisitor(int npc)=>Town.VisitorAt(npc,npcVisitNow);
    internal NpcDayVisit? ScheduledVisit(int npc)=>!hostedNpcRoster&&NpcVisitor(npc) is SavedVisitor visitor?Town.Jobs.ActiveVisit(visitor.Identity,npcVisitNow):null;
    public int NpcSpecies(int npc)=>NpcVisitor(npc)?.Species??ResidentSpecies(npc);
    public bool NpcPresent(int npc)=>NpcVisitor(npc).HasValue||ResidentPresent(npc);
    internal bool ResidentPresent(int npc)=>(uint)npc<Town.SavedVillagerCount&&
        (npc<Town.LocalResidentCount||Town.LegacyResidentPresent)&&!Town.Jobs.NpcInTransit(npc)&&!Town.Jobs.AwayOnVisit(npc,npcVisitNow)&&
        (hostedNpcAway.IsEmpty||Town.Jobs.Npc(npc)!=hostedNpcAway)&&!ResidentOnOvernightTrip(npc);
    internal bool AllowsFreshResidentJobs(int npc)=>npc<Town.LocalResidentCount||!Town.VisitorRoster;

    private bool KeepLegacyResident()
    {
        // Old saved jobs still need their original giver, recipient or reward source.
        var ledger=Town.Jobs;
        if(!ledger.Initialized)return Town.Residents[Town.LocalResidentCount].Request!=0;
        var identity=ledger.Npc(Town.LocalResidentCount);
        foreach(var job in ledger.Jobs)if(job.Occupying&&(job.Requester==identity||job.Target==identity||job.NextBorrower==identity))return true;
        foreach(var offer in ledger.Offers)if(!offer.Id.IsEmpty&&(offer.Requester==identity||offer.Target==identity))return true;
        foreach(var reward in ledger.Rewards)if(reward.State!=JobRewardState.Empty&&reward.Giver==identity)return true;
        return false;
    }
}
