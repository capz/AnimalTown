namespace AnimalTown;

// Placements keep their normal save records. A small object on a table is
// identified by the shared cell, independent of record order and compaction.
public static class Furniture
{
    public const int Chair=10,Table=11,Chime=12,Stall=13,Lamp=25;
    private static bool Small(int item)=>item==Chime||item==Lamp||item==Catalog.CampLantern;
    private static bool Surface(int item)=>item==Table||item==Catalog.CampCrate;

    public static bool Covers(Placement p,int x,int z)
    {
        BuildingWorld.Footprint(p,out int w,out int d);
        return x>=p.X&&x<p.X+w&&z>=p.Z&&z<p.Z+d;
    }

    // Check interaction range against the nearest occupied cell centre.
    public static float DistanceSquared(int item,int rotation,int x,int z,float px,float pz)
    {
        var def=Catalog.Items[item];
        int w=(rotation&1)==0?def.Width:def.Height,d=(rotation&1)==0?def.Height:def.Width;
        float dx=Math.Clamp((int)px,x,x+w-1)+.5f-px,dz=Math.Clamp((int)pz,z,z+d-1)+.5f-pz;
        return dx*dx+dz*dz;
    }

    public static bool On(Placement item,Placement table)
        =>Surface(table.Item)&&Small(item.Item)&&table.Room!=0&&item.Room==table.Room&&
          table.Owner==item.Owner&&Covers(table,item.X,item.Z);

    // A saved stack can be read in either order. New placements build from
    // the floor up. A moving base may only overlap its own original load.
    internal static bool CanShare(int item,Placement other,bool loading,Placement? moving)
    {
        if(item==Catalog.BraidedRug||other.Item==Catalog.BraidedRug)return item!=other.Item;
        if(Small(item)&&Surface(other.Item))return loading||moving==null;
        if(Surface(item)&&Small(other.Item))return loading||moving!=null&&On(other,moving);
        return false;
    }

    public static float SupportHeight(Town town,Placement item)
    {
        if(item.Room==0||!Small(item.Item))return 0;
        for(int i=0;i<town.PlacedCount;i++)if(On(item,town.Placed[i]))
            return town.Placed[i].Item==Table ? .77f:.677f;
        return 0;
    }

    // Negative directions need the far edge of a multi-cell object against
    // the player. Keep the perpendicular edge inside the room at a side wall.
    public static void Ahead(GameState state,int item,int rotation,int dx,int dz,out int x,out int z)
    {
        int w=Catalog.Items[item].Width,d=Catalog.Items[item].Height;
        if((rotation&1)!=0){int swap=w;w=d;d=swap;}
        x=(int)state.X+(dx<0?-w:dx);
        z=(int)state.Z+(dz<0?-d:dz);
        if(state.Space==0)return;
        int size=BuildingWorld.Size(state,state.Space);
        if(dx==0&&x+w>size)x=size-w;
        if(dz==0&&z+d>size)z=size-d;
    }

    internal static bool PeopleClear(GameState s,int room,int x,int z,int w,int d,float playerX,float playerZ)
    {
        const float r=BuildingWorld.Radius;
        for(int i=0;i<BuildingWorld.Actors;i++){
            if(i!=0&&!s.NpcPresent(i-1))continue;
            var actor=BuildingWorld.Location(s,i);
            if(actor.Space.Value!=room)continue;
            float ax=i==0?playerX:actor.X,az=i==0?playerZ:actor.Z;
            if(ax>x-r&&ax<x+w+r&&az>z-r&&az<z+d+r)return false;
        }
        return true;
    }

    // A grabs the base, B takes the top item first. Only the active resident
    // may edit their own furnishings. Hosted edits use server commands instead.
    public static int Facing(GameState s,int dx,int dz,bool pickup)
    {
        if(s.Visiting||s.IsOnlineProjection||Math.Abs(dx)>1||Math.Abs(dz)>1||
           dx==0&&dz==0||!pickup&&dx!=0&&dz!=0||
           !TownItemActor.LocalResident(s).CanClaim(s,s))return -1;
        int x=(int)s.X+dx,z=(int)s.Z+dz,result=-1,rug=-1;
        for(int i=0;i<s.Town.PlacedCount;i++){
            var p=s.Town.Placed[i];
            if(p.Room!=s.Space||p.Owner!=s.PlayerOwner)continue;
            if(p.Item==Catalog.BraidedRug){
                if(Covers(p,x,z)||pickup&&rug<0&&Covers(p,(int)s.X,(int)s.Z))rug=i;
                continue;
            }
            if(!Covers(p,x,z))continue;
            if(pickup?Small(p.Item):Surface(p.Item))return i;
            result=i;
        }
        return result>=0?result:rug;
    }

