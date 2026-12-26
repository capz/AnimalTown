namespace AnimalTown;

// A local service actor, separate from the resident and visitor rosters.
// The back of the counter is reserved for Hearth, even while the model loads.
public sealed class ShopkeeperDuty
{
    public const float ModelWidth=.77797356f;
    public const float Center=ShopLayout.CounterCenter,Back=.56f;
    public const string Idle="human_000090",Walk="human_000089";
    public float X=>Center;
    public float Yaw {get;private set;}

    public bool InReach(GameState state)
    {
        if(state.Space!=TownShop.Room)return false;
        float dx=state.X-X,dz=state.Z-Back;
        return dz>0&&Math.Abs(dx)<.9f&&dx*dx+dz*dz<1.9f*1.9f;
    }

    // A customer in the shared aisle can turn around to inspect the island.
    public bool CanTalk(GameState state,float yaw)=>InReach(state)&&(state.Z<ShopLayout.Aisle||Math.Cos(yaw)<0);

    // Hearth can turn to greet a customer without leaving the center of the counter.
    public void Tick(GameState state)
        =>Yaw=InReach(state)?PlayerMovement.Yaw(state.X-X,state.Z-Back):0;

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
