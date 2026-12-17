using AnimalTown;
using Dolphin.Graphics;
using System.Runtime.CompilerServices;

static void Check(bool ok,string message)
{
    if(!ok)throw new InvalidOperationException(message);
}

const string order="fox bunny giraffe cat hamster spaniel penguin whitetiger lion robin raccoon pugofficer crocodile capybara panda pig axolotl foxjacket tiger chihuahua wolf horse";
int count=VillagerAppearance.Count;
Check(string.Join(' ',VillagerAppearance.Models)==order,"Check the fit and preset order for this roster");
Check(EyeCatalog.Faces.Length==count&&EyeCatalog.Styles.Distinct().Count()==count&&
      EyeCatalog.Styles.Length==count,"Each appearance needs a fit and a distinct preset");
Check(Unsafe.SizeOf<EyeStyle>()==16,"Eye style grew");
var eyes=new PolygonEyes();
var vertices=eyes.Vertices;
Check(vertices.Length*Unsafe.SizeOf<VertexPositionColor>()==3072,"Eye scratch budget changed");
var iris=new IrisColor();
var swatches=new HashSet<uint>();
for(int i=0;i<8;i++){
    swatches.Add(iris.Color.Packed);
    iris.Update(1,0,false,.05f);
    var next=iris.Color;
    iris.Update(1,0,false,.05f);
    Check(iris.Color.Packed==next.Packed,"One swatch per flick");
    iris.Update(0,0,false,.05f);
}
Check(swatches.Count==8,"Expected eight starting colors");
iris.Update(1,0,true,.09f);
var custom=iris.Color;
iris.Update(1,0,false,.09f);
Check(!swatches.Contains(custom.Packed)&&custom.Packed==iris.Color.Packed,"Releasing Y should keep the custom hue");

