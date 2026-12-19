namespace AnimalTown;

// Residency follows shared species, spaces and an expanded drawable envelope.
// The player and both sides of a doorway remain pinned until the crossing ends.
public sealed class ModelResidencyDemand
{
    public const int SpeciesCount=VillagerSpecies.Count;
    // 24 metres gives about four seconds at combined player/NPC running speed.
    // This is extra distance beyond the visible silhouette, including horizon
    // and viewport edges, for queued, frame-budgeted ARAM restoration.
    public const float OutdoorGuard=24;
    public const float ImminentGuard=12;
    public readonly bool[] Required=new bool[SpeciesCount];
    public int DestinationSpace {get;private set;}=-1;
    public int RequiredActors {get;private set;}=1;
    public int LookaheadSpecies {get;private set;}
    private int sceneSpecies,imminentSpecies;
    public bool SceneRequired(int species)=>(sceneSpecies&(1<<species))!=0;
    public int Priority(int species)=>SceneRequired(species)?0:(imminentSpecies&(1<<species))!=0?1:2;
    public void Prepare(GameState state,PortalSystem doors,bool pinAll=false,int targetSpace=-1,bool underMemoryPressure=false,bool waitingForHeadroom=false,int visibleActors=-1,int imminentActors=-1,int lookaheadActors=-1)
    {
        DestinationSpace=doors.Busy(0)?doors.Actors[0].Destination.Space.Value:targetSpace;
        LookaheadSpecies=0;
        if(visibleActors>=0){
            RequiredActors=visibleActors|1;Array.Clear(Required,0,Required.Length);
            int upcoming=waitingForHeadroom?RequiredActors:underMemoryPressure?imminentActors:lookaheadActors;
            if(upcoming<0)upcoming=RequiredActors;
            upcoming|=RequiredActors;
            sceneSpecies=imminentSpecies=1<<state.Species;
            Required[state.Species]=true;
            for(int npc=0;npc<Town.NpcActorCount;npc++)if(state.NpcPresent(npc)){
                int actor=npc+1;
                if(pinAll)RequiredActors|=1<<actor;
                int species=state.NpcSpecies(npc),bit=1<<actor;
                // Pressure narrows Required. Keep the outer guard as a
                // retirement hint for all actors sharing a species.
                if(lookaheadActors>=0&&(lookaheadActors&bit)!=0)LookaheadSpecies|=1<<species;
                if((RequiredActors&bit)!=0)sceneSpecies|=1<<species;
                if((RequiredActors&bit)!=0||imminentActors>=0&&(imminentActors&bit)!=0)imminentSpecies|=1<<species;
                if((upcoming&bit)!=0||pinAll)Required[species]=true;
            }
            if(pinAll){Array.Fill(Required,true);sceneSpecies=imminentSpecies=-1;}
            return;
        }
        // An actual essential allocation waiting for reclamation takes
        // precedence over optional lookahead. Zero guard retains full drawable
        // bounds and transition endpoints, including both portal spaces.
        float guard=waitingForHeadroom?0:underMemoryPressure?ImminentGuard:OutdoorGuard;
        sceneSpecies=imminentSpecies=1<<state.Species;
        for(int species=0;species<Required.Length;species++){
            Required[species]=pinAll||species==state.Species||UsesSpace(state,doors,species,state.Space,guard)||
                DestinationSpace>=0&&UsesSpace(state,doors,species,DestinationSpace,guard)||
                waitingForHeadroom&&(DrawableUsesSpace(state,doors,species,state.Space)||
                    DestinationSpace>=0&&DrawableUsesSpace(state,doors,species,DestinationSpace));
            if(DrawableUsesSpace(state,doors,species,state.Space)||DestinationSpace>=0&&DrawableUsesSpace(state,doors,species,DestinationSpace))sceneSpecies|=1<<species;
            if(ImminentUsesSpace(state,doors,species,state.Space)||DestinationSpace>=0&&ImminentUsesSpace(state,doors,species,DestinationSpace))imminentSpecies|=1<<species;
        }
        if(pinAll)sceneSpecies=imminentSpecies=-1;
    }
    public static bool UsesSpace(GameState state,PortalSystem doors,int species,int space)
        =>UsesSpace(state,doors,species,space,OutdoorGuard);
    public static bool ImminentUsesSpace(GameState state,PortalSystem doors,int species,int space)
        =>UsesSpace(state,doors,species,space,ImminentGuard);
    private static bool UsesSpace(GameState state,PortalSystem doors,int species,int space,float guard)
    {
        if(species==state.Species)return true;
        for(int npc=0;npc<Town.NpcActorCount;npc++){
            if(!state.NpcPresent(npc)||state.NpcSpecies(npc)!=species)continue;int actor=npc+1;
            var resident=state.Town.NpcAt(npc);
            if(resident.Space==space&&(space!=0||OutdoorImminent(state,doors,resident.PosX,resident.PosZ,guard)))return true;
            if(!doors.Busy(actor))continue;
            var transition=doors.Actors[actor];
            if(transition.Source.Space.Value==space&&(space!=0||OutdoorImminent(state,doors,transition.Source.X,transition.Source.Z,guard))||
                transition.Destination.Space.Value==space&&(space!=0||OutdoorImminent(state,doors,transition.Destination.X,transition.Destination.Z,guard)))return true;
        }
        return false;
    }
    // Lookahead may request an invisible actor without blocking simulation or
    // drawing. Only the actual drawable envelope gates the current scene.
    public static bool DrawableUsesSpace(GameState state,PortalSystem doors,int species,int space)
    {
        if(species==state.Species)return true;
        for(int npc=0;npc<Town.NpcActorCount;npc++){
            if(!state.NpcPresent(npc)||state.NpcSpecies(npc)!=species||state.Town.NpcAt(npc).Space!=space)continue;
            if(space!=0)return true;var location=doors.VisualLocation(state,npc+1);
            if(OutdoorImminent(state,doors,location.X,location.Z,0))return true;
        }
        return false;
    }
    private static bool OutdoorImminent(GameState state,PortalSystem doors,float x,float z,float guard)
    {
        OutdoorFocus(state,doors,out float focusX,out float focusZ);
        float eyeHeight=TerrainElevation.At(state.Town,focusX,focusZ);
        var point=CylinderWorld.Surface(z,focusZ,TerrainElevation.At(state.Town,x,z)+.9f);
        return RenderView.Sphere(x,point.Y,point.Z,2.7f+guard,focusX,focusZ,eyeHeight)&&
            RenderView.AboveHorizon(point.Y,point.Z,2.7f+guard,focusZ,eyeHeight);
    }
    private static void OutdoorFocus(GameState state,PortalSystem doors,out float focusX,out float focusZ)
    {
        focusX=state.X;focusZ=state.Z;
        if(state.Space!=0){
            int building=BuildingWorld.Building(state.Space);
            if(!BuildingWorld.Exists(state,building))return;
            var crossing=doors.Actors[0];
            if(doors.Busy(0)&&crossing.Destination.Space.IsTown){focusX=crossing.Destination.X;focusZ=crossing.Destination.Z;}
            else{BuildingWorld.Entrance(state,building,out focusX,out focusZ);focusZ+=1;}
        }
    }
}
