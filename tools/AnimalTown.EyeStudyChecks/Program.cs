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
