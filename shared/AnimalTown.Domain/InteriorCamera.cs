namespace AnimalTown;

// Four cardinal views with a temporary conversation shot in Hearth's shop.
// Movement, rendering and visibility consume the same interpolated basis.
public sealed class InteriorCamera
{
    public const float TargetY=.7f;
    private const float RoomDistance=.9f,ConversationDistance=2f/3;
    public int Quarter {get;private set;}
    public float Angle {get;private set;}
    private float target;private bool armed=true;
    private const int ConversationTicks=15; // Half a second at 30 Hz.
    private bool talking;
    public bool ShopMenuOnRight=>talking&&shopOnRight;
    private bool shopOnRight;
    private int conversationTick;
    private float blend,shopAngle,shopTargetX,shopTargetZ;
    public bool FramingShopkeeper=>talking||conversationTick>0;
    private float ViewAngle=>Angle+(shopAngle-Angle)*blend;
    private BuildingDefinition definition=BuildingCatalog.Cottage;
    private BuildingDefinition? cachedDefinition;
    private float cachedAngle=float.NaN,cachedSize,cachedAspect;
    private readonly Hypercube.CameraFrustum frustum=new Hypercube.CameraFrustum(2,5.6f,6.8f,2,.7f,2,0,1,0,CylinderWorld.CameraFieldOfView,4f/3,.1f,64);
    private bool decorating;
    public void Decorate(bool enable){decorating=enable;cachedAngle=float.NaN;}
    public void Configure(BuildingDefinition value){definition=value;}
    public void Reset()
    {
        decorating=false;Quarter=0;Angle=target=0;armed=true;
        talking=false;conversationTick=0;blend=0;cachedAngle=float.NaN;
    }

    // Only interaction with the actor starts a shot. The same menus can also
    // be opened from a display or a debug command without moving the camera.
    public void BeginShopConversation(GameState state)
    {
        if(state.Space!=TownShop.Room)return;
        talking=true;
        float x=state.Shopkeeper.X,dx=state.X-x,dz=state.Z-ShopkeeperDuty.Back;
        // Reverse a returning shot unless the player crossed the counter.
        if(conversationTick!=0&&shopOnRight==(dx<0))return;
        shopOnRight=dx<0;
        // Project Hearth opposite the panel at 30% or 70% in both aspect
        // ratios. Place the aim point one metre in front of the duck.
        const float lead=1,faceHeight=1.35f;
        float size=BuildingWorld.Size(state,TownShop.Room),back=Back(size,1),height=Height(size,1);
        float drop=height-TargetY;
        float depth=(back*(back+lead)+drop*(height-faceHeight))/(float)Math.Sqrt(back*back+drop*drop);
        float offset=RenderView.TanX*(shopOnRight?-.4f:.4f)*depth;
        // Offset from the customer's line of sight so their head cannot
        // hide the duck when standing directly across the counter.
        float bearing=PlayerMovement.Yaw(dx,dz)+(shopOnRight?.8f:-.8f);
        float yaw=bearing+(float)Math.Atan2(offset,back+lead);
        float sin=(float)Math.Sin(yaw),cos=(float)Math.Cos(yaw);
        shopTargetX=x+lead*sin-offset*cos;
        shopTargetZ=ShopkeeperDuty.Back+lead*cos+offset*sin;
        // Orbit along the shortest arc, including after several full turns.
        shopAngle=Angle+(float)Math.Atan2(Math.Sin(yaw-Angle),Math.Cos(yaw-Angle));
    }
    public void TickShopConversation(bool menuOpen)
    {
        if(!menuOpen)talking=false;
        if(talking?conversationTick==ConversationTicks:conversationTick==0)return;
        conversationTick+=talking?1:-1;
        float t=conversationTick/(float)ConversationTicks;
        blend=t*t*(3-2*t);
        cachedAngle=float.NaN;
    }
    public void Tick(float cstick,bool recenter)
    {
        if(recenter){Quarter=0;target=0;}
        if(Math.Abs(cstick)<.25f)armed=true;
        if(armed&&Math.Abs(cstick)>.65f){Quarter+=(cstick>0?1:-1);target=Quarter*(float)Math.PI*.5f;armed=false;}
        float delta=target-Angle;Angle+=Math.Abs(delta)<.005f?delta:delta*.25f;
        if(Math.Abs(Angle)>100){float wrap=(float)Math.PI*2*(int)(Angle/((float)Math.PI*2));Angle-=wrap;target-=wrap;Quarter=(int)Math.Round(target/((float)Math.PI*.5f));}
    }
    public void Movement(float x,float y,out float worldX,out float worldY)
    {float sin=(float)Math.Sin(ViewAngle),cos=(float)Math.Cos(ViewAngle);worldX=x*cos-y*sin;worldY=x*sin+y*cos;}
    // Move along the eye-to-target line to preserve the room pitch. Hearth's
    // close-up keeps its own framing relative to the authored building camera.
    private float Back(float size,float amount)
        =>decorating?size*.62f:(size*definition.CameraBackScale+definition.CameraBackOffset)*(RoomDistance+(ConversationDistance-RoomDistance)*amount);
    private float Height(float size,float amount)
    {
        if(decorating)return size*1.14f+TargetY;
        float authored=size*definition.CameraHeightScale+definition.CameraHeightOffset;
        float room=TargetY+(authored-TargetY)*RoomDistance;
        return room+(authored*ConversationDistance-room)*amount;
    }
    public float TargetX(float size)=>size*.5f+(shopTargetX-size*.5f)*blend;
    public float TargetZ(float size)=>size*.5f+(shopTargetZ-size*.5f)*blend;
    public float EyeX(float size)=>TargetX(size)+(float)Math.Sin(ViewAngle)*Back(size,blend);
    public float EyeZ(float size)=>TargetZ(size)+(float)Math.Cos(ViewAngle)*Back(size,blend);
    public float EyeY(float size)=>Height(size,blend);
    public bool WallVisible(int wall)
    {
        float dot=wall==0?-(float)Math.Cos(ViewAngle):wall==1?(float)Math.Sin(ViewAngle):wall==2?(float)Math.Cos(ViewAngle):-(float)Math.Sin(ViewAngle);
        // Keep edge-on side walls in cardinal views; only cut away the front.
        // During a turn, hide both near walls rather than blocking the room.
        return dot<.05f;
    }
    public bool Sphere(float x,float y,float z,float radius,float size)
    {
        if(cachedAngle!=Angle||cachedSize!=size||cachedDefinition!=definition||cachedAspect!=RenderView.AspectRatio){
            frustum.Set(EyeX(size),EyeY(size),EyeZ(size),TargetX(size),TargetY,TargetZ(size),0,1,0,CylinderWorld.CameraFieldOfView,RenderView.AspectRatio,.1f,64);
            cachedAngle=Angle;cachedSize=size;cachedDefinition=definition;cachedAspect=RenderView.AspectRatio;
        }
        return frustum.Sphere(x,y,z,radius+.025f);
    }
}
