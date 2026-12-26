namespace AnimalTown;

// Rendering and resource admission consume the same exterior decisions. Room
// parts are requested by the player's actual room or an explicit door crossing.
public sealed class BuildingGraphicsDemand
{
    public const float ExteriorLookahead=4;
    public readonly byte[] Parts=new byte[BuildingCatalog.MaximumDefinitions];
    public int VisibleBuildings {get;private set;}
    public int LookaheadTypes {get;private set;}
    private readonly OpaqueActorOcclusion occlusion;
    public BuildingGraphicsDemand(OpaqueActorOcclusion? shared=null){occlusion=shared??new OpaqueActorOcclusion();}
    public void Prepare(GameState state,PortalSystem? doors,InteriorCamera? camera,int opaqueTypes,bool terrain,bool preview)
    {
        Array.Clear(Parts,0,Parts.Length);VisibleBuildings=LookaheadTypes=0;
        if(state.Space==0){
            float eye=TerrainElevation.At(state.Town,state.X,state.Z);
            occlusion.Prepare(state,eye,opaqueTypes,terrain);
            for(int building=0;building<BuildingWorld.Count;building++){
                if(!BuildingWorld.Exists(state,building))continue;
                BuildingWorld.Origin(state,building,out float x,out float z);
                float height=TerrainElevation.At(state.Town,x+1.5f,z+1.5f);
                var p=CylinderWorld.Surface(z,state.Z,height);
                float cy=p.Y+1.6f,cz=p.Z+1.5f;
                if(RenderView.Sphere(x+1.5f,cy,cz,3.5f,state.X,state.Z,eye)&&
                   RenderView.AboveHorizon(cy,cz,3.5f,state.Z,eye)&&!occlusion.Hidden(x+1.5f,cy,cz,3.5f)){
                    VisibleBuildings|=1<<building;Parts[state.BuildingTypes[building]]|=3;
                }else{
                    // Reuse this projection and the existing opaque proxies.
                    // Nearby shells/doors may load before reveal without
                    // entering the current draw or scene-readiness masks.
                    const float guard=3.5f+ExteriorLookahead;
                    if(RenderView.Sphere(x+1.5f,cy,cz,guard,state.X,state.Z,eye)&&
                       RenderView.AboveHorizon(cy,cz,guard,state.Z,eye)&&!occlusion.Hidden(x+1.5f,cy,cz,guard))
                        LookaheadTypes|=1<<state.BuildingTypes[building];
                }
            }
        }else DemandRoom(state,state.Space,doors,camera,false);
        if(preview)Parts[state.BuildingTypes[BuildingWorld.PlayerBuilding(state.ActiveProfile)]]|=3;
        if(doors!=null&&doors.Busy(0)){
            var crossing=doors.Actors[0];
            // Once the player is outside, only the shell and closing door
            // remain visible. Keep them pinned through the last animation tick.
            if(doors.PlayerExiting&&crossing.Committed){
                int building=BuildingWorld.Building(crossing.Source.Space.Value);
                if(building>=0&&BuildingWorld.Exists(state,building))Parts[state.BuildingTypes[building]]|=3;
            }else DemandRoom(state,crossing.Source.Space.Value,doors,camera,true);
            DemandRoom(state,crossing.Destination.Space.Value,doors,camera,true);
        }
    }
    private void DemandRoom(GameState state,int space,PortalSystem? doors,InteriorCamera? camera,bool crossing)
    {
        int building=BuildingWorld.Building(space);
        if(building<0||!BuildingWorld.Exists(state,building))return;
        int type=BuildingWorld.InteriorType(state,space);
        camera?.Configure(BuildingWorld.Definition(state,building));
        if(TownShop.IsShop(space)){
            if(crossing)Parts[type]|=3;
            return;
        }
        int mask=4;
        for(int wall=0;wall<4;wall++)if(camera==null||camera.WallVisible(wall))mask|=1<<(wall+3);
        if(camera==null||camera.WallVisible(2)||doors!=null&&doors.Openness(building)>0)mask|=2;
        if(type==BuildingCatalog.StarterTentType)mask&=~2;
        if(crossing)Parts[state.BuildingTypes[building]]|=3;
        Parts[type]|=(byte)mask;
    }
}
