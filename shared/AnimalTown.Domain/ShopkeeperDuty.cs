namespace AnimalTown;

// A local service actor, separate from the resident and visitor rosters.
// The back of the counter is reserved for Hearth, even while the model loads.
public sealed class ShopkeeperDuty
{
    public const float ModelWidth=.77797356f;
    public const float Center=ShopLayout.CounterCenter,Back=.16f;
    public const string Idle="human_000090",Walk="human_000089";
    public float X {get;private set;}=Center;
    public float Yaw {get;private set;}
    public bool Walking {get;private set;}
    private const float Step=.035f,Range=ShopLayout.CounterWidth/2-.1f;
    private int wait=150,direction=1;
    private bool returning;

    public bool InReach(GameState state)
    {
        if(state.Space!=TownShop.Room)return false;
        float dx=state.X-X,dz=state.Z-Back;
        return dz>0&&Math.Abs(dx)<.9f&&dx*dx+dz*dz<1.9f*1.9f;
    }

    // A customer in the shared aisle can turn around to inspect the island.
    public bool CanTalk(GameState state,float yaw)=>InReach(state)&&(state.Z<ShopLayout.Aisle||Math.Cos(yaw)<0);

    public void Tick(GameState state,bool busy)
    {
        if(state.Space!=TownShop.Room){
            X=Center;Yaw=0;Walking=returning=false;direction=1;wait=150;
            return;
        }
        // Stop at the player for the entire interaction, including submenus.
        if(busy||InReach(state)){
            Walking=false;
            Yaw=PlayerMovement.Yaw(state.X-X,state.Z-Back);
            return;
        }
        if(wait>0){wait--;Yaw=0;Walking=false;return;}
        float target=returning?Center:Center+Range*direction;
        float dx=target-X;
        if(Math.Abs(dx)<=Step){
            X=target;Walking=false;Yaw=0;
            if(returning)direction=-direction;
            returning=!returning;
            wait=returning?90:150;
            return;
        }
        Walking=true;
        X+=dx<0?-Step:Step;
        Yaw=PlayerMovement.Yaw(dx,0);
    }

    // Indoor viewing distances are much shorter than the outdoor texture bands.
    public static int SelectLod(float dx,float dz,int previous)
    {
        float distance=dx*dx+dz*dz;
        int level=0;
        while(level<VillagerAuthoredModels.ShopkeeperLevels-1){
            float boundary=2.5f+level*1.75f-(previous>level?VillagerLod.AuthoredReturnGuard:0);
            if(distance<boundary*boundary)break;
            level++;
        }
        return level;
    }
}
