#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    private Model? auditOfficerModel;
    private ModelInstance? auditOfficer;
    private Transform? auditOfficerPose;
    private bool auditOfficerAttempted,auditOfficerPlaced,hasAuditReviewSpot;
    private float auditOfficerX,auditOfficerZ,auditCameraAspect;
    private Vector3 auditCameraEye;
    private ReviewOutline auditReviewSpot;
    internal Vector2 AuditOfficerScreen {get;private set;}=new Vector2(157,184);
    internal Vector2 AuditSpotScreen {get;private set;}=new Vector2(238,273);
    internal bool AuditOfficerAvailable=>auditOfficer!=null&&auditOfficerPlaced;

    internal void PrepareAuditOfficer()
    {
        if(!auditOfficerAttempted)
        {
            auditOfficerAttempted=true;
            try
            {
                auditOfficerModel=ModelResources.LoadAsync("pugofficer").GetAwaiter().GetResult();
                auditOfficer=auditOfficerModel.CreateInstance(ModelMemoryPlan.MaximumInstanceBytes);
                VillagerEyes.Register(EyeCatalog.PugOfficer,auditOfficer);
                if(auditOfficerModel.TryGetAnimation("Idle",out _))
                {
                    auditOfficer.Animator.Play("Idle",true);
                    auditOfficer.Update(.35f);
                }
                float scale=VillagerCollision.ModelScale;
                auditOfficerPose=new Transform{Parent=worldRoot,LocalScale=new Vector3(scale,scale,scale)};
                reviewOutlineVertices??=new VertexPositionColor[512];
            }
            catch(Exception error)
            {
                ReleaseAuditOfficer();
                DebugOverlay.WriteLine("ANIMALTOWN AUDIT OFFICER UNAVAILABLE "+error.Message);
            }
        }
        PlaceAuditOfficer();
    }

    internal void ReleaseAuditOfficer()
    {
        auditOfficer?.Dispose();auditOfficer=null;
        auditOfficerModel?.Dispose();auditOfficerModel=null;
        auditOfficerPlaced=false;
    }

    private void FocusAuditSpot(ReviewOutline spot)
    {
        auditReviewSpot=spot;
        hasAuditReviewSpot=true;
        PlaceAuditOfficer();
    }

    private Vector2 AuditSpot()
    {
        if(hasAuditReviewSpot&&auditReviewSpot.Room==room)
            return new Vector2(auditReviewSpot.X+auditReviewSpot.Width*.5f,auditReviewSpot.Z+auditReviewSpot.Depth*.5f);
        return new Vector2(reviewX,room==0?Math.Max(.5f,reviewZ-.8f):reviewZ);
    }

    private void PlaceAuditOfficer()
    {
        auditOfficerPlaced=false;
        if(auditOfficer==null)return;
        var spot=AuditSpot();
        float width=hasAuditReviewSpot?auditReviewSpot.Width:1,depth=hasAuditReviewSpot?auditReviewSpot.Depth:1;
        for(int ring=0;ring<3;ring++)
        {
            float margin=.95f+ring*.5f;
            if(TryAuditOfficerPosition(spot.X-width*.5f-margin,spot.Y)||
                TryAuditOfficerPosition(spot.X+width*.5f+margin,spot.Y)||
                TryAuditOfficerPosition(spot.X,spot.Y+depth*.5f+margin)||
                TryAuditOfficerPosition(spot.X,spot.Y-depth*.5f-margin))return;
        }
    }

    private bool TryAuditOfficerPosition(float x,float z)
    {
        if(!BuildingWorld.CanStand(state,room,x,z,0,true))return false;
        auditOfficerX=x;auditOfficerZ=z;auditOfficerPlaced=true;
        return true;
    }

    private void ConfigureReviewCamera(Vector3 eye,Vector3 target)
    {
        bool onLocation=reviewUi!.AuditOnLocation;
        float aspect=device.Display.AspectRatio*(onLocation?1:.5f);
        if(auditCameraAspect!=aspect)
        {
            auditCameraAspect=aspect;
            reviewCamera!.SetPerspective(onLocation?43:CylinderWorld.CameraFieldOfView,aspect,CylinderWorld.Near,CylinderWorld.Far);
        }
        if(onLocation)
        {
            var spot=AuditSpot();
            if(room==0)
            {
                float middle=(spot.X+auditOfficerX)*.5f;
                float pan=state.X-reviewX;
                // Frame the pair to the left of the dialogue with a bounded pan.
                float aimX=middle+1.15f+pan;
                eye.X=target.X=aimX;
                target.Y+=.43f;
            }
            else
            {
                target.X=(target.X+(spot.X+auditOfficerX)*.5f)*.5f;
                target.Z=(target.Z+(spot.Y+auditOfficerZ)*.5f)*.5f;
            }
        }
        auditCameraEye=eye;
        reviewCamera!.LookAt(eye,target,new Vector3(0,1,0));
    }

    private void DrawAuditOfficer()
    {
        if(reviewUi?.AuditOnLocation!=true)return;
        var spot=AuditSpot();
        var position=SurfacePoint(auditOfficerX,auditOfficerZ);
        var pose=auditOfficerPose!;
        pose.LocalPosition=position;
        float yaw=(float)Math.Atan2(auditCameraEye.X-position.X,auditCameraEye.Z-position.Z);
        pose.LocalRotation=SurfaceRotation(auditOfficerZ,yaw);
        renderer.DrawModel(auditOfficer!,pose);
        float open=VillagerGaze.Opening(0,eyeTimeMs,EyeCatalog.Styles[VillagerEyes.Style(EyeCatalog.PugOfficer)].Rest,false);
        VillagerEyes.Draw(renderer,pose,auditOfficer!,EyeCatalog.PugOfficer,0,open,preparedEnvironmentTint);

        var viewport=new Viewport(0,0,640,480);
        AuditOfficerScreen=ProjectAudit(SurfacePoint(auditOfficerX,auditOfficerZ,1.52f),viewport,AuditOfficerScreen);
        AuditSpotScreen=ProjectAudit(SurfacePoint(spot.X,spot.Y,.56f),viewport,AuditSpotScreen);
        if(hasAuditReviewSpot&&auditReviewSpot.Room==room)
        {
            var outline=auditReviewSpot;
            float x=outline.X,z=outline.Z,w=outline.Width,d=outline.Depth;
            var a=SurfacePoint(x,z,.035f);var b=SurfacePoint(x+w,z,.035f);
            var c=SurfacePoint(x+w,z+d,.035f);var e=SurfacePoint(x,z+d,.035f);
            ReviewLine(a,b,.14f);ReviewLine(b,c,.14f);ReviewLine(c,e,.14f);ReviewLine(e,a,.14f);
        }
    }

    private Vector2 ProjectAudit(Vector3 point,Viewport viewport,Vector2 previous)
    {
        try
        {
            var screen=reviewCamera!.Project(point,viewport);
            if(screen.Z>=0&&screen.Z<=1)return new Vector2(screen.X,screen.Y);
        }
        catch(ArgumentException){/* A point on the camera plane has no projection. */}
        return previous;
    }

}
#endif
