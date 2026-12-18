using AnimalTown;

// Managed regression and submission-count harness. No emulator/GX timings:
// triangles are built as in TerrainWalls, while the independent oracle clips
// each triangle in camera space and computes its CW front-face normal.
internal static class CliffBatchVisibilityChecks
{
    private readonly record struct V(double X,double Y,double Z)
    {
        public static V operator +(V a,V b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static V operator -(V a,V b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static V operator *(V a,double b)=>new(a.X*b,a.Y*b,a.Z*b);
        public double Dot(V b)=>X*b.X+Y*b.Y+Z*b.Z;
        public V Cross(V b)=>new(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
        public double Length()=>Math.Sqrt(Dot(this));
    }
    private readonly record struct Triangle(V A,V B,V C);
    private sealed class Batch
    {
        public CliffBatchBounds Metadata;
        public readonly List<Triangle> Triangles=new();
        public void Add(Triangle t)
        {
            // Make the oracle consume the same float positions as the mesh.
            V Float(V v)=>new((float)v.X,(float)v.Y,(float)v.Z);
            var a=Float(t.A);var b=Float(t.B);var c=Float(t.C);
            Metadata.Add((float)a.X,(float)a.Y,(float)a.Z,(float)b.X,(float)b.Y,(float)b.Z,(float)c.X,(float)c.Y,(float)c.Z);
            Triangles.Add(new Triangle(a,b,c));
        }
        public void Add(Batch b){foreach(var t in b.Triangles)Add(t);}
    }
    private readonly record struct Camera(float X,float Z,float Height,bool Wide)
    {
        public V Eye=>new(X,CylinderWorld.CameraHeight+Height,Z+CylinderWorld.CameraBack);
        public V Forward=>new(0,-CylinderWorld.CameraHeight,-CylinderWorld.CameraBack-CylinderWorld.CameraAimAhead);
        public V UnitForward=>Forward*(1/Forward.Length());
        public V Up=>new(0,-UnitForward.Z,UnitForward.Y);
        public double TanY=>Math.Tan(CylinderWorld.CameraFieldOfView*Math.PI/360);
        public double TanX=>TanY*(Wide?16d/9:4d/3);
        public CliffVisibility View=>new(X,Z,Height);
        public V CameraPoint(double x,double y,double depth)=>Eye+new V(x,0,0)+Up*y+UnitForward*depth;
    }
    private static void Check(bool condition,string message)
    {if(!condition)throw new InvalidOperationException("Cliff batch visibility: "+message);}

    private static void WriteSettingsChecksum(byte[] data)
    {
        // Independent fixture writer for the historical and malformed records.
        uint hash=2166136261;
        for(int i=0;i<data.Length-4;i++)hash=unchecked((hash^data[i])*16777619);
        for(int i=0;i<4;i++)data[data.Length-4+i]=(byte)(hash>>(i*8));
    }
    private static void CheckInvalidSettings(byte[] data,string label)
    {
        try{DevConfig.Decode(data);}
        catch(System.IO.IOException){return;}
        Check(false,label+": invalid dev configuration accepted");
    }
    private static void SettingsChecks()
    {
        var defaults=new DevConfig();var original=defaults.Encode();
        Check(!defaults.EnableCliffVisibility&&DevConfig.Count==38&&original.Length==48&&original[3]==10,
            "new cards must default to off without changing the historical setting count or encoding");
        int[] legacyCounts={27,29,30,31,32,34,34,36,37,38,38,38};
        // Build every supported historical ATD version, not merely the three
        // modern variants, with valid original counts, padding and checksum.
        for(int version=1;version<=12;version++){
            int checksum=version==1?32:version<6?36:version<9?40:44;
            var old=new byte[checksum+4];Array.Copy(original,old,4+legacyCounts[version-1]);old[3]=(byte)version;
            if(version>=11)old[42]=1;if(version>=12)old[43]=1;
            WriteSettingsChecksum(old);var loaded=DevConfig.Decode(old);
            Check(!loaded.EnableCliffVisibility,"legacy version "+version+" opted in");
            Check(loaded.TextureFreeTrees==(version>=11)&&loaded.TextureFreeBuildings==(version>=12),
                "legacy version "+version+" lost material preferences");
        }
        // Saving enabled and disabled must preserve other persisted choices;
        // turning off must restore the exact original compatible payload.
        foreach(bool trees in new[]{false,true})
        foreach(bool buildings in new[]{false,true}){
            var settings=new DevConfig{TextureFreeTrees=trees,TextureFreeBuildings=buildings};
            settings.Values[DevConfig.SnowEnabledIndex]=0;
            var off=settings.Encode();
            Check(off.Length==48&&off[3]==(buildings?12:trees?11:10),"off format changed");
            var loadedOff=DevConfig.Decode(off);
            Check(!loadedOff.EnableCliffVisibility&&loadedOff.TextureFreeTrees==trees&&loadedOff.TextureFreeBuildings==buildings,
                "off preference failed to load");
            loadedOff.EnableCliffVisibility=true;var on=loadedOff.Encode();
            Check(on.Length==52&&on[3]==13&&on[44]==1&&on[45]==0&&on[46]==0&&on[47]==0,"enabled preference encoding");
            var loadedOn=DevConfig.Decode(on);
            Check(loadedOn.EnableCliffVisibility&&loadedOn.TextureFreeTrees==trees&&loadedOn.TextureFreeBuildings==buildings&&!loadedOn.SnowEnabled,
                "opt-in round trip lost a persisted preference");
            Check(loadedOn.Encode().SequenceEqual(on),"v13 round trip changed bytes");
            loadedOn.EnableCliffVisibility=false;
            Check(loadedOn.Encode().SequenceEqual(off)&&!DevConfig.Decode(loadedOn.Encode()).EnableCliffVisibility,
                "turning off failed to restore compatible format and saved disabled preference");
        }
        var enabled=new DevConfig{EnableCliffVisibility=true}.Encode();
        for(int i=42;i<=47;i++){
            var invalid=(byte[])enabled.Clone();invalid[i]=(byte)(i<45?2:1);WriteSettingsChecksum(invalid);
            CheckInvalidSettings(invalid,"v13 invalid flag or padding byte "+i);
        }
        var disabled=(byte[])enabled.Clone();disabled[44]=0;WriteSettingsChecksum(disabled);
        Check(!DevConfig.Decode(disabled).EnableCliffVisibility&&DevConfig.Decode(disabled).Encode().SequenceEqual(original),
            "valid v13 disabled preference not canonicalized to old format");
        var damaged=(byte[])enabled.Clone();damaged[^1]^=1;
        CheckInvalidSettings(damaged,"v13 damaged checksum");
        CheckInvalidSettings(enabled[..48],"v13 truncated record");
        var extended=new byte[56];Array.Copy(enabled,extended,enabled.Length);WriteSettingsChecksum(extended);
        CheckInvalidSettings(extended,"v13 extended record");
        Console.WriteLine("cliff culling settings: default-off, legacy v1–12, v13 persistence, off migration and corruption checks passed");
    }
    private static V Bend(float x,float z,float h)
    {
        // TerrainWalls.Point: interpolate between bent rows, including lips
        // and diagonal half-sections, rather than evaluating an ideal smooth arc.
        int row=(int)Math.Floor(z);float t=z-row;
        var a=CylinderWorld.Surface(row,0);var b=CylinderWorld.Surface(row+1,0);
        float ay=a.Y+h*a.UpY,az=a.Z+h*a.UpZ,by=b.Y+h*b.UpY,bz=b.Z+h*b.UpZ;
        return new V(x,ay+(by-ay)*t,az+(bz-az)*t);
    }
    private static V Scroll(V p,float focusZ)
    {
        // Independently rotate about the cylinder axis and offset the center,
        // in double precision; no metadata or RenderView helpers in the oracle.
        double angle=-focusZ/(double)CylinderWorld.Radius,s=Math.Sin(angle),c=Math.Cos(angle);
        double radial=p.Y+CylinderWorld.Radius;
        return new V(p.X,c*radial-s*p.Z-CylinderWorld.Radius,s*radial+c*p.Z+focusZ);
    }
    private static Triangle Scroll(Triangle t,float z)=>new(Scroll(t.A,z),Scroll(t.B,z),Scroll(t.C,z));
    private static double Facing(Triangle t,Camera camera)
    {
        // TerrainWalls emits (p0,p2,p1), (p0,p3,p2): GX uses clockwise front
        // faces. A mathematical CCW normal must therefore be negated.
        V n=(t.C-t.A).Cross(t.B-t.A);double length=n.Length();
        return length==0?double.NaN:n.Dot(camera.Eye-t.A)/length;
    }
    private static double Plane(V p,Camera camera,int plane)
    {
        V delta=p-camera.Eye;double depth=delta.Dot(camera.UnitForward),x=delta.X,y=delta.Dot(camera.Up);
        // Oracle clips against a slightly enlarged ideal frustum to allow
        // rounding in the actual GX matrix/rigid transform, independently
        // from the larger guard that production metadata must use.
        return (plane switch{
            0=>depth-CylinderWorld.Near,1=>CylinderWorld.Far-depth,
            2=>depth*camera.TanX+x,3=>depth*camera.TanX-x,
            4=>depth*camera.TanY+y,_=>depth*camera.TanY-y})+.0001;
    }
    private static bool Intersects(Triangle t,Camera camera)
    {
        // Sutherland-Hodgman in 3D camera planes. It detects a clipped visible
        // triangle even when none of its original vertices are in the frustum.
        var polygon=new List<V>{t.A,t.B,t.C};
        for(int p=0;p<6&&polygon.Count>0;p++){
            var next=new List<V>();V a=polygon[^1];double da=Plane(a,camera,p);
            foreach(V b in polygon){
                double db=Plane(b,camera,p);
                if((da>=0)!=(db>=0))next.Add(a+(b-a)*(da/(da-db)));
                if(db>=0)next.Add(b);a=b;da=db;
            }
            polygon=next;
        }
        return polygon.Count>0;
    }
    private static CliffCullResult Compare(Batch batch,Camera camera,string label)
    {
        RenderView.SetWidescreen(camera.Wide);
        var result=batch.Metadata.Cull(camera.View);
        if(result==CliffCullResult.Visible)return result;
        foreach(var baked in batch.Triangles){
            var triangle=Scroll(baked,camera.Z);
            if(result==CliffCullResult.Bounds)Check(!Intersects(triangle,camera),label+": bounds rejected clipped triangle");
            else if(result==CliffCullResult.Facing)Check(Facing(triangle,camera)<0,label+": facing rejected front/grazing/unknown triangle");
            else Check(false,label+": unknown decision");
        }
        return result;
    }

    private static readonly (float Dx,float Dz)[] Directions={
        (1,0),(0,1),(-1,0),(0,-1),(.5f,.5f),(-.5f,.5f),(-.5f,-.5f),(.5f,-.5f)
    };
    private static Batch Wall(float x,float z,int direction,float high,float low,bool lip=false,float slope=0)
    {
        var (dx,dz)=Directions[direction];float ax=x-dx*.5f,az=z-dz*.5f,bx=x+dx*.5f,bz=z+dz*.5f;
        float a=lip?high:high-TerrainCliffGeometry.LipDepth;
        float la=lip?high-TerrainCliffGeometry.LipDepth:low;
        var p0=Bend(ax,az,a);var p1=Bend(bx,bz,a+slope);var p2=Bend(bx,bz,la+slope);var p3=Bend(ax,az,la);
        var batch=new Batch();batch.Add(new Triangle(p0,p2,p1));batch.Add(new Triangle(p0,p3,p2));return batch;
    }
    private static Batch RawTwoSided(V a,V b,V c)
    {var batch=new Batch();batch.Add(new Triangle(a,b,c));batch.Add(new Triangle(a,c,b));return batch;}
    private static Batch Template(int orientation,int part,float x,float z,float height)
    {
        var g=TerrainCliffGeometry.For(orientation);var batch=new Batch();
        V Point(int i)=>Bend(x+g.Positions[i*3],z+g.Positions[i*3+2],height+g.Positions[i*3+1]);
        for(int t=0;t<g.Triangles;t++)if(g.Parts[t]==part)
            batch.Add(new Triangle(Point(g.Indices[t*3]),Point(g.Indices[t*3+2]),Point(g.Indices[t*3+1])));
        return batch;
    }
    private static (Batch Soil,Batch Lip) River()
    {
        // Match RiverCell's sloped edge and opposite winding Join triangles,
        // including actual RiverBankGeometry.Lip interpolation.
        var a=new RiverBankPoint(-.5f,0,2);var b=new RiverBankPoint(.5f,0,4);
        var c=new RiverBankPoint(.5f,RiverBankGeometry.Width,0);var d=new RiverBankPoint(-.5f,RiverBankGeometry.Width,0);
        V Point(RiverBankPoint p)=>Bend(p.X,p.Z,p.Height);
        var la=RiverBankGeometry.Lip(a,d);var lb=RiverBankGeometry.Lip(b,c);
        var soil=new Batch();var lip=new Batch();
        lip.Add(new Triangle(Point(a),Point(b),Point(lb)));lip.Add(new Triangle(Point(a),Point(lb),Point(la)));
        soil.Add(new Triangle(Point(la),Point(lb),Point(c)));soil.Add(new Triangle(Point(la),Point(c),Point(d)));
        var join=RawTwoSided(Point(a),Point(new RiverBankPoint(a.X,a.Z,4)),Point(d));
        soil.Add(join);return(soil,lip);
    }
    private static void DirectedChecks()
    {
        Check(CliffLipSplit.SameShadowPage(1,2,7,6),"same shadow page must permit the ordered split");
        Check(!CliffLipSplit.SameShadowPage(1,2,8.5f,6),"across-side shadow page must retain mixed geometry");
        Check(!CliffLipSplit.SameShadowPage(1,2,7,8.5f),"across-row shadow page must retain mixed geometry");
        Check(!CliffLipSplit.SameShadowPage(8,2,9,6),"shadow page seam must retain mixed geometry");
        Check(CliffLipSplit.SameShadowPage(-7,-6,-2,-1),"negative same-page coordinates");
        Check(!CliffLipSplit.SameShadowPage(float.NaN,2,7,6),"unknown shadow anchor must retain mixed geometry");
        var cam=new Camera(0,0,0,false);RenderView.SetWidescreen(false);
        var back=Wall(0,0,0,2,0);var front=Wall(0,0,2,2,0);
        // Explicit winding fixture: p0,p2,p1 points toward -Z, while the
        // camera is on +Z. Reversing the wall makes it face the camera.
        Check(Facing(back.Triangles[0],cam)<0&&Facing(front.Triangles[0],cam)>0,"GX winding fixture");
        Check(Compare(back,cam,"north-facing wall")==CliffCullResult.Facing,"back-facing soil retained");
        Check(Compare(front,cam,"south-facing wall")==CliffCullResult.Visible,"front-facing soil culled");
        Check(Compare(Wall(0,0,0,2,0,true),cam,"north-facing lip")==CliffCullResult.Facing,"back-facing lip retained");
        Check(Compare(Wall(0,0,2,2,0,true),cam,"south-facing lip")==CliffCullResult.Visible,"front-facing lip culled");
        var mixed=new Batch();mixed.Add(back);mixed.Add(front);
        Check(Compare(mixed,cam,"mixed opposite walls")==CliffCullResult.Visible,"mixed directions must retain the batch");

        // Offside AABB, aspect-specific clipping, exact near intersection,
        // far clipping, and in-view grazing/degenerate fallback.
        Batch CameraTriangle(double x,double depth)=>RawTwoSided(cam.CameraPoint(x-.05,-.05,depth),cam.CameraPoint(x+.05,-.05,depth),cam.CameraPoint(x,.05,depth));
        Check(Compare(CameraTriangle(0,9),cam,"visible parent proxy")==CliffCullResult.Visible,"parent proxy must remain visible");
        Check(Compare(CameraTriangle(100,9),cam,"offside")==CliffCullResult.Bounds,"missed independent offscreen bounds");
        Check(Compare(CameraTriangle(0,CylinderWorld.Far+2),cam,"far")==CliffCullResult.Bounds,"missed far bounds");
        double wideOnly=10*cam.TanY*1.55;
        var aspectBatch=CameraTriangle(wideOnly,10);
        Check(Compare(aspectBatch,cam,"4:3 right edge")==CliffCullResult.Bounds,"4:3 bounds retain offscreen wall");
        Check(Compare(aspectBatch,cam with{Wide=true},"16:9 right edge")==CliffCullResult.Visible,"widescreen visible wall culled");
        var near=RawTwoSided(cam.CameraPoint(-.5,-.5,.04),cam.CameraPoint(.5,-.5,.25),cam.CameraPoint(0,.5,.25));
        Check(Compare(near,cam,"near plane intersection")==CliffCullResult.Visible,"near plane crossing culled");
        var nearBack=new Batch();nearBack.Add(near.Triangles.First(t=>Facing(t,cam)<-.1));
        Check(Compare(nearBack,cam,"near plane back-facing intersection")==CliffCullResult.Visible,"near-plane crossing must bypass facing rejection");
        // Even when all original vertices miss the viewport, an interior
        // intersection must retain a large triangle.
        var crossing=RawTwoSided(cam.CameraPoint(-20,-20,10),cam.CameraPoint(20,-20,10),cam.CameraPoint(0,20,10));
        Check(Compare(crossing,cam,"viewport crossing")==CliffCullResult.Visible,"viewport-crossing triangle culled");
        var grazing=new Batch();grazing.Add(new Triangle(Bend(0,-.5f,1),Bend(0,.5f,1),Bend(0,.5f,0)));
        Check(Compare(grazing,cam,"exact grazing")==CliffCullResult.Visible,"edge-on triangle culled");
        var degenerate=new Batch();V origin=Bend(0,0,1);
        degenerate.Add(new Triangle(origin,origin,origin));degenerate.Add(back);
        Check(Compare(degenerate,cam,"degenerate triangle")==CliffCullResult.Visible,"unknown plane used to reject batch");
        var invalid=new Batch();invalid.Add(back);invalid.Add(new Triangle(new V(float.NaN,0,0),origin,origin));
        Check(invalid.Metadata.Cull(cam.View)==CliffCullResult.Visible,"invalid geometry must fall back");
        Check(default(CliffBatchBounds).Cull(cam.View)==CliffCullResult.Visible,"empty metadata must fall back");
        var recycled=back.Metadata;recycled=default;
        foreach(var t in front.Triangles)recycled.Add((float)t.A.X,(float)t.A.Y,(float)t.A.Z,(float)t.B.X,(float)t.B.Y,(float)t.B.Z,(float)t.C.X,(float)t.C.Y,(float)t.C.Z);
        Check(recycled.Cull(cam.View)==CliffCullResult.Visible,"reset metadata retained previous back-facing plane");
        Check(back.Metadata.Cull(default)==CliffCullResult.Visible,"disabled/unsupported camera must fall back");
        Check(back.Metadata.Cull(new CliffVisibility(float.NaN,0,0))==CliffCullResult.Visible,"nonfinite eye X must fall back");
        Check(back.Metadata.Cull(new CliffVisibility(0,float.PositiveInfinity,0))==CliffCullResult.Visible,"nonfinite focus Z must fall back");
        Check(back.Metadata.Cull(new CliffVisibility(0,0,float.NaN))==CliffCullResult.Visible,"nonfinite camera height must fall back");

        // A 4m raised camera sees higher geometry; the metadata must not use
        // RenderView.Box's 1m terrain-page convenience height.
        var raisedCam=cam with{Height=4};
        var raised=RawTwoSided(raisedCam.CameraPoint(0,3.8,9),raisedCam.CameraPoint(.4,3.8,9),raisedCam.CameraPoint(0,4,9));
        Check(Compare(raised,raisedCam,"raised camera")==CliffCullResult.Visible,"raised camera's visible geometry lost");
        var river=River();
        Check(Compare(river.Soil,cam,"river join opposite winding")==CliffCullResult.Visible,"river join must retain opposing winding");
        Compare(river.Lip,cam,"sloped river lip");
    }
    private static void Sweeps()
    {
        const int seed=268;var random=new Random(seed);int tested=0,bounds=0,facing=0,visible=0;
        float Next(float lo,float hi)=>lo+(hi-lo)*(float)random.NextDouble();
        void Test(Batch batch,Camera camera,string label){
            tested++;switch(Compare(batch,camera,label)){
                case CliffCullResult.Bounds:bounds++;break;
                case CliffCullResult.Facing:facing++;break;
                default:visible++;break;
            }
        }
        // Explicitly cover all cardinal/diagonal orientations, both terrace
        // tiers, fractional interpolation, ramps/slopes, varied cylinder ages.
        // Include large absolute Z but camera positions near the logical page.
        foreach(bool wide in new[]{false,true})
        foreach(float z in new[]{-84.25f,0.125f,64.75f,127.5f,223.75f})
        foreach(float high in new[]{2f,4f})
        for(int d=0;d<8;d++){
            var soil=Wall(.25f,z,d,high,high-2,false,.3f);
            var lip=Wall(.25f,z,d,high,high-2,true,.3f);
            for(int i=0;i<12;i++){
                var camera=new Camera(Next(-16,16),z+Next(-24,30),Next(0,4),wide);
                Test(soil,camera,"curved soil "+d);Test(lip,camera,"curved lip "+d);
            }
            // Source authored templates, with exactly the reversed index
            // order used by the GameCube mesh path.
            var cameraAt=new Camera(-.125f,z+.75f,high-1,wide);
            Test(Template(d,TerrainCliffGeometry.Soil,-1,z,high-2),cameraAt,"template soil "+d);
            Test(Template(d,TerrainCliffGeometry.Lip,-1,z,high-2),cameraAt,"template lip "+d);
        }
        // Random mixed, single-direction, clipped, and disjoint batches. A
        // conservative error may retain geometry but must never lose a face.
        for(int i=0;i<600;i++){
            float z=Next(0,250),x=Next(-16,16),high=i%2==0?2:4;int d=random.Next(8);bool lip=i%3==0;
            var batch=new Batch();
            for(int j=0;j<1+i%9;j++)batch.Add(Wall(x+Next(-3,3),z+Next(-3,3),i%2==0?d:random.Next(8),high,high-2,lip,Next(-.5f,.5f)));
            var camera=new Camera(x+Next(-30,30),z+Next(-25,30),Next(0,4),i%2==0);
            Test(batch,camera,"seed "+seed+" sample "+i);
        }
        Check(bounds>0&&facing>0&&visible>0,"sweep exercised all decision paths");
        Console.WriteLine($"cliff culling oracle: {tested} batches; visible {visible}, bounds {bounds}, facing {facing}; zero false rejection");
    }

    private sealed class Counts
    {
        public int PotentialTriangles,PotentialDraws,BoundsTriangles,BoundsBatches,FacingTriangles,FacingBatches;
        public int SubmittedTriangles=>PotentialTriangles-BoundsTriangles-FacingTriangles;
        public int SubmittedDraws=>PotentialDraws-BoundsBatches-FacingBatches;
        public void Add(Batch batch,Camera camera)
        {
            if(batch.Triangles.Count==0)return;
            PotentialDraws++;PotentialTriangles+=batch.Triangles.Count;
            switch(Compare(batch,camera,"evidence fixture")){
                case CliffCullResult.Bounds:BoundsTriangles+=batch.Triangles.Count;BoundsBatches++;break;
                case CliffCullResult.Facing:FacingTriangles+=batch.Triangles.Count;FacingBatches++;break;
            }
        }
        public override string ToString()=>$"{SubmittedTriangles}/{PotentialTriangles} triangles, {SubmittedDraws}/{PotentialDraws} draws; bounds {BoundsTriangles} triangles/{BoundsBatches} batches, facing {FacingTriangles} triangles/{FacingBatches} batches";
    }
    private static void Evidence(bool mixed)
    {
        // Fixed synthetic pre-admitted 8x8m pages and matched camera route.
        // Models wall/lip submissions only; no parent culling, cap draws,
        // material bindings, upload cost, emulator/hardware timing or claims.
        var pages=new List<(Batch Combined,Batch[] Groups)>();
        for(int pz=-1;pz<=1;pz++)for(int px=-1;px<=1;px++)
        foreach(bool lip in new[]{false,true}){
            var combined=new Batch();var groups=new Batch[8];for(int d=0;d<groups.Length;d++)groups[d]=new Batch();
            for(int i=0;i<24;i++){
                int direction=mixed?i%8:(px+pz+8)%8;
                var wall=Wall(px*8+1+i%6,pz*8+64+1+i/6*1.5f,direction,2,0,lip);
                combined.Add(wall);groups[direction].Add(wall);
            }
            pages.Add((combined,groups));
        }
        var whole=new Counts();var split=new Counts();
        foreach(bool wide in new[]{false,true})
        foreach(float height in new[]{0f,2f,4f})
        for(int step=0;step<12;step++){
            var camera=new Camera(-4+step*.75f,62+step*.5f,height,wide);
            foreach(var page in pages){
                whole.Add(page.Combined,camera);
                foreach(var group in page.Groups)split.Add(group,camera);
            }
        }
        Check(whole.PotentialTriangles==split.PotentialTriangles,"direction prototype changed fixture geometry");
        Check(whole.SubmittedDraws<=whole.PotentialDraws,"whole-batch path added a draw");
        Check(whole.SubmittedTriangles<=whole.PotentialTriangles,"whole-batch path added triangles");
        // A direction group's plane/AABB intervals can be tighter and reject
        // more; this is only a counterfactual, not a production split.
        double saved=whole.SubmittedTriangles==0?0:100d*(whole.SubmittedTriangles-split.SubmittedTriangles)/whole.SubmittedTriangles;
        Console.WriteLine(FormattableString.Invariant($"cliff synthetic {(mixed?"mixed":"single-direction")} pre-admitted pages; whole: {whole}; hypothetical groups: {split}; additional triangle reduction {saved:F1}%, draw delta {split.SubmittedDraws-whole.SubmittedDraws:+0;-0;0}"));
        Console.WriteLine("cliff synthetic comparison is not the 20% matched-capture gate or a hardware performance result");
    }
    public static void Run()
    {
        bool wasWide=RenderView.AspectRatio>1.5f;
        try{SettingsChecks();DirectedChecks();Sweeps();Evidence(false);Evidence(true);}
        finally{RenderView.SetWidescreen(wasWide);}
    }
}
