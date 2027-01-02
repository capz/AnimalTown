using System;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    private readonly Transform kobanPose=new Transform();
    private Model? kobanModel;
    private ModelInstance? kobanActor;
    private Task<Model>? kobanLoad;
    private string kobanAppearance="";
    private int kobanEyeFit;
    private int kobanTicket;
    private int[]? kobanPeaks;
    private long kobanRetry;
    private bool kobanWalking;

    private bool OfficerPresent=>kobanActor!=null&&kobanAppearance==kobanDuty.Model&&kobanDuty.Officer.Space==room;
    private bool OfficerInReach=>OfficerPresent&&kobanDuty.InReach(state);

#if ANIMALTOWN_ONLINE_PLAY
    internal const int KobanFriendsRestart=31;
    internal bool KobanFriendsRequested {get;private set;}
    private bool CanManageTownFriends=>screen=="lost"&&!debugLostProperty&&!state.Visiting&&session.Online==null&&
        SaveCards.Enabled&&session.Loaded&&!damagedSave&&state.Town.Jobs.Initialized&&
        !state.Town.Jobs.NpcMove.Pending&&!state.Town.Jobs.Trip.Pending;
#endif
    private bool debugLostProperty;
    private bool CanCollectLost=>OfficerInReach||(debugLostProperty&&DebugMenuSettings.Visible);
    private void OpenLostProperty(bool debug)
    {
        debugLostProperty=debug;screen="lost";selected=0;
    }

    private bool TalkToOfficer()
    {
        if(!OfficerInReach)return false;
        var v=kobanDuty.Officer;
        v.Yaw=PlayerMovement.Yaw(state.X-v.PosX,state.Z-v.PosZ);
        if(JobsLive&&state.ResidentJobs.TryAskOfficer(kobanDuty,out var report)){
            Say(v.Name,JobNpcName(report.Target)+" reported finding a "+Catalog.Items[report.Item].Name+". Ask them if it belongs to "+JobNpcName(report.Requester)+".");
            return true;
        }
        OpenLostProperty(false);
        return true;
    }

    // Only the visible officer needs a full model. Reserve the actual cooked
    // peak just as for a villager appearance swap and load outside the draw.
    private void PrepareKobanOfficer(long now)
    {
        var v=kobanDuty.Officer;
        bool needed=kobanDuty.Model!=""&&v.Space==room&&
            (room!=0||Math.Abs(v.PosX-state.X)<24&&Math.Abs(v.PosZ-state.Z)<24);
        if(!needed&&kobanLoad==null&&kobanActor==null)return;
        if(kobanLoad!=null&&!kobanLoad.IsCompleted)return;
        if(!needed||kobanAppearance!=kobanDuty.Model)ReleaseKobanOfficer();
        if(!needed||kobanActor!=null||now<kobanRetry)return;
        var memory=visualMemory.Pressure;
        try{
            if(kobanLoad==null){
                if(kobanPeaks==null)VillagerVisualSwap.ReadCatalog(out _,out kobanPeaks);
                int appearance=Array.IndexOf(VillagerAppearance.Models,kobanDuty.Model);
                if(!memory.TryReserve(kobanPeaks[appearance],now,true,out kobanTicket))return;
                kobanAppearance=kobanDuty.Model;
                kobanLoad=ModelResources.LoadAsync(kobanAppearance);
                return;
            }
            var completed=kobanLoad;kobanLoad=null;
            kobanModel=completed.GetAwaiter().GetResult();
            kobanActor=kobanModel.CreateInstance(ModelMemoryPlan.MaximumInstanceBytes);
            kobanEyeFit=Array.IndexOf(VillagerAppearance.Models,kobanAppearance);
            VillagerEyes.Register(kobanEyeFit,kobanActor);
            memory.Complete(kobanTicket);kobanTicket=0;
            kobanPose.Parent=worldRoot;
            const float scale=VillagerCollision.ModelScale;
            kobanPose.LocalScale=new Vector3(scale,scale,scale);
            officerLoaded=true;
            kobanWalking=!kobanDuty.Walking;
            AnimateKobanOfficer();
            DebugOverlay.WriteLine("ANIMALTOWN KOBAN OFFICER "+kobanAppearance);
        }catch(Exception error){
            ReleaseKobanOfficer();
            kobanRetry=now+VisualMemoryPressure.FailureBackoffUs;
            DebugOverlay.WriteLine("ANIMALTOWN KOBAN LOAD ERROR "+error.Message);
        }
    }

    partial void AnimateKobanOfficer()
    {
        if(!OfficerPresent)return;
        if(kobanWalking!=kobanDuty.Walking){
            kobanWalking=kobanDuty.Walking;
            kobanActor!.Animator.Play(kobanWalking?"Walking":"Idle",true);
        }
        kobanActor!.Update(1f/30);
    }

    private void DrawKobanOfficer()
    {
        if(!OfficerPresent)return;
        var v=kobanDuty.Officer;
        if(!Visible(v.PosX,v.PosZ,VillagerCollision.ModelScale))return;
        kobanPose.LocalPosition=SurfacePoint(v.PosX,v.PosZ);
        kobanPose.LocalRotation=SurfaceRotation(v.PosZ,v.Yaw);
        NativeShadows.Objects(room==0?1:0);
        try{renderer.DrawModel(kobanActor!,kobanPose);}
        finally{NativeShadows.Objects(0);}
        DrawEyes(OfficerEyeSlot,kobanPose,kobanActor!,kobanEyeFit);
    }

    private void ReleaseKobanOfficer()
    {
        if(kobanLoad!=null){
            try{kobanLoad.GetAwaiter().GetResult().Dispose();}catch(Exception){}
            kobanLoad=null;
        }
        visualMemory.Pressure.Cancel(kobanTicket);kobanTicket=0;
        modelTextures.Forget(ModelTextureResidency.KobanSlot);
        officerLoaded=false;
        kobanActor?.Dispose();kobanActor=null;
        kobanModel?.Dispose();kobanModel=null;
        kobanAppearance="";
    }
}