int max=0,poses=0;
for(int host=0;host<count;host++)
for(int look=0;look<count;look++){
    var style=EyeCatalog.Styles[look];
    Check(style.Swatch<8,"Invalid default iris");
    iris.Select(style.Swatch);
    for(int side=-1;side<=1;side+=2)
    for(int x=-1;x<=1;x++)
    for(int y=-1;y<=1;y++)
    for(int k=0;k<=10;k++){
        int n=eyes.Build(host,look,side,custom,x,y,k*.1f);
        Check(n>0&&n<=192&&n%3==0&&vertices==eyes.Vertices,"Triangle buffer was replaced or exceeded");
        max=Math.Max(max,n/3);
        bool hasIris=false;
        for(int p=0;p<n;p+=3){
            var a=vertices[p].Position;
            var b=vertices[p+1].Position;
            var c=vertices[p+2].Position;
            float area=(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
            if(!float.IsFinite(area)||area>1e-8f)
                throw new Exception($"Winding error at {host}/{look}, side {side}, triangle {p/3}, pose {x}/{y}/{k}");
            for(int j=p;j<p+3;j++){
                var v=vertices[j];
                if(v.Color.Packed==custom.Packed)hasIris=true;
                if(k==0)Check(v.Position.Z<.421f||v.Position.Z>.424f,"Visible interior layer on closure");
            }
        }
        Check(hasIris==(k>0),"Iris should follow the opening");
        poses++;
    }
}
long before=GC.GetAllocatedBytesForCurrentThread();
for(int i=0;i<10000;i++)eyes.Build(i%count,i/3%count,1,custom,0,0,1);
Check(GC.GetAllocatedBytesForCurrentThread()==before,"Generating the geometry allocated memory");
Console.WriteLine($"{count*count} combinations, {poses} eye poses, maximum {max} triangles per submission. One 3072-byte array and no managed allocations while generating eyes.");

// Signed yaw is clockwise from +Z towards +X. Rotation of the whole
// arrangement, including across the -pi/pi seam, cannot change the result.
var gaze=new VillagerGaze(BuildingWorld.Actors+3);
Check(gaze.Degrees==80,"Attention should start at 80 degrees per side");
gaze.SetDegrees(29);Check(gaze.Degrees==30,"Lower limit");
gaze.SetDegrees(91);Check(gaze.Degrees==90,"Upper limit");
int rays=0;
for(int degrees=30;degrees<=90;degrees++){
    gaze.SetDegrees(degrees);
    for(int yaw=-180;yaw<180;yaw+=15)
    for(int angle=-180;angle<=180;angle++){
        double heading=yaw*Math.PI/180,bearing=(angle+yaw)*Math.PI/180;
        gaze.BeginFrame();
        gaze.Place(1,0,0,(float)heading);
        gaze.Place(0,(float)(2*Math.Sin(bearing)),(float)(2*Math.Cos(bearing)),0);
        bool inRange=Math.Abs(angle)<=degrees;
        Check(gaze.Target(1,out float x)==(inRange?0:-1),"Inclusive symmetric attention cone");
        float expected=inRange?(float)Math.Sin(angle*Math.PI/180):0;
        Check(Math.Abs(x-expected)<.00001f,"Signed pupil displacement");
        rays++;
    }
}
gaze.SetDegrees(80);
gaze.BeginFrame();
gaze.Place(0,20,20,0);
Check(gaze.Target(0,out _) == -1,"Self targeting");
gaze.Place(1,20,20,1);
Check(gaze.Target(0,out _) == -1,"Undefined direction at same point");
gaze.Place(2,22,22,1);
gaze.Place(3,19,21,0);
Check(gaze.Target(0,out float left)==3&&left<0,"Nearest neighbor on the left");
gaze.Place(2,21,21,0);
Check(gaze.Target(0,out float right)==2&&right>0,"Stable tie on the right");
gaze.Place(1,20,19,0);
Check(gaze.Target(0,out float neutral)==-1&&neutral==0,"Closer villager outside cone");
gaze.BeginFrame();
gaze.Place(0,20,20,0);
gaze.Place(BuildingWorld.Actors+2,20,21,0);
Check(gaze.Target(0,out _)==BuildingWorld.Actors+2,"Clear stale targets and include remote actors");
gaze.BeginFrame();
Check(gaze.Target(0,out _) == -1,"Missing actor");
Check(VillagerGaze.Opening(0,0,0,false)==0&&VillagerGaze.Opening(0,0,0,true)>0,"Capybara peek");
Check(VillagerGaze.Opening(0,3940,100,true)==0&&VillagerGaze.Opening(1,3940,100,true)==1,"Staggered blink");
Check(EyeSurface.All.Length==count,"Missing attachment");
var restPose=new float[]{0,2,0,0,-2,0,0,0,0,0,2,0,1,2,3,1};
EyeJoint bind=default,skin=default;
bind.InverseBind(restPose);
skin.AddPose(restPose,bind,.6f);
skin.AddPose(restPose,bind,.4f);
var checkPosition=skin.Transform(.5f,.75f,.25f);
Check(Math.Abs(checkPosition.X-.5f)+Math.Abs(checkPosition.Y-.75f)+Math.Abs(checkPosition.Z-.25f)<.00001f,"Bind pose cancellation");
restPose[12]+=2;
EyeJoint animated=default;
animated.AddPose(restPose,bind,1);
Check(Math.Abs(animated.Transform(0,0,0).X-2)<.00001f,"Animation follows joint");
for(int host=0;host<count;host++){
    var fit=EyeSurface.All[host];
    var style=EyeCatalog.Styles[host];
    eyes.Attach(fit,skin,0xffffff);
    Check(fit.OtherPercent<=100,"Blend weight");
    for(int side=-1;side<=1;side+=2)
    for(int aim=-1;aim<=1;aim++)
    for(int blink=0;blink<=10;blink++){
        int n=eyes.Build(host,host,side,IrisColor.Palette[style.Swatch],aim,0,blink*.1f);
        for(int i=0;i<n;i++){
            var p=eyes.Vertices[i].Position;
            Check(float.IsFinite(p.X+p.Y+p.Z)&&p.Y>0&&p.Y<1&&Math.Abs(p.Z)<.4f,"Eye escaped the model");
        }
    }
}
before=GC.GetAllocatedBytesForCurrentThread();
for(int i=0;i<10000;i++){
    gaze.BeginFrame();
    gaze.Place(0,1,1,0);
    gaze.Place(1,2,2,0);
    gaze.Target(0,out float x);
    eyes.Attach(EyeSurface.All[i%count],skin,0xeedddd);
    eyes.Build(i%count,i%count,1,custom,x,0,VillagerGaze.Opening(0,i,100,true));
}
Check(GC.GetAllocatedBytesForCurrentThread()==before,"Town gaze and eye generation allocated memory");
Console.WriteLine($"{rays} attention bearings passed, plus nearest target, blink, skin transform and allocation checks.");
