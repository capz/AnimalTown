namespace AnimalTown;

// One render-time decision drives both pose evaluation and model submission.
// Doorway visual positions, committed room changes and inspector cameras must
// be resolved before testing; simulation visibility can be a frame out of date.
public sealed class ActorFrameVisibility
{
    public readonly bool[] Visible=new bool[BuildingWorld.Actors];
    public readonly ActorLocation[] Locations=new ActorLocation[BuildingWorld.Actors];
    public readonly int[] GeometryLod=new int[BuildingWorld.Actors],AnimationStride=new int[BuildingWorld.Actors];
    public readonly int[] TextureEdges=new int[BuildingWorld.Actors];
    private readonly int[] animationLod=new int[BuildingWorld.Actors];
    private readonly int[] previousSpecies=new int[BuildingWorld.Actors];
    private readonly OpaqueActorOcclusion occlusion=new OpaqueActorOcclusion();
    public int OcclusionBuilds=>occlusion.ProjectionBuilds;
    public int OccludedActors {get;private set;}
    // Preserve geometric demand even if the renderer temporarily hides an
    // actor whose asynchronous model/instance is not ready yet.
    public int NeededMask {get;private set;}
    public int ImminentMask {get;private set;}
    public int LookaheadMask {get;private set;}
    public OpaqueActorOcclusion Occlusion=>occlusion;
    public void Prepare(GameState state,PortalSystem doors,InteriorCamera interior,int inspection,float eyeHeight,int opaqueBuildingTypes=0,bool terrainOcclusion=false,bool fullDetail=false)
    {
        bool sceneVisible=doors.PlayerFade<1;int room=state.Space;
        float size=room==0?0:BuildingWorld.Size(state,room);
        OccludedActors=NeededMask=ImminentMask=LookaheadMask=0;bool preparedOcclusion=false;
        for(int actor=0;actor<Visible.Length;actor++){
            if(actor>0&&!state.NpcPresent(actor-1)){
                Visible[actor]=false;TextureEdges[actor]=0;Locations[actor]=default;GeometryLod[actor]=animationLod[actor]=0;AnimationStride[actor]=1;previousSpecies[actor]=-1;continue;
            }
            int species=actor==0?state.Species:state.NpcSpecies(actor-1);
            if(previousSpecies[actor]!=species){TextureEdges[actor]=0;GeometryLod[actor]=animationLod[actor]=0;previousSpecies[actor]=species;}
            var p=doors.VisualLocation(state,actor);Locations[actor]=p;
            bool visible=sceneVisible&&p.Space.Value==room&&!(actor==0&&inspection!=0);
            bool imminent=false,lookahead=false;
            if(visible){
                // The existing conservative animated envelope includes ears,
                // limbs and all facing directions; retain edge intersections.
                const float scale=1.8f,radius=scale*1.5f;
                if(room==0){
                    var center=CylinderWorld.Surface(p.Z,state.Z,TerrainElevation.At(state.Town,p.X,p.Z)+scale*.5f);
                    visible=RenderView.Sphere(p.X,center.Y,center.Z,radius,state.X,state.Z,eyeHeight)&&RenderView.AboveHorizon(center.Y,center.Z,radius,state.Z,eyeHeight);
                    float near=radius+ModelResidencyDemand.ImminentGuard,far=radius+ModelResidencyDemand.OutdoorGuard;
                    imminent=visible||RenderView.Sphere(p.X,center.Y,center.Z,near,state.X,state.Z,eyeHeight)&&RenderView.AboveHorizon(center.Y,center.Z,near,state.Z,eyeHeight);
                    lookahead=imminent||RenderView.Sphere(p.X,center.Y,center.Z,far,state.X,state.Z,eyeHeight)&&RenderView.AboveHorizon(center.Y,center.Z,far,state.Z,eyeHeight);
                    if(lookahead&&actor>0&&(opaqueBuildingTypes!=0||terrainOcclusion)){
                        if(!preparedOcclusion){occlusion.Prepare(state,eyeHeight,opaqueBuildingTypes,terrainOcclusion);preparedOcclusion=true;}
                        // Upcoming envelopes include the distance that can be
                        // travelled during restoration. A current silhouette
                        // hidden by a small wall can still emerge imminently.
                        if(occlusion.Hidden(p.X,center.Y,center.Z,far))lookahead=imminent=false;
                        else if(imminent&&occlusion.Hidden(p.X,center.Y,center.Z,near))imminent=false;
                        if(visible&&occlusion.Hidden(p.X,center.Y,center.Z,radius)){visible=false;OccludedActors++;}
                    }
                    float pixels=VillagerLod.PixelHeight(center.Y,center.Z,state.Z,eyeHeight);
                    TextureEdges[actor]=actor==0?128:VillagerLod.TextureForView(p.X-state.X,p.Z-state.Z,pixels,TextureEdges[actor]);
                    GeometryLod[actor]=actor==0||!VillagerLod.CoarseAvailable(species)?0:VillagerLod.Select(pixels,GeometryLod[actor]);
                    animationLod[actor]=actor==0?0:VillagerLod.SelectAnimation(pixels,animationLod[actor]);
                }else imminent=lookahead=visible=interior.Sphere(p.X,scale*.5f,p.Z,radius,size);
            }
            // The onboarding plot preview keeps indoor detail outdoors as well.
            if(fullDetail||room!=0||actor==0){GeometryLod[actor]=0;animationLod[actor]=0;}
            AnimationStride[actor]=VillagerLod.AnimationStride(animationLod[actor]);
            if(!visible)TextureEdges[actor]=0;else if(fullDetail||room!=0)TextureEdges[actor]=128;
            Visible[actor]=visible;
            if(visible)NeededMask|=1<<actor;
            if(imminent||visible)ImminentMask|=1<<actor;
            if(lookahead||imminent||visible)LookaheadMask|=1<<actor;
        }
    }
}
