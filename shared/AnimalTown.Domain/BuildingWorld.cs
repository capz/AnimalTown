namespace AnimalTown;

// Stable space keys: 0 town, 1..4 player rooms, 16..21 resident homes,
// 24 shop, 25 post office, 26 koban. These keys are independent of mesh filenames.
public readonly struct SpaceId
{
    public readonly int Value;
    public SpaceId(int value){Value=value;}
    public bool IsTown=>Value==0;
}
public readonly struct ActorLocation
{
    public readonly SpaceId Space;
    public readonly float X,Z,Yaw;
    public ActorLocation(int space,float x,float z,float yaw){Space=new SpaceId(space);X=x;Z=z;Yaw=yaw;}
}
public sealed class BuildingDefinition
{
    public readonly string Id,Exterior,Door,Floor,North,East,South,West;
    public readonly int InteriorSize;
    public readonly float HingeX,HingeZ,DoorX,DoorZ;
    public readonly float[] Fixtures,Activities;
    public readonly float DoorInset,CameraHeightScale,CameraHeightOffset,CameraBackScale,CameraBackOffset;
    public BuildingDefinition(string id,int size,string exterior,string door,string floor,string north,string east,string south,string west,float hingeX=.95f,float hingeZ=3.02f,float doorX=1.5f,float doorZ=3.5f,float[]? fixtures=null,float doorInset=.65f,float cameraHeightScale=.7f,float cameraHeightOffset=2.8f,float cameraBackScale=.9f,float cameraBackOffset=1.2f,float[]? activities=null)
    {DoorInset=doorInset;CameraHeightScale=cameraHeightScale;CameraHeightOffset=cameraHeightOffset;CameraBackScale=cameraBackScale;CameraBackOffset=cameraBackOffset;Activities=activities??new float[]{3,2,1.8f,2.2f};HingeX=hingeX;HingeZ=hingeZ;DoorX=doorX;DoorZ=doorZ;Fixtures=fixtures??new float[]{.25f,.35f,1.15f,1.6f,.5f,1,2.65f,.35f,1,.7f,.8f,2};Id=id;InteriorSize=size;Exterior=exterior;Door=door;Floor=floor;North=north;East=east;South=south;West=west;}
}
public static class BuildingCatalog
{
    public const int MaximumDefinitions=4,MaximumFixtures=32;
    public static readonly BuildingDefinition Cottage=new BuildingDefinition("cottage_small",4,"cottage-exterior","cottage-door","cottage-floor","cottage-north","cottage-east","cottage-south","cottage-west");
    public static readonly BuildingDefinition Shop=new BuildingDefinition("town_shop",8,"shop-exterior","shop-door","shop-floor","shop-north","shop-east","shop-south","shop-west",fixtures:ShopKit.Fixtures(),activities:new float[]{4,6.8f});
    public static readonly BuildingDefinition Koban=new BuildingDefinition("koban",6,"koban-exterior","koban-door","koban-floor","koban-north","koban-east","koban-south","koban-west",fixtures:new float[]{.35f,1.45f,2.2f,.95f,1.12f,0,3.65f,.3f,2,.8f,2.35f,0,.35f,.3f,.75f,.75f,1.35f,0,4.9f,3.35f,.7f,1.25f,.65f,0},activities:new float[]{1.45f,2.95f,4.65f,1.65f});
    // Persisted in the existing per-building type byte. Never renumber old homes.
    public const int StarterTentType=3;
    public static readonly BuildingDefinition StarterTent=new BuildingDefinition("indigo_tent",4,"tent-exterior","tent-door","tent-floor","tent-north","tent-east","tent-south","tent-west");
    private static BuildingDefinition[] definitions={Cottage,Shop,Koban,StarterTent};
    public static int Count=>definitions.Length;
    public static BuildingDefinition Get(int id)=>id>=0&&id<definitions.Length?definitions[id]:Cottage;
    public static bool Available(int id)=>id>=0&&id<definitions.Length;
    // Explicit bounded binary descriptor, compiled from JSON by host tools.
    public static void Configure(byte[] data)
    {
        int at=0;
        int Int(){if(at>data.Length-4)throw new InvalidOperationException("Truncated building catalog");int n=0;for(int j=0;j<4;j++)n|=data[at++]<<(j*8);return n;}
        string Text(){int n=Int();if(n<1||n>64||at>data.Length-n)throw new InvalidOperationException("Invalid building name");var chars=new char[n];for(int j=0;j<n;j++){char c=(char)data[at++];if(!(c>='a'&&c<='z'||c>='0'&&c<='9'||c=='_'||c=='-'))throw new InvalidOperationException("Invalid building identifier");chars[j]=c;}return new string(chars);}
        if(Int()!=0x424c4447||Int()!=2)throw new InvalidOperationException("Unsupported building catalog");int count=Int();if(count<1||count>MaximumDefinitions)throw new InvalidOperationException("Building catalog budget");
        var next=new BuildingDefinition[count];for(int i=0;i<count;i++){string id=Text();int size=Int();if(size<4||size>16)throw new InvalidOperationException("Interior size budget");float hx=Int()/1024f,hz=Int()/1024f,dx=Int()/1024f,dz=Int()/1024f;float inset=Int()/1024f,ch=Int()/1024f,cho=Int()/1024f,cb=Int()/1024f,cbo=Int()/1024f;
            if(inset<.3f||inset>1||ch<.4f||ch>1.2f||cho<1||cho>4||cb<.6f||cb>1.5f||cbo<.5f||cbo>3)throw new InvalidOperationException("Interior camera/socket bounds");
            int activitiesCount=Int();if(activitiesCount<1||activitiesCount>8)throw new InvalidOperationException("Activity budget");var activities=new float[activitiesCount*2];for(int k=0;k<activities.Length;k++){activities[k]=Int()/1024f;if(activities[k]<BuildingWorld.Radius||activities[k]>size-BuildingWorld.Radius)throw new InvalidOperationException("Activity outside room");}
            int countFixtures=Int();if(countFixtures<0||countFixtures>MaximumFixtures||hx<0||hx>3||hz<2.8f||hz>3.3f||dx<.55f||dx>2.45f||dz<3.25f||dz>4)throw new InvalidOperationException("Building socket bounds");
            var fixtures=new float[countFixtures*6];for(int f=0;f<fixtures.Length;f++){fixtures[f]=Int()/1024f;if(fixtures[f]<0||fixtures[f]>16)throw new InvalidOperationException("Fixture bounds");}
            for(int f=0;f<fixtures.Length;f+=6)if(fixtures[f+2]<=0||fixtures[f+3]<=0||fixtures[f+4]<=0||fixtures[f+4]>3||fixtures[f]+fixtures[f+2]>size||fixtures[f+1]+fixtures[f+3]>size||fixtures[f+5]>2||fixtures[f+5]!=(int)fixtures[f+5]||BuildingWorld.DoorClearance(size,fixtures[f],fixtures[f+1],fixtures[f+2],fixtures[f+3]))throw new InvalidOperationException("Invalid fixture layout");
            next[i]=new BuildingDefinition(id,size,Text(),Text(),Text(),Text(),Text(),Text(),Text(),hx,hz,dx,dz,fixtures,inset,ch,cho,cb,cbo,activities);for(int j=0;j<i;j++)if(next[j].Id==id)throw new InvalidOperationException("Duplicate building ID");}
        if(at!=data.Length||next[0].Id!="cottage_small")throw new InvalidOperationException("Invalid building catalog layout");definitions=next;
    }
}
public enum BuildingRole { House, Store, TownHall, Koban }

