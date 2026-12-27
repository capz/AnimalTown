namespace AnimalTown;

// Cursor and draft coordinates are in half tiles. Nothing in the save or in
// the player's pockets changes until a validated placement is committed.
public sealed class Decoration
{
    private readonly Placement candidate=new Placement();
    private int index=-1,slot=-1;
    private Placement? source;
    public bool Carrying {get;private set;}
    public bool FromPocket=>Carrying&&slot>=0;
    public bool HalfTiles {get;private set;}=true;
    public int Step=>HalfTiles?1:2;
    public int CursorX {get;private set;}
    public int CursorZ {get;private set;}
    public float HandLeft=>CursorX/Step*Step*.5f;
    public float HandBack=>CursorZ/Step*Step*.5f;
    public int MinX {get;private set;}
    public int MinZ {get;private set;}
    public int MaxX {get;private set;}
    public int MaxZ {get;private set;}
    public Placement Preview=>candidate;
    public Placement? Source=>source;

    public static bool Available(GameState s)
    {
        if(s.Visiting||s.IsOnlineProjection||!s.HousePlaced||!TownItemActor.LocalResident(s).CanClaim(s,s))return false;
        if(s.Space==0)return s.InGarden((int)s.X,(int)s.Z);
        return BuildingWorld.RoomProfile(s.Space)==s.ActiveProfile&&BuildingWorld.Available(s,s.Space);
    }
    private static int LightBit(int room)
    {
        int profile=BuildingWorld.RoomProfile(room);
        return profile<0?0:1<<(profile*4+BuildingWorld.PersonalRoom(room)-1);
    }
    public static bool Dark(GameState s)=>(s.Town.DarkRooms&LightBit(s.Space))!=0;
    public static void ToggleLight(GameState s)
    {
        if(Available(s))s.Town.DarkRooms^=LightBit(s.Space);
    }
    public void ToggleGrid()=>HalfTiles=!HalfTiles;
    public bool Begin(GameState s,int dx,int dz)
    {
        if(!Available(s))return false;
        Cancel();
        if(s.Space==0){
            MinX=s.Town.HouseX*2;MinZ=s.Town.HouseZ*2;
            MaxX=MinX+2*GameState.GardenWidths[s.GardenTier];MaxZ=MinZ+2*GameState.GardenHeights[s.GardenTier];
        }else{
            MinX=MinZ=0;MaxX=MaxZ=2*BuildingWorld.Size(s,s.Space);
        }
        CursorX=Math.Clamp((int)(s.X*2)+dx*2,MinX,MaxX-1);
        CursorZ=Math.Clamp((int)(s.Z*2)+dz*2,MinZ,MaxZ-1);
        return true;
    }
    public void Cancel(){Carrying=false;source=null;index=slot=-1;}
    public int Selection(GameState s)
    {
        int result=-1,rug=-1;
        for(int i=0;i<s.Town.PlacedCount;i++){
            var p=s.Town.Placed[i];
            if(p.Room!=s.Space||p.Owner!=s.PlayerOwner||!p.Contains(CursorX,CursorZ))continue;
            if(p.Item==Catalog.BraidedRug){rug=i;continue;}
            // The rear half selects a tabletop object, the front half its
            // support. Even a completely loaded crate remains selectable.
            if(Furniture.Small(p.Item)&&CursorZ==p.Z2)return i;
            if(result<0||Furniture.Surface(p.Item))result=i;
        }
        return result<0?rug:result;
    }
    public Placement? Selected(GameState s)
    {
        if(Carrying)return candidate;
        int n=Selection(s);
        return n<0?null:s.Town.Placed[n];
    }
    public bool Lift(GameState s)
    {
        if(Carrying||!Available(s))return false;
        index=Selection(s);if(index<0)return false;
        source=s.Town.Placed[index];candidate.Copy(source);slot=-1;Carrying=true;
        return true;
    }
    public static bool InStock(GameState s,int pocket)
    {
        if((uint)pocket>=s.Capacity||s.IsJobItem(pocket))return false;
        int item=s.Pockets[pocket];
        return Catalog.Has(item,ItemFlags.Place)&&(s.Space!=0||Catalog.Has(item,ItemFlags.Outdoor));
    }
    public bool Choose(GameState s,int pocket)
    {
        if(Carrying||!Available(s)||!InStock(s,pocket))return false;
        index=-1;source=null;slot=pocket;Carrying=true;
        candidate.Item=s.Pockets[pocket];candidate.Rotation=0;candidate.Room=s.Space;candidate.Owner=s.PlayerOwner;
        // Prefer the hand's tile, then find the closest legal alternative.
        int maxX=MaxX-2*candidate.Width,maxZ=MaxZ-2*candidate.Depth;
        int x=Math.Clamp((CursorX-candidate.Width+Step/2)/Step*Step,MinX,maxX);
        int z=Math.Clamp((CursorZ-candidate.Depth+Step/2)/Step*Step,MinZ,maxZ);
        int best=int.MaxValue,bx=x,bz=z;
        candidate.X2=x;candidate.Z2=z;
        if(Block(s)==null)return true;
        for(int j=MinZ;j<=maxZ;j+=Step)for(int i=MinX;i<=maxX;i+=Step){
            int distance=(x-i)*(x-i)+(z-j)*(z-j);
            if(distance>=best)continue;
            candidate.X2=i;candidate.Z2=j;
            if(Block(s)==null){bx=i;bz=j;best=distance;}
        }
        candidate.X2=bx;candidate.Z2=bz;
        return true;
    }
    public void Move(int dx,int dz)
    {
        if(!Carrying){
            CursorX=Math.Clamp(CursorX+dx*Step,MinX,MaxX-1);
            CursorZ=Math.Clamp(CursorZ+dz*Step,MinZ,MaxZ-1);
            return;
        }
        int x=candidate.X2+dx*Step,z=candidate.Z2+dz*Step;
        if(x>=MinX&&x+2*candidate.Width<=MaxX)candidate.X2=x;
        if(z>=MinZ&&z+2*candidate.Depth<=MaxZ)candidate.Z2=z;
    }
    public void Turn()
    {
        if(!Carrying)return;
        int shift=HalfTiles?candidate.Width-candidate.Depth:0;
        candidate.Rotation=(candidate.Rotation+1)%4;
        candidate.X2=Math.Clamp(candidate.X2+shift,MinX,MaxX-2*candidate.Width);
        candidate.Z2=Math.Clamp(candidate.Z2-shift,MinZ,MaxZ-2*candidate.Depth);
    }
    // Children use the same transform for the preview and the final write.
    public void MapChild(Placement child,Placement result)
    {
        var p=source!;
        int x=child.X2-p.X2,z=child.Z2-p.Z2,w=p.Width*2,d=p.Depth*2;
        int turns=(candidate.Rotation-p.Rotation+4)%4;
        for(int i=0;i<turns;i++){
            int old=x;x=d-2-z;z=old;old=w;w=d;d=old;
        }
        result.Copy(child);result.X2=candidate.X2+x;result.Z2=candidate.Z2+z;
        result.Rotation=(child.Rotation+turns)%4;
    }
    private bool OverPlayer(GameState s)
    {
        const float r=BuildingWorld.Radius;
        return candidate.Item!=Catalog.BraidedRug&&s.X>candidate.Left-r&&s.X<candidate.Left+candidate.Width+r&&
            s.Z>candidate.Back-r&&s.Z<candidate.Back+candidate.Depth+r;
    }
    public string? Block(GameState s)
    {
        if(!Carrying||!Available(s)||s.Space!=candidate.Room||candidate.Owner!=s.PlayerOwner)return "Unavailable";
        if(source==null){
            if(!InStock(s,slot)||s.Pockets[slot]!=candidate.Item)return "Item unavailable";
            if(s.Town.PlacedCount==s.Town.Placed.Length)return "Furniture limit reached";
        }else if(index<0||index>=s.Town.PlacedCount||s.Town.Placed[index]!=source||
            source.Owner!=candidate.Owner||source.Room!=s.Space||source.Item!=candidate.Item)return "Item unavailable";
        string? reason=s.DecorationBlock(candidate,index);
        if(reason!=null)return reason;
        if(s.Space==0){
            for(int i=0;i<s.Town.GroundCount;i++){
                var g=s.Town.Ground[i];
                if(g.Kind!=4&&Furniture.Covers(candidate,g.X,g.Z))return "Clear the ground first";
            }
        }
        if(candidate.Item!=Catalog.BraidedRug&&!Furniture.PeopleClear(s,s.Space,candidate.Left,candidate.Back,candidate.Width,candidate.Depth,s.X,s.Z,s.Space!=0))
            return "Someone is standing there";
        if(s.Space!=0&&OverPlayer(s)){
            BuildingWorld.InsideDoor(s,s.Space,out float x,out float z);
            if(!BuildingWorld.CanStand(s,s.Space,x,z,0,true))return "Keep the entrance clear";
        }
        return null;
    }
    public bool Commit(GameState s)
    {
        if(Block(s)!=null)return false;
        var town=s.Town;
        if(source==null){
            town.Placed[town.PlacedCount++].Copy(candidate);
            s.Pockets[slot]=0;
        }else{
            for(int i=0;i<town.PlacedCount;i++){
                var child=town.Placed[i];
                if(Furniture.On(child,source))MapChild(child,child);
            }
            source.Copy(candidate);
        }
        if(OverPlayer(s))BuildingWorld.InsideDoor(s,s.Space,out s.X,out s.Z);
        CursorX=candidate.X2;CursorZ=candidate.Z2+1;
        town.NotifyObjectsChanged();town.NotifyCastersChanged();Cancel();return true;
    }
    public bool SelectTabletop(GameState s)
    {
        if(Carrying||!Available(s))return false;
        var support=Selected(s);
        if(support==null||!Furniture.Surface(support.Item))return false;
        for(int i=0;i<s.Town.PlacedCount;i++){
            var p=s.Town.Placed[i];
            if(!Furniture.On(p,support))continue;
            CursorX=p.X2;CursorZ=p.Z2;return true;
        }
        return false;
    }
    public bool Pack(GameState s)
    {
        if(Carrying||!Available(s))return false;
        int n=Selection(s);
        return n>=0&&Furniture.Take(s,n);
    }
}
