namespace AnimalTown;

// One transient service villager. Neither officer occupies a saved neighbour,
// visitor or job slot. The town's monotonic day is the entire duty roster.
public sealed class KobanDuty
{
    public const string Pug="pugofficer",Lioness="lion";
    public static string ModelForDay(int day)=>(day&1)==0?Pug:Lioness;

    public readonly Villager Officer=new Villager();
    public string Model {get;private set;}="";
    public bool Walking {get;private set;}
    private int shift=-1,target,direction,wait,blocked;
    private float radius;
    private bool greeted;
    private const float Step=.05f,DeskX=1.75f,DeskZ=.78f;
    private const int DeskTicks=85*30,InsideDoor=3,OutsideDoor=4,End=6;

    private void StartShift(int day)
    {
        shift=day;Model=ModelForDay(day);
        radius=VillagerCollision.ModelWidth(Array.IndexOf(VillagerAppearance.Models,Model))*VillagerCollision.RadiusScale;
        Officer.Name=Model==Pug?"Officer Pug":"Officer Lioness";
        Officer.Space=KobanSite.Room;Officer.PosX=DeskX;Officer.PosZ=DeskZ;Officer.Yaw=0;
        target=1;direction=1;wait=DeskTicks;blocked=0;greeted=false;
    }

    // Follow the same short route back. Outdoor points are relative to the
    // actual entrance, including in older towns with a relocated Koban.
    private void Waypoint(GameState state,out int space,out float x,out float z)
    {
        if(target<=InsideDoor){
            space=KobanSite.Room;
            BuildingWorld.InsideDoor(state,space,out x,out z);
            if(target==0)x=DeskX;
            if(target<2)z=DeskZ;
            if(target==2)z=2.8f;
        }else{
            space=0;
            BuildingWorld.Entrance(state,KobanSite.Building,out x,out z);
            if(target>OutsideDoor)z+=1.55f;
            if(target==End)x+=1.9f;
        }
    }

    public bool InReach(GameState state)
    {
        if(Model==""||!state.Town.Koban.Enabled||Officer.Space!=state.Space)return false;
        float dx=Officer.PosX-state.X,dz=Officer.PosZ-state.Z;
        // Allow talking across the counter, but never through an outside wall.
        return dx*dx+dz*dz<=2.5f*2.5f&&(state.Space!=0||
            BuildingWorld.Segment(state,0,state.X,state.Z,Officer.PosX,Officer.PosZ));
    }

    private bool Separated(GameState state,float dx,float dz)
    {
        float separation=radius+VillagerCollision.Radius(state,0);
        return dx*dx+dz*dz>=separation*separation;
    }

    // A portal landing can overlap an actor. Allow the player to separate.
    public bool CanPass(GameState state,float fromX,float fromZ,float x,float z)
    {
        if(Officer.Space!=state.Space||Model=="")return true;
        if(Separated(state,x-Officer.PosX,z-Officer.PosZ))return true;
        return (fromX-Officer.PosX)*(x-fromX)+(fromZ-Officer.PosZ)*(z-fromZ)>=0;
    }

    public void Tick(GameState state,bool browsing,bool doorwayBusy)
    {
        Walking=false;
        if(!state.Town.Koban.Enabled||state.Town.Day<0)return;
        // Finish a transaction with the same officer even over a 6 am shift change.
        if(browsing)return;
        if(shift!=state.Town.Day)StartShift(state.Town.Day);
        // Give approaching players time to press A without pinning a patrol
        // indefinitely when someone stands nearby.
        if(wait>0){wait--;return;}
        if(!InReach(state))greeted=false;
        else if(!greeted){
            greeted=true;wait=45;
            Officer.Yaw=PlayerMovement.Yaw(state.X-Officer.PosX,state.Z-Officer.PosZ);
            return;
        }
        if(doorwayBusy&&(target==InsideDoor||target==OutsideDoor))return;
        Waypoint(state,out int space,out float x,out float z);
        var v=Officer;
        bool crossing=space!=v.Space;
        float dx=x-v.PosX,dz=z-v.PosZ,length=(float)Math.Sqrt(dx*dx+dz*dz);
        bool arrived=crossing||length<=Step;
        if(!arrived){x=v.PosX+dx*Step/length;z=v.PosZ+dz*Step/length;}
        if(!BuildingWorld.CanStand(state,space,x,z,-1,true)||
            (space==state.Space&&!Separated(state,state.X-x,state.Z-z))||
            (!crossing&&!BuildingWorld.Segment(state,space,v.PosX,v.PosZ,x,z))){
            // Do not push another villager or walk through a blocked approach.
            // If the way out stays obstructed, retrace the route to the desk.
            if(++blocked>=30&&direction>0){direction=-1;target--;blocked=0;}
            return;
        }
        blocked=0;Walking=true;
        v.Space=space;v.PosX=x;v.PosZ=z;
        v.Yaw=crossing?(direction>0?0:(float)Math.PI):PlayerMovement.Yaw(dx,dz);
        if(!arrived)return;
        if(target==0){direction=1;wait=DeskTicks;v.Yaw=0;}
        if(target==2&&direction>0){wait=2*30;v.Yaw=0;}
        if(target==End){direction=-1;wait=30;v.Yaw=0;}
        target+=direction;
    }
}