public static class BuildingWorld
{
    public const int Count=13,Actors=Town.NpcActorCount+1;
    // Use belongs to the placed building, independently of its shared art kit.
    public static BuildingRole Role(int building)
    {if(building<0||building>=Count)throw new ArgumentOutOfRangeException("building");return building==7?BuildingRole.Store:building==8?BuildingRole.TownHall:building==KobanSite.Building?BuildingRole.Koban:BuildingRole.House;}
    public static string OwnerName(GameState s,int building)
    {if(Role(building)!=BuildingRole.House)return "";int profile=BuildingProfile(building);return profile>=0?s.ProfileName(profile):s.Town.Residents[building-1].Name;}
    public static int PlayerBuilding(int profile)=>profile==0?0:8+profile;
    public static int PlayerRoom(int profile,int room=1)=>profile==0?room:28+profile*4+room-1;
    public static int RoomProfile(int space)=>space>=1&&space<=4?0:space>=32&&space<=43?(space-32)/4+1:-1;
    public static int PersonalRoom(int space)=>space>=1&&space<=4?space:space>=32&&space<=43?(space-32)%4+1:0;
    public static int BuildingProfile(int building)=>building==0?0:building>=9&&building<12?building-8:-1;
    public const float Radius=.22f;
    public static int Space(int building)=>building==0?1:building<=6?15+building:building<=8?17+building:building==KobanSite.Building?KobanSite.Room:PlayerRoom(building-8);
    public static int Building(int space)=>space>=1&&space<=4?0:space>=16&&space<=21?space-15:TownShop.IsShop(space)?7:space==25?8:space==KobanSite.Room?KobanSite.Building:space>=32&&space<=43?PlayerBuilding(RoomProfile(space)):-1;
    public static bool ValidSpace(int space)=>space==0||Building(space)>=0;
    public static bool CanVisitPublicSpace(int space)=>space==0||Building(space) is 7 or 8;
    public static bool Exists(GameState s,int building)=>building>=0&&building<Count&&(building!=KobanSite.Building||s.Town.Koban.Enabled)&&(BuildingProfile(building)<0||s.HomePlaced(BuildingProfile(building)));
    public static bool Available(GameState s,int space)=>space==0||(space!=TownShop.Upstairs||ShopLayout.Size(s)==9)&&Exists(s,Building(space))&&BuildingCatalog.Available(s.BuildingTypes[Building(space)]);
    public static BuildingDefinition Definition(GameState s,int building)=>BuildingCatalog.Get(s.BuildingTypes[building]);
    // The persistent type selects the outdoor shell. Only a starter main room
    // uses the tent walls; the cottage kit still serves every larger room.
    public static int InteriorType(GameState s,int space)
    {
        int type=s.BuildingTypes[Building(space)];
        if(type!=BuildingCatalog.StarterTentType)return type;
        return PersonalRoom(space)==1&&Size(s,space)==4?type:0;
    }
    public static int Size(GameState s,int space)
    {
        if(TownShop.IsShop(space))return ShopLayout.Size(s);
        int b=Building(space);if(b<0)return 0;
        int profile=RoomProfile(space),room=PersonalRoom(space);
        if(profile>=0&&room==1&&(s.BuildingTypes[b]==0||s.BuildingTypes[b]==BuildingCatalog.StarterTentType)){int tier=s.HomeTier(profile);return tier==0?4:tier==1?6:8;}
        if(profile>=0&&room>=2)return room==3?8:6;
        return Definition(s,b).InteriorSize;
    }
    public static void Origin(GameState s,int building,out float x,out float z)
    {if(BuildingProfile(building)>=0){int p=BuildingProfile(building);x=s.HomeX(p)+2;z=s.HomeZ(p)+1;}else if(building<=6){x=s.Town.Residents[building-1].HomeX;z=s.Town.Residents[building-1].HomeZ;}else if(building==KobanSite.Building){x=s.Town.Koban.X;z=s.Town.Koban.Z;}else{x=building==7?31:49;z=25;}}
    public static void Entrance(GameState s,int building,out float x,out float z)
    {Origin(s,building,out x,out z);var d=Definition(s,building);x+=d.DoorX;z+=d.DoorZ;}
    public static void InsideDoor(GameState s,int space,out float x,out float z)
    {int size=Size(s,space);x=size*.5f;z=size-Definition(s,Building(space)).DoorInset;}
    public static ActorLocation Location(GameState s,int actor)
    {if(actor==0)return new ActorLocation(s.Space,s.X,s.Z,s.Facing);var v=s.Town.NpcAt(actor-1);return new ActorLocation(v.Space,v.PosX,v.PosZ,v.Yaw);}
    public static void SetLocation(GameState s,int actor,ActorLocation p)
    {if(actor==0){s.Space=p.Space.Value;s.X=p.X;s.Z=p.Z;s.Facing=p.Yaw;}else{var v=s.Town.NpcAt(actor-1);v.Space=p.Space.Value;v.PosX=p.X;v.PosZ=p.Z;v.Yaw=p.Yaw;if(v.Space==0){v.X=(int)p.X;v.Z=(int)p.Z;}}}
    public static bool DoorClearance(int size,float x,float z,float w,float d)
        =>x<size*.5f+.8f&&x+w>size*.5f-.8f&&z+d>size-1.6f;
    // Simple original fixtures are shared geometry and collision data. Player
    // rooms preserve legacy furnishing; neighbours have a bed and writing desk.
    public static bool Fixture(GameState s,int space,int index,out float x,out float z,out float w,out float d,out float height)
    {
        x=z=w=d=height=0;
        if(TownShop.IsShop(space)){
            if((uint)index>=ShopLayout.Count(s,space))return false;
            ShopLayout.Bounds(s,ShopLayout.FixtureId(s,space,index),out x,out z,out w,out d,out height);return true;
        }
        if((space<16||space>21)&&space!=TownShop.Room&&space!=KobanSite.Room)return false;
        var data=Definition(s,Building(space)).Fixtures;int at=index*6;if(at<0||at+5>=data.Length)return false;
        x=data[at];z=data[at+1];w=data[at+2];d=data[at+3];height=data[at+4];return true;
    }
    public static int FixtureKind(GameState s,int space,int index)=>TownShop.IsShop(space)?0:(int)Definition(s,Building(space)).Fixtures[index*6+5];
    public static int FixtureCount(GameState s,int space)=>TownShop.IsShop(space)?ShopLayout.Count(s,space):space>=16&&space<=21||space==KobanSite.Room?Definition(s,Building(space)).Fixtures.Length/6:0;
    public static bool CanStand(GameState s,int space,float x,float z,int actor=-1,bool people=false)
    {
        if(!Available(s,space))return false;
        if(space==0){if(!s.CanWalk(x,z,0))return false;}
        else{
            int size=Size(s,space);if(!(x>=Radius&&z>=Radius&&x<size-Radius&&z<size-Radius))return false;
            // The recessed staff lane stays clear behind the narrower counter.
            if(space==TownShop.Room&&Overlaps(x,z,ShopLayout.CounterCenter-ShopLayout.StaffWidth/2,0,
                ShopLayout.StaffWidth,ShopLayout.CounterFront-ShopLayout.CounterDepth))return false;
            // The cold cases and palm pots are scenery, without sale or interaction slots.
            if(space==TownShop.Room&&size==7&&Overlaps(x,z,6.54f,.79f,.46f,5.28f))return false;
            if(space==TownShop.Upstairs&&(Overlaps(x,z,.23f,.54f,.66f,.66f)||Overlaps(x,z,8.11f,.54f,.66f,.66f)))return false;
            int fixtures=FixtureCount(s,space);for(int i=0;i<fixtures;i++)if(Fixture(s,space,i,out float fx,out float fz,out float fw,out float fd,out float _)&&Overlaps(x,z,fx,fz,fw,fd))return false;
            for(int i=0;i<s.Town.PlacedCount;i++){var p=s.Town.Placed[i];if(p.Room!=space||p.Item==Catalog.BraidedRug)continue;Footprint(p,out int w,out int d);if(Overlaps(x,z,p.Left,p.Back,w,d))return false;}
        }
        if(people)for(int i=0;i<Actors;i++)if(i!=actor&&(i==0||s.NpcPresent(i-1))&&VillagerCollision.Overlap(s,actor,i,space,x,z))return false;
        return true;
    }
    private static bool Overlaps(float x,float z,float bx,float bz,float w,float d)=>x>bx-Radius&&x<bx+w+Radius&&z>bz-Radius&&z<bz+d+Radius;
    public static void Footprint(Placement p,out int w,out int d)
    {w=Catalog.Items[p.Item].Width;d=Catalog.Items[p.Item].Height;if((p.Rotation&1)!=0){int swap=w;w=d;d=swap;}}
    public static bool Segment(GameState s,int space,float ax,float az,float bx,float bz,int actor=-1,bool people=false)
    {
        int steps=1+(int)(Math.Max(Math.Abs(bx-ax),Math.Abs(bz-az))/.1f);if(steps>256)return false;
        if(people&&!VillagerCollision.CanMove(s,actor,space,ax,az,bx,bz))return false;
        for(int i=1;i<=steps;i++)if(!CanStand(s,space,ax+(bx-ax)*i/steps,az+(bz-az)*i/steps,actor))return false;
        return space!=0||TerrainElevation.Traverse(s.Town,ax,az,bx,bz);
    }
    internal static bool MoveVillager(GameState s,int actor,float x,float z,float yaw,PortalSystem? doors,int movingActors=0)
    {
        var p=Location(s,actor);int space=p.Space.Value;
        if(!Segment(s,space,p.X,p.Z,x,z)||VillagerCollision.Contact(s,actor,0,space,p.X,p.Z,x,z))return false;
        int blocker=-1;
        for(int i=1;i<Actors;i++){
            if(i==actor||!s.NpcPresent(i-1)||!VillagerCollision.Contact(s,actor,i,space,p.X,p.Z,x,z))continue;
            // When walkers meet, re-route instead of repeatedly shoving each other off the same step.
            if(blocker>=0||(movingActors&(1<<i))!=0||doors?.Busy(i)==true)return false;
            blocker=i;
        }
        if(blocker>=0){
            var other=Location(s,blocker);
            float dx=x-p.X,dz=z-p.Z;
            bool alongX=Math.Abs(dx)>=Math.Abs(dz);
            float radius=VillagerCollision.Separation(s,actor,blocker),cross=alongX?other.Z-z:other.X-x;
            float offset=(float)Math.Sqrt(Math.Max(0,radius*radius-cross*cross))+.001f;
            float pushX=alongX?x+(dx<0?-1:1)*offset:other.X;
            float pushZ=alongX?other.Z:z+(dz<0?-1:1)*offset;
            // Keep shoves bounded by the moving villager's step, even when
            // starting from overlapping positions saved by an older build.
            if(Math.Abs(pushX-other.X)+Math.Abs(pushZ-other.Z)>Math.Abs(dx)+Math.Abs(dz)+.002f
                ||!Segment(s,space,other.X,other.Z,pushX,pushZ,blocker,true))return false;
            SetLocation(s,blocker,new ActorLocation(space,pushX,pushZ,other.Yaw));
        }
        SetLocation(s,actor,new ActorLocation(space,x,z,yaw));
        return true;
    }
}