    public static bool PickUp(GameState s,int dx,int dz,out bool full)
    {
        int index=Facing(s,dx,dz,true);
        full=index>=0&&!Take(s,index);
        return index>=0&&!full;
    }

    internal static bool Take(GameState s,int index)
    {
        var town=s.Town;
        var p=town.Placed[index];
        // Never take a table out from under an object on the other end.
        if(Surface(p.Item))
            for(int i=0;i<town.PlacedCount;i++)
                if(On(town.Placed[i],p)){index=i;p=town.Placed[i];break;}
        if(!s.Receive(p.Item))return false;
        town.Placed[index]=town.Placed[--town.PlacedCount];
        town.Placed[town.PlacedCount]=p;
        town.NotifyObjectsChanged();town.NotifyCastersChanged();
        return true;
    }

    // Turn a cell offset within a rectangular footprint around its centre.
    private static void Turn(int w,int d,int turn,ref int x,ref int z)
    {
        int oldX=x;
        x=turn>0?d-1-z:z;
        z=turn>0?oldX:w-1-oldX;
    }

    private static void Transform(Town town,Placement p,int x,int z,int turn)
    {
        if(Surface(p.Item)&&p.Room!=0){
            BuildingWorld.Footprint(p,out int w,out int d);
            for(int i=0;i<town.PlacedCount;i++){
                var child=town.Placed[i];
                if(!On(child,p))continue;
                int u=child.X-p.X,v=child.Z-p.Z;
                if(turn!=0)Turn(w,d,turn,ref u,ref v);
                child.X=x+u;child.Z=z+v;child.Rotation=(child.Rotation+turn+4)%4;
            }
        }
        p.X=x;p.Z=z;p.Rotation=(p.Rotation+turn+4)%4;
    }

    // Forward/back is one grid step. A sideways nudge is one quarter turn.
    public static bool Adjust(GameState s,int dx,int dz,int forward,int turn)
    {
        if(forward< -1||forward>1||turn< -1||turn>1||(forward==0)==(turn==0))return false;
        int index=Facing(s,dx,dz,false);
        if(index<0)return false;
        var p=s.Town.Placed[index];
        BuildingWorld.Footprint(p,out int w,out int d);
        int x=p.X+forward*dx,z=p.Z+forward*dz,rotation=(p.Rotation+turn+4)%4;
        if(turn!=0){
            int tx=(int)s.X+dx,tz=(int)s.Z+dz,u=tx-p.X,v=tz-p.Z;
            Turn(w,d,turn,ref u,ref v);
            int swap=w;w=d;d=swap;
            // Keep the touched cell on the near edge after the turn.
            x=tx-(dx==0?u:dx<0?w-1:0);
            z=tz-(dz==0?v:dz<0?d-1:0);
        }
        float px=s.X+forward*dx,pz=s.Z+forward*dz;
        if(!s.CanPlaceOwned(p.Item,x,z,rotation,p.Room,p.Owner,false,index,true)||
           !TownItemActions.PlacementGroundClear(s,p.Item,x,z,rotation,p.Room)||
           p.Item!=Catalog.BraidedRug&&!PeopleClear(s,p.Room,x,z,w,d,px,pz))return false;
        // Test a pull before the item occupies the player's old cell. For a
        // push test after vacating the old footprint, rolling back atomically.
        if(forward<0&&!BuildingWorld.Segment(s,p.Room,s.X,s.Z,px,pz,0,true))return false;
        int oldX=p.X,oldZ=p.Z;
        Transform(s.Town,p,x,z,turn);
        if(forward>0&&!BuildingWorld.Segment(s,p.Room,s.X,s.Z,px,pz,0,true)){
            Transform(s.Town,p,oldX,oldZ,0);
            return false;
        }
        s.X=px;s.Z=pz;
        s.Town.NotifyObjectsChanged();s.Town.NotifyCastersChanged();
        return true;
    }
}
