using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    private const int AttentionFovOption=54;
    private const int OfficerEyeSlot=BuildingWorld.Actors+3;
    private readonly VillagerGaze gaze=new VillagerGaze(OfficerEyeSlot+1);
    private readonly int[] queuedEyeActors=new int[BuildingWorld.Actors];
    private long eyeTimeMs;

    // Use the same positions as ModelAt, including doorway interpolation and
    // the walk to the helicopter. Off-camera neighbors can still be targets.
    private void PrepareGaze()
    {
        eyeTimeMs=(Clock.Timestamp-sessionStart)/1000;
        gaze.BeginFrame();
        // The officer and Hearth are never in the same room.
        if(ShopkeeperPresent)gaze.Place(OfficerEyeSlot,state.Shopkeeper.X,ShopkeeperDuty.Back,state.Shopkeeper.Yaw);
        else if(OfficerPresent){
            var officer=kobanDuty.Officer;
            gaze.Place(OfficerEyeSlot,officer.PosX,officer.PosZ,officer.Yaw);
        }
        for(int actor=0;actor<BuildingWorld.Actors;actor++){
            if(actor>0&&!state.NpcPresent(actor-1))continue;
            var p=actorVisibility.Locations[actor];
            if(p.Space.Value!=room)continue;
            if(actor==0){
#if ANIMALTOWN_ONLINE_PLAY
                if(reviewUi!=null)continue;
#endif
                if(session.Flight.PlayerOnboard||waterInspection!=0)continue;
                float x=p.X,z=p.Z,yaw=facingYaw;
                if(session.Flight.PlayerWalking)session.Flight.PlayerPose(state.X,state.Z,out x,out z,out _,out yaw);
                gaze.Place(0,x,z,yaw);
            }
            else gaze.Place(actor,p.X,p.Z,p.Yaw);
        }
#if ANIMALTOWN_ONLINE_PLAY
        if(session.Online!=null&&onlineActors!=null){
            for(int i=0;i<onlineActors.Length;i++){
                var remote=onlineActors[i];
                if(remote.Species>=0&&remote.Room==room)
                    gaze.Place(BuildingWorld.Actors+i,remote.X,remote.Z,remote.Yaw);
            }
        }
#endif
    }

    private void DrawEyes(int slot,Transform pose,ModelInstance actor,int appearance)
    {
        bool attending=gaze.Target(slot,out float x)>=0;
        float open=VillagerGaze.Opening(slot,eyeTimeMs,EyeCatalog.Styles[VillagerEyes.Style(appearance)].Rest,attending);
        VillagerEyes.Draw(renderer,pose,actor,appearance,x,open,preparedEnvironmentTint,bodyColors[slot]);
    }
}
