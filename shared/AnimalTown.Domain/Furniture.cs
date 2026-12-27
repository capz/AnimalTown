namespace AnimalTown;

// Placements keep their normal save records. A small object on a table is
// identified by the shared cell, independent of record order and compaction.
public static class Furniture
{
    public const int Chair=10,Table=11,Chime=12,Stall=13,Lamp=25;
    internal static bool Small(int item)=>item==Chime||item==Lamp||item==Catalog.CampLantern;
    internal static bool Surface(int item)=>item==Table||item==Catalog.CampCrate;

    public static bool Covers(Placement p,int x,int z)
    {
        return x>=p.X&&x<p.X+p.CellsWide&&z>=p.Z&&z<p.Z+p.CellsDeep;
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
          table.Owner==item.Owner&&item.Left>=table.Left&&item.Back>=table.Back&&
          item.Left+item.Width<=table.Left+table.Width&&item.Back+item.Depth<=table.Back+table.Depth;

    // A saved stack can be read in either order. New placements build from
    // the floor up. A moving base may only overlap its own original load.
    internal static bool CanShare(int item,float x,float z,int w,int d,Placement other,bool loading,Placement? moving)
    {
        if(item==Catalog.BraidedRug||other.Item==Catalog.BraidedRug)return item!=other.Item;
        if(Small(item)&&Surface(other.Item))
            return x>=other.Left&&z>=other.Back&&x+w<=other.Left+other.Width&&z+d<=other.Back+other.Depth;
        if(Surface(item)&&Small(other.Item))return loading?
            other.Left>=x&&other.Back>=z&&other.Left+other.Width<=x+w&&other.Back+other.Depth<=z+d:
            moving!=null&&On(other,moving);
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

    internal static bool PeopleClear(GameState s,int room,float x,float z,int w,int d,float playerX,float playerZ,bool skipPlayer=false)
    {
        const float r=BuildingWorld.Radius;
        for(int i=skipPlayer?1:0;i<BuildingWorld.Actors;i++){
            if(i!=0&&!s.NpcPresent(i-1))continue;
            var actor=BuildingWorld.Location(s,i);
            if(actor.Space.Value!=room)continue;
            float ax=i==0?playerX:actor.X,az=i==0?playerZ:actor.Z;
            if(ax>x-r&&ax<x+w+r&&az>z-r&&az<z+d+r)return false;
        }
        return true;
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

}
