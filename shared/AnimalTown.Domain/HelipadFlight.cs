namespace AnimalTown;

public sealed partial class Town
{
    private HelipadPlot helipad;
    // The pad is the only 4x3 building in the terrain stream. Reuse its
    // saved footprint, including on old cards and hosted town snapshots.
    public HelipadPlot Helipad=>helipad;
    private void LocateHelipad()
    {
        if(helipad.Matches(Tiles))return;
        helipad=default;
        for(int z=1;z<=Height-HelipadSite.Depth-4;z++)
            for(int x=1;x<Width-HelipadSite.Width;x++){
                if(Tiles[z*Width+x]!=(byte)Terrain.Building)continue;
                var candidate=new HelipadPlot(x,z);
                if(candidate.Matches(Tiles)){helipad=candidate;return;}
            }
    }
}

public readonly struct HelipadPlot
{
    public readonly int X,Z;
    internal HelipadPlot(int x,int z){X=x;Z=z;}
    public bool Exists=>X>0;
    public float CenterX=>X+HelipadSite.Width*.5f;
    public float CenterZ=>Z+HelipadSite.Depth*.5f;
    public float DoorX=>CenterX-.18f;
    public float DoorZ=>CenterZ+.62f;
    public float StepZ=>Z+HelipadSite.Depth+.16f;

    internal bool Matches(byte[] tiles)
    {
        if(!Exists)return false;
        for(int row=0;row<HelipadSite.Depth;row++){
            int start=(Z+row)*Town.Width+X;
            if(tiles[start-1]==(byte)Terrain.Building||tiles[start+HelipadSite.Width]==(byte)Terrain.Building)return false;
            for(int col=0;col<HelipadSite.Width;col++)
                if(tiles[start+col]!=(byte)Terrain.Building)return false;
        }
        return true;
    }

    public bool AtGate(int x,int z)=>Exists&&x>=X-2&&x<=X+HelipadSite.Width+2&&z>=Z-2&&z<=Z+HelipadSite.Depth+2;
    public bool ArrivalLaneContains(int x,int z)=>Exists&&x>=X-1&&x<=X+HelipadSite.Width&&z>=Z+HelipadSite.Depth&&z<=Z+HelipadSite.Depth+3;
}

public static class HelipadSite
{
    // Original coordinates for legacy callers without a town.
    public const int X=34,Z=7,Width=4,Depth=3;
    // Keep the flat mesh just above the ground to avoid coplanar depth conflicts.
    public const float CenterX=X+Width*.5f,CenterZ=Z+Depth*.5f,DeckHeight=.025f;
    public const float DoorX=CenterX-.18f,DoorZ=CenterZ+.62f,DoorHeight=DeckHeight+.44f;
    internal const float StepZ=Z+Depth+.16f;
    private static readonly float[] arrivalOffsets={0,-1,1,-2,2};

    public static bool Exists(Town town)
        =>town.Helipad.Exists;

    public static bool AtGate(int x,int z)=>x>=X-2&&x<=X+Width+2&&z<=Z+Depth+2;

    public static bool ArrivalLaneContains(int x,int z)
        =>x>=X-1&&x<=X+Width&&z>=Z+Depth&&z<=Z+Depth+3;

    public static bool TryArrival(GameState state,out float x,out float z)
    {
        var pad=state.Town.Helipad;
        if(pad.Exists&&BuildingWorld.CanStand(state,0,pad.DoorX,pad.StepZ,0,true)){
            // Keep the walk to the pad on dry navigable ground.
            for(int row=0;row<3;row++)foreach(float offset in arrivalOffsets){
                x=pad.CenterX+offset;z=pad.Z+Depth+1.3f+row;
                if(BuildingWorld.Segment(state,0,pad.DoorX,pad.StepZ,x,z,0,true))return true;
            }
        }
        x=z=0;return false;
    }
}

public enum FlightPhase { Parked,Boarding,Takeoff,Cruise,Landing,Disembarking }

public sealed class HelipadFlight
{
    private const int BoardTicks=38,TakeoffTicks=42,LandTicks=42,ExitTicks=34;
    private HelipadPlot pad=new HelipadPlot(HelipadSite.X,HelipadSite.Z);
    public void SetSite(HelipadPlot site)=>pad=site;
    private int tick;
    private float departureDistance=5.8f;
    public FlightPhase Phase {get;private set;}
    public int Direction {get;private set;}=1;
    public bool Active=>Phase!=FlightPhase.Parked;
    public bool PlayerOnboard=>Phase==FlightPhase.Takeoff||Phase==FlightPhase.Cruise||Phase==FlightPhase.Landing;
    public bool PlayerWalking=>Phase==FlightPhase.Boarding||Phase==FlightPhase.Disembarking;
    private float Progress(int duration)=>(float)tick/duration;
    private static float Ease(float t)=>t*t*(3-2*t);
    private static float Mix(float a,float b,float t)=>a+(b-a)*t;

    public void Board(int direction,bool leaveView=false)
    {
        if(Active)return;
        departureDistance=leaveView?20f:5.8f;
        Direction=direction<0?-1:1;Phase=FlightPhase.Boarding;tick=0;
    }

    public void Tick()
    {
        switch(Phase){
            case FlightPhase.Boarding:if(++tick>=BoardTicks){Phase=FlightPhase.Takeoff;tick=0;}break;
            case FlightPhase.Takeoff:if(++tick>=TakeoffTicks){Phase=FlightPhase.Cruise;tick=0;}break;
            case FlightPhase.Landing:if(++tick>=LandTicks){Phase=FlightPhase.Disembarking;tick=0;}break;
            case FlightPhase.Disembarking:if(++tick>=ExitTicks)Cancel();break;
        }
    }

    public void Land(){if(Phase==FlightPhase.Cruise){Phase=FlightPhase.Landing;tick=0;}}
    public void Cancel(){Phase=FlightPhase.Parked;tick=0;}

    public void PlayerPose(float standX,float standZ,out float x,out float z,out float height,out float yaw)
    {
        float t=Phase==FlightPhase.Boarding?Ease(Progress(BoardTicks)):1-Ease(Progress(ExitTicks));
        // Walk to the pad, then climb into the cabin.
        float approach=Math.Min(1,t/.55f),climb=Math.Max(0,(t-.55f)/.45f);
        x=Mix(standX,pad.DoorX,approach);
        z=Mix(Mix(standZ,pad.StepZ,approach),pad.DoorZ,climb);
        height=HelipadSite.DoorHeight*climb;
        yaw=Phase==FlightPhase.Boarding?(float)Math.PI:0;
    }

    public void CraftPose(out float x,out float height,out float yaw,out float door)
    {
        x=pad.CenterX;height=HelipadSite.DeckHeight;yaw=0;door=0;
        if(Phase==FlightPhase.Boarding){door=Math.Min(1,Progress(BoardTicks)*5);return;}
        if(Phase==FlightPhase.Disembarking){door=1;return;}
        if(Phase==FlightPhase.Takeoff){
            float t=Progress(TakeoffTicks),travel=Ease(Math.Max(0,(t-.22f)/.78f));
            x+=Direction*departureDistance*travel;height+=3.35f*Ease(Math.Max(0,(t-.15f)/.85f));
            door=Math.Max(0,1-t*7);yaw=Direction<0?(float)Math.PI*travel:0;return;
        }
        if(Phase==FlightPhase.Landing){
            float t=Progress(LandTicks),remaining=1-Ease(t);
            x-=Direction*6.5f*remaining;height+=3.1f*remaining;
            yaw=Direction<0?(float)Math.PI*Math.Min(1,remaining*2):0;
        }
    }
}
