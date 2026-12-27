using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Buffers.Binary;
using AnimalTown;
using SkiaSharp;

internal static class BuildingAssets
{
    private static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true};
    // Sources keep standard glTF CCW faces and outward normals. The game's GX
    // camera/submission convention requires clockwise faces; convert only the
    // newly imported package, preserving author pivots, normals and source art.
    internal static void Native(string path)=>NativeModelWinding.ConvertFile(path);
    internal static void GenerateShop(string root)
    {
        string exterior=Path.Combine(root,"assets/models/buildings/town_shop"),interior=Path.Combine(root,"assets/models/interiors/town_shop"),textures=Path.Combine(root,"assets/textures/buildings/town_shop");
        Directory.CreateDirectory(exterior);Directory.CreateDirectory(interior);Directory.CreateDirectory(textures);
        using var atlas=new SKBitmap(128,128);
        SKColor[] palette={new(233,215,170),new(52,124,107),new(130,82,49),new(104,111,106),new(250,218,128),new(190,151,103),new(155,199,193),new(246,236,204),new(66,72,58),new(178,77,52),new(213,163,88),new(224,211,166),new(255,247,222),new(102,144,86),new(66,109,117),new(160,110,81)};
        for(int y=0;y<128;y++)for(int x=0;x<128;x++){var c=palette[y/32*4+x/32];atlas.SetPixel(x,y,c);}
        byte[] png;using(var image=SKImage.FromBitmap(atlas))using(var encoded=image.Encode(SKEncodedImageFormat.Png,100))png=encoded.ToArray();
        File.WriteAllBytes(Path.Combine(textures,"shop-atlas.png"),png);
        var body=new MeshData();
        body.Box(0,0,0,3,2.35f,.12f,0);body.Box(0,0,0,.12f,2.35f,3,0);body.Box(2.88f,0,0,.12f,2.35f,3,0);
        body.Box(0,0,2.88f,.95f,2.35f,.12f,0);body.Box(2.05f,0,2.88f,.95f,2.35f,.12f,0);body.Box(.95f,2.15f,2.88f,1.1f,.2f,.12f,0);
        body.Box(-.05f,-.08f,-.05f,3.1f,.1f,3.1f,3);body.Box(1,.01f,3.12f,1,.03f,.7f,9);
        // A striped canopy, large shop windows and an acorn plaque distinguish it from homes.
        for(int i=0;i<6;i++){body.Box(-.12f+i*.54f,2.2f,2.8f,.54f,.12f,.48f,(i&1)==0?1:7);body.Box(-.12f+i*.54f,2.06f,3.2f,.54f,.14f,.06f,(i&1)==0?1:7);}
        body.Box(.12f,.55f,3.01f,.7f,1.2f,.04f,2);body.Box(.18f,.62f,3.055f,.58f,1.05f,.01f,6);
        body.Box(2.18f,.55f,3.01f,.7f,1.2f,.04f,2);body.Box(2.24f,.62f,3.055f,.58f,1.05f,.01f,6);
        body.Box(.92f,2.42f,2.92f,1.16f,.52f,.12f,2);body.Box(1,2.47f,3.05f,1,.42f,.02f,7);
        body.Box(1.36f,2.5f,3.08f,.28f,.21f,.02f,10);body.Box(1.32f,2.71f,3.08f,.36f,.08f,.02f,2);
        body.Quad(new(-.17f,2.4f,-.17f),new(-.17f,2.4f,3.17f),new(1.5f,3.2f,3.17f),new(1.5f,3.2f,-.17f),1);
        body.Quad(new(1.5f,3.2f,-.17f),new(1.5f,3.2f,3.17f),new(3.17f,2.4f,3.17f),new(3.17f,2.4f,-.17f),1);
        body.Triangle(new(0,2.4f,0),new(1.5f,3.2f,0),new(3,2.4f,0),0);body.Triangle(new(3,2.4f,3),new(1.5f,3.2f,3),new(0,2.4f,3),0);
        Write(Path.Combine(exterior,"exterior.glb"),body,png);
        var door=new MeshData();door.Box(0,0,0,1.1f,2.15f,.08f,1);door.Box(.12f,.72f,.085f,.86f,1.26f,.01f,6);door.Box(.92f,.85f,.1f,.07f,.1f,.04f,4);
        Write(Path.Combine(exterior,"door.glb"),door,png);Write(Path.Combine(interior,"door.glb"),door,png);
        var floor=new MeshData();floor.Box(0,-.08f,0,4,.08f,4,5);floor.Box(1.55f,.003f,3.3f,.9f,.01f,.65f,1);
        // Interior source frame is 4m; the shared renderer scales X/Z to 8m.
        // One shared island replaces twelve separate pedestals. Tiered wall
        // stands use the existing native box batch, so smaller shops have no
        // invisible colliders or unused stands baked into their floor model.
        ShopKit.Island(out float ix,out float iz,out float iw,out float id,out float ih);
        floor.Box(ix/2,0,iz/2,iw/2,ih-.05f,id/2,2);
        floor.Box(ix/2,ih-.05f,iz/2,iw/2,.05f,id/2,7);
        ShopKit.Bounds(ShopKit.Cabinet,out float cx,out float cz,out float cw,out float cd,out float ch);
        floor.Box(cx/2,0,cz/2,cw/2,ch,.06f,1);
        for(int i=0;i<4;i++)floor.Box(cx/2,i*.48f,cz/2,cw/2,.06f,cd/2,2);
        // Coloured stock boxes make the unlimited catalogue cabinet visible without extra textures.
        for(int i=0;i<6;i++)floor.Box(cx/2+.05f+(i%3)*.22f,.12f+(i/3)*.48f,cz/2+.07f,.15f,.25f,.18f,i%2==0?13:10);
        ShopKit.Bounds(ShopKit.Counter,out cx,out cz,out cw,out cd,out ch);
        // Keep the alcove wide enough for Hearth to turn at either end.
        const float recess=.26f,lip=.012f,top=.04f;
        float left=(ShopKit.CounterCenter-ShopKit.StaffWidth/2)/2,right=left+ShopKit.StaffWidth/2;
        floor.Quad(new(left,0,-recess),new(left,0,0),new(right,0,0),new(right,0,-recess),5);
        floor.Box(cx/2,0,cz/2,cw/2,ch,cd/2,2);
        floor.Box(cx/2-lip,ch,cz/2-.02f,cw/2+2*lip,top,cd/2+.04f,7);
        float till=(cx+cw)/2-.198f;
        floor.Box(till,ch+top,cz/2,.138f,.147f,cd/2,1);
        floor.Box(till+lip,ch+top+.147f,cz/2,.114f,.033f,.13f,8);
        Write(Path.Combine(interior,"floor.glb"),floor,png);
        for(int wall=0;wall<4;wall++){
            var mesh=new MeshData();
            if(wall==0){
                mesh.Box(0,0,-.12f,left,2.8f,.12f,7);
                mesh.Box(right,0,-.12f,4-right,2.8f,.12f,7);
                mesh.Box(left,0,-recess-.03f,right-left,2.8f,.03f,7);
                mesh.Quad(new(left,0,-recess),new(left,2.8f,-recess),new(left,2.8f,-.12f),new(left,0,-.12f),7);
                mesh.Quad(new(right,0,-recess),new(right,0,-.12f),new(right,2.8f,-.12f),new(right,2.8f,-recess),7);
                mesh.Box(0,1.95f,.005f,4,.22f,.04f,1);
            }
            if(wall==1)mesh.Box(4,0,0,.12f,2.8f,4,7);if(wall==3)mesh.Box(-.12f,0,0,.12f,2.8f,4,7);
            if(wall==2){mesh.Box(0,0,4,1.45f,2.8f,.12f,7);mesh.Box(2.55f,0,4,1.45f,2.8f,.12f,7);mesh.Box(1.45f,2.15f,4,1.1f,.65f,.12f,7);}
            Write(Path.Combine(interior,new[]{"north","east","south","west"}[wall]+".glb"),mesh,png);
        }
        File.WriteAllText(Path.Combine(root,"assets/definitions/buildings/town_shop.json"),JsonSerializer.Serialize(new{version=1,type=1,id="town_shop",prefix="shop",interior="town_shop",footprint=new[]{3,3},hinge=new[]{.95,0,3.02},approach=new[]{1.5,0,3.5},exterior="assets/models/buildings/town_shop/exterior.glb",door="assets/models/buildings/town_shop/door.glb"},JsonOptions));
        var fixtures=Enumerable.Range(0,ShopKit.CollisionCount).Select(i=>{ShopKit.CollisionBounds(i,out float x,out float z,out float w,out float d,out float h);return new{x,z,width=w,depth=d,height=h,kind=0};}).ToArray();
        File.WriteAllText(Path.Combine(root,"assets/definitions/interiors/town_shop.json"),JsonSerializer.Serialize(new{version=1,id="town_shop",size=8,units="metres",up="+Y",walls=new[]{"north","east","south","west"},door=new{center=new[]{4,0,8},arrival=new[]{4,0,7.35}},camera=new{pitch="fixed",quarterTurns=true,heightScale=.7,heightOffset=2.8,backScale=.9,backOffset=1.2},activities=new[]{new[]{4.0,6.8}},fixtures,floor="assets/models/interiors/town_shop/floor.glb",north="assets/models/interiors/town_shop/north.glb",east="assets/models/interiors/town_shop/east.glb",south="assets/models/interiors/town_shop/south.glb",west="assets/models/interiors/town_shop/west.glb"},JsonOptions));
        Cook(root);
    }
    internal static void Generate(string root)
    {
        string exterior=Path.Combine(root,"assets/models/buildings/cottage_small"),interior=Path.Combine(root,"assets/models/interiors/cottage_small"),textures=Path.Combine(root,"assets/textures/buildings/cottage_small");
        Directory.CreateDirectory(exterior);Directory.CreateDirectory(interior);Directory.CreateDirectory(textures);
        using var atlas=new SKBitmap(128,128);SKColor[] palette={new(223,194,142),new(66,125,118),new(133,80,48),new(102,110,111),new(251,213,119),new(183,139,91),new(137,164,157),new(244,224,183),new(89,66,52),new(211,138,102),new(100,146,157),new(194,170,133),new(239,232,211),new(111,139,89),new(80,104,114),new(174,103,78)};
        for(int y=0;y<128;y++)for(int x=0;x<128;x++){var c=palette[y/32*4+x/32];int noise=((x*17+y*31)%7)-3;atlas.SetPixel(x,y,new SKColor((byte)Math.Clamp(c.Red+noise,0,255),(byte)Math.Clamp(c.Green+noise,0,255),(byte)Math.Clamp(c.Blue+noise,0,255)));}
        byte[] png;using(var encoded=SKImage.FromBitmap(atlas).Encode(SKEncodedImageFormat.Png,100))png=encoded.ToArray();File.WriteAllBytes(Path.Combine(textures,"cottage-atlas.png"),png);
        var body=new MeshData();body.Box(0,0,0,3,2.5f,.15f,0);body.Box(0,0,0,.15f,2.5f,3,0);body.Box(2.85f,0,0,.15f,2.5f,3,0);body.Box(0,0,2.85f,.95f,2.5f,.15f,0);body.Box(2.05f,0,2.85f,.95f,2.5f,.15f,0);body.Box(.95f,2.15f,2.85f,1.1f,.35f,.15f,0);
        body.Box(1,.012f,3.12f,1,.025f,.72f,9);
        body.Box(-.05f,-.1f,-.05f,3.1f,.15f,3.1f,3);body.Box(.87f,0,3.01f,.08f,2.24f,.1f,2);body.Box(2.05f,0,3.01f,.08f,2.24f,.1f,2);body.Box(.87f,2.15f,3.01f,1.26f,.09f,.1f,2);
        body.Box(.2f,.9f,3.01f,.55f,.8f,.06f,8);body.Box(.26f,.96f,3.075f,.43f,.68f,.01f,4);body.Box(2.25f,.9f,3.01f,.55f,.8f,.06f,8);body.Box(2.31f,.96f,3.075f,.43f,.68f,.01f,4);
        body.Quad(new(-.18f,2.5f,-.18f),new(-.18f,2.5f,3.18f),new(1.5f,3.55f,3.18f),new(1.5f,3.55f,-.18f),1);
        body.Quad(new(1.5f,3.55f,-.18f),new(1.5f,3.55f,3.18f),new(3.18f,2.5f,3.18f),new(3.18f,2.5f,-.18f),1);
        body.Triangle(new(0,2.5f,0),new(1.5f,3.55f,0),new(3,2.5f,0),0);body.Triangle(new(3,2.5f,3),new(1.5f,3.55f,3),new(0,2.5f,3),0);Write(Path.Combine(exterior,"exterior.glb"),body,png);
        var door=new MeshData();door.Box(0,0,0,1.1f,2.15f,.09f,2);door.Box(.12f,1.05f,.095f,.86f,.85f,.015f,4);door.Box(.91f,.88f,.1f,.08f,.08f,.06f,4);Write(Path.Combine(exterior,"door.glb"),door,png);Write(Path.Combine(interior,"door.glb"),door,png);
        var floor=new MeshData();floor.Box(0,-.08f,0,4,.08f,4,5);floor.Box(1.35f,.005f,2.85f,1.3f,.015f,1.1f,9);Write(Path.Combine(interior,"floor.glb"),floor,png);
        for(int wall=0;wall<4;wall++){
            var mesh=new MeshData();if(wall==0)mesh.Box(0,0,-.12f,4,2.8f,.12f,7);if(wall==1)mesh.Box(4,0,0,.12f,2.8f,4,7);if(wall==3)mesh.Box(-.12f,0,0,.12f,2.8f,4,7);
            if(wall==2){mesh.Box(0,0,4,1.45f,2.8f,.12f,7);mesh.Box(2.55f,0,4,1.45f,2.8f,.12f,7);mesh.Box(1.45f,2.15f,4,1.1f,.65f,.12f,7);}
            if(wall==0){mesh.Box(0,0,.005f,4,.12f,.04f,2);mesh.Box(1.35f,1.1f,.01f,1.3f,.95f,.04f,2);mesh.Box(1.43f,1.18f,.055f,1.14f,.79f,.015f,6);}
            Write(Path.Combine(interior,new[]{"north","east","south","west"}[wall]+".glb"),mesh,png);
        }
        string definitions=Path.Combine(root,"assets/definitions/buildings");Directory.CreateDirectory(definitions);
        File.WriteAllText(Path.Combine(definitions,"cottage_small.json"),JsonSerializer.Serialize(new{version=1,type=0,id="cottage_small",prefix="cottage",interior="cottage_small",footprint=new[]{3,3},hinge=new[]{.95,0,3.02},approach=new[]{1.5,0,3.5},exterior="assets/models/buildings/cottage_small/exterior.glb",door="assets/models/buildings/cottage_small/door.glb"},JsonOptions));
        definitions=Path.Combine(root,"assets/definitions/interiors");Directory.CreateDirectory(definitions);
        File.WriteAllText(Path.Combine(definitions,"cottage_small.json"),JsonSerializer.Serialize(new{version=1,id="cottage_small",size=4,units="metres",up="+Y",walls=new[]{"north","east","south","west"},door=new{center=new[]{2,0,4},arrival=new[]{2,0,3.35}},camera=new{pitch="fixed",quarterTurns=true,heightScale=.7,heightOffset=2.8,backScale=.9,backOffset=1.2},activities=new[]{new[]{3.0,2.0},new[]{1.8,2.2}},fixtures=new[]{new{x=.25,z=.35,width=1.15,depth=1.6,height=.5,kind=1},new{x=2.65,z=.35,width=1.0,depth=.7,height=.8,kind=2}},floor="assets/models/interiors/cottage_small/floor.glb",north="assets/models/interiors/cottage_small/north.glb",east="assets/models/interiors/cottage_small/east.glb",south="assets/models/interiors/cottage_small/south.glb",west="assets/models/interiors/cottage_small/west.glb"},JsonOptions));
        Cook(root);
    }
    internal static void Cook(string root)
    {
        string folder=Path.Combine(root,"assets/definitions/buildings");var files=Directory.GetFiles(folder,"*.json").OrderBy(p=>{using var d=JsonDocument.Parse(File.ReadAllBytes(p));return d.RootElement.GetProperty("type").GetInt32();}).ToArray();
        if(files.Length<1||files.Length>BuildingCatalog.MaximumDefinitions)throw new InvalidDataException("Building definition budget");
        var imports=new Dictionary<string,string>(StringComparer.Ordinal);var ids=new HashSet<string>();using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write(0x424c4447);writer.Write(2);writer.Write(files.Length);
        foreach(string file in files){using var building=JsonDocument.Parse(File.ReadAllBytes(file));var b=building.RootElement;if(b.GetProperty("type").GetInt32()!=ids.Count)throw new InvalidDataException("Building type IDs must be contiguous and stable");string id=b.GetProperty("id").GetString()!,prefix=b.GetProperty("prefix").GetString()!;ValidateName(id);ValidateName(prefix);if(!ids.Add(id)||b.GetProperty("version").GetInt32()!=1)throw new InvalidDataException("Invalid building ID/version");
            string interiorId=b.GetProperty("interior").GetString()!;ValidateName(interiorId);using var interior=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"assets/definitions/interiors",interiorId+".json")));var r=interior.RootElement;int size=r.GetProperty("size").GetInt32();if(size<4||size>16||r.GetProperty("version").GetInt32()!=1)throw new InvalidDataException("Interior grid budget/version");
            if(b.GetProperty("footprint")[0].GetInt32()!=3||b.GetProperty("footprint")[1].GetInt32()!=3)throw new InvalidDataException("Exterior must fit the reserved 3m house footprint");
            Text(id);writer.Write(size);
            foreach(var socket in new[]{b.GetProperty("hinge")[0],b.GetProperty("hinge")[2],b.GetProperty("approach")[0],b.GetProperty("approach")[2]})writer.Write((int)(socket.GetSingle()*1024));
            float inset=size-r.GetProperty("door").GetProperty("arrival")[2].GetSingle();writer.Write((int)(inset*1024));
            var camera=r.GetProperty("camera");foreach(string field in new[]{"heightScale","heightOffset","backScale","backOffset"})writer.Write((int)(camera.GetProperty(field).GetSingle()*1024));
            var activities=r.GetProperty("activities");writer.Write(activities.GetArrayLength());foreach(var activity in activities.EnumerateArray()){writer.Write((int)(activity[0].GetSingle()*1024));writer.Write((int)(activity[1].GetSingle()*1024));}
            var fixtures=r.GetProperty("fixtures");if(fixtures.GetArrayLength()>BuildingCatalog.MaximumFixtures)throw new InvalidDataException("Interior fixture budget");writer.Write(fixtures.GetArrayLength());
            foreach(var fixture in fixtures.EnumerateArray()){
                float x=fixture.GetProperty("x").GetSingle(),z=fixture.GetProperty("z").GetSingle(),w=fixture.GetProperty("width").GetSingle(),d=fixture.GetProperty("depth").GetSingle(),h=fixture.GetProperty("height").GetSingle();int kind=fixture.GetProperty("kind").GetInt32();
                if(!float.IsFinite(x+z+w+d+h)||x<0||z<0||w<=0||d<=0||h<=0||h>3||x+w>size||z+d>size||kind<0||kind>2||BuildingWorld.DoorClearance(size,x,z,w,d))throw new InvalidDataException("Invalid fixture or blocked exit");
                foreach(float f in new[]{x,z,w,d,h,(float)kind})writer.Write((int)(f*1024));
            }
            foreach(string part in new[]{"exterior","door","floor","north","east","south","west"}){
                string source=(part=="exterior"||part=="door"?b:r).GetProperty(part).GetString()!;string full=Path.GetFullPath(Path.Combine(root,source));if(!full.StartsWith(Path.GetFullPath(Path.Combine(root,"assets/models"))+Path.DirectorySeparatorChar,StringComparison.Ordinal)||!full.EndsWith(".glb",StringComparison.Ordinal))throw new InvalidDataException("Building source escapes assets/models");
                Audit(full,part);string alias=prefix+"-"+part;
                string derived="out/derived-buildings/"+alias+".glb";
                IndexStatic(full,Path.Combine(root,derived),bakeVertexColors:true);
                if(!imports.TryAdd(alias,derived))throw new InvalidDataException("Duplicate building runtime model");Text(alias);
            }
            // Derived output only: preserve supplied source art and the seven-name
            // catalog/save schema. The closed form is an optional eighth runtime part.
            string closed="out/derived-buildings/"+prefix+"-exterior-closed.glb";
            if(b.GetProperty("type").GetInt32()==BuildingCatalog.StarterTentType){
                // No hinged exterior door. Both exterior variants use the open tent.
                IndexStatic(Path.Combine(root,b.GetProperty("exterior").GetString()!),Path.Combine(root,closed));
                imports.Add(prefix+"-exterior-closed",closed);
                continue;
            }
            MergeClosed(Path.Combine(root,b.GetProperty("exterior").GetString()!),Path.Combine(root,b.GetProperty("door").GetString()!),Path.Combine(root,closed),b.GetProperty("hinge")[0].GetSingle(),b.GetProperty("hinge")[2].GetSingle());
            IndexStatic(Path.Combine(root,closed),Path.Combine(root,closed));
            imports.Add(prefix+"-exterior-closed",closed);
        }
        Directory.CreateDirectory(Path.Combine(root,"out/disc"));byte[] bytes=stream.ToArray();BuildingCatalog.Configure(bytes);
        if(BuildingCatalog.Count>1&&BuildingCatalog.Get(1).Id=="town_shop"){
            var actual=BuildingCatalog.Get(1);var expected=ShopKit.Fixtures();
            if(actual.InteriorSize!=8||actual.Fixtures.Length!=expected.Length||actual.Fixtures.Where((f,i)=>Math.Abs(f-expected[i])>1f/1024).Any())throw new InvalidDataException("Shop fixtures must match shared model/collision/interaction layout");
        }
        File.Copy(Path.Combine(root,"assets/models/furniture/furniture.bin"),Path.Combine(root,"out/disc/furniture.bin"),true);
        foreach(string shopFile in new[]{"shop0.bin","shop1.bin","shop2.bin","shop3.bin","shops.rgb"})
            File.Copy(Path.Combine(root,"assets/models/interiors/shops",shopFile),Path.Combine(root,"out/disc",shopFile),true);
        File.WriteAllBytes(Path.Combine(root,"out/disc/buildings.bin"),bytes);File.WriteAllText(Path.Combine(root,"out/building-assets.json"),JsonSerializer.Serialize(imports,JsonOptions));Console.WriteLine($"Building catalog: {files.Length} definitions, {imports.Count} shared model parts, {bytes.Length} descriptor bytes");
        void Text(string value){ValidateName(value);byte[] data=Encoding.ASCII.GetBytes(value);writer.Write(data.Length);writer.Write(data);}
    }
    private static void CheckKobanDuty()
    {
        static void Require(bool ok,string reason){if(!ok)throw new InvalidDataException("Koban duty: "+reason);}
        var clock=new TownClock();
        int date=27<<23|7<<16|15<<11;
        clock.Update(date|5<<6|59);
        int before=clock.TownDay;
        clock.Update(date|6<<6);
        Require(clock.TownDay==before+1,"shift must change at 06:00");
        var s=new GameState(2204);
        s.Rollover(before,clock.CalendarMonth);
        var duty=new KobanDuty();
        duty.Tick(s,false,false);
        var officer=duty.Officer;
        string first=duty.Model;
        Require(first==KobanDuty.ModelForDay(before)&&first==KobanDuty.ModelForDay(before+2),"repeatable daily roster");
        s.Space=KobanSite.Room;s.X=1.45f;s.Z=2.95f;
        Require(duty.InReach(s)&&officer.PosZ<1.45f,"talk across the desk");
        s.X=4.65f;s.Z=1.65f;
        Require(!duty.InReach(s),"shelves alone cannot open lost property");
        s.X=1.45f;s.Z=2.95f;
        s.Rollover(before+1,clock.CalendarMonth);
        duty.Tick(s,true,false);
        Require(duty.Model==first&&duty.InReach(s),"keep the officer during an open transaction");
        duty.Tick(s,false,false);
        Require(duty.Model==(first==KobanDuty.Pug?KobanDuty.Lioness:KobanDuty.Pug),"change officer on closing");
        BuildingWorld.Entrance(s,KobanSite.Building,out float doorX,out float doorZ);
        bool outside=false,returned=false;
        for(int i=0;i<3500;i++){
            duty.Tick(s,false,false);
            Require(BuildingWorld.CanStand(s,officer.Space,officer.PosX,officer.PosZ),"patrol must follow clear floor");
            if(officer.Space==0){
                float dx=officer.PosX-doorX,dz=officer.PosZ-doorZ;
                Require(dx*dx+dz*dz<9&&!duty.InReach(s),"stay near the entrance and disable unattended desk");
                if(!outside&&dx>1){
                    outside=true;
                    s.Space=0;s.X=officer.PosX;s.Z=officer.PosZ+1.6f;
                    Require(duty.InReach(s),"outdoor collection");
                    float x=officer.PosX;
                    duty.Tick(s,true,false);
                    Require(!duty.Walking&&officer.PosX==x,"hold patrol while browsing");
                    Require(!duty.CanPass(s,s.X,s.Z,s.X,officer.PosZ),"player cannot walk through officer");
                    s.Space=KobanSite.Room;s.X=1.45f;s.Z=2.95f;
                }
            }else if(outside&&officer.PosZ<1&&officer.PosX<2&&!duty.Walking){
                returned=duty.InReach(s);break;
            }
        }
        Require(outside&&returned,"complete the outdoor patrol and return to the desk");
    }
    private static void CheckFurniture(string root)
    {
        using var bank=new BinaryReader(File.OpenRead(Path.Combine(root,"out/disc/furniture.bin")));
        if(bank.ReadUInt32()!=0x32465441)throw new InvalidDataException("Expected ATF2 furniture bank");
        int models=0,triangles=0;
        foreach(var item in Catalog.Items.Where(i=>(i.Flags&ItemFlags.Place)!=0)){
            int id=bank.ReadUInt16(),vertices=bank.ReadUInt16(),indices=bank.ReadUInt16();
            if(id!=item.Id||vertices is <3 or >2048||indices is <3 or >3600||indices%3!=0)
                throw new InvalidDataException("Missing or invalid furniture mesh for "+item.Name);
            int minY=int.MaxValue,maxY=int.MinValue;
            var points=new (int X,int Y,int Z)[vertices];
            for(int i=0;i<vertices;i++){
                int x=bank.ReadInt16(),y=bank.ReadInt16(),z=bank.ReadInt16();
                points[i]=(x,y,z);
                if(Math.Abs(x)>item.Width*500||Math.Abs(z)>item.Height*500)
                    throw new InvalidDataException(item.Name+" overhangs its footprint");
                minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);
                bank.ReadByte();bank.ReadByte();bank.ReadByte();
            }
            if(minY!=0||maxY<=0)throw new InvalidDataException(item.Name+" has an invalid floor anchor");
            if(id==Furniture.Table||id==Catalog.CampCrate){
                var state=new GameState(73);
                var support=state.Town.Placed[0];support.Room=1;support.Item=id;state.Town.PlacedCount=1;
                var lamp=new Placement{Room=1,Item=Furniture.Lamp};
                if(Math.Abs(Furniture.SupportHeight(state.Town,lamp)*1000-maxY)>.01f)
                    throw new InvalidDataException(item.Name+" does not match the tabletop height");
            }
            // GX culls backfaces even on double-sided materials. Check each
            // top from above, including the market stall's sloped canopy.
            bool visibleTop=false;
            for(int i=0;i<indices;i+=3){
                int ia=bank.ReadUInt16(),ib=bank.ReadUInt16(),ic=bank.ReadUInt16();
                if(ia>=vertices||ib>=vertices||ic>=vertices)
                    throw new InvalidDataException(item.Name+" has an out-of-range index");
                var a=points[ia];var b=points[ib];var c=points[ic];
                if(a.Y!=maxY&&b.Y!=maxY&&c.Y!=maxY)continue;
                int area=(b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X);
                if(area>0)visibleTop=true;
                else if(a.Y==maxY&&b.Y==maxY&&c.Y==maxY)
                    throw new InvalidDataException(item.Name+" has a reversed or degenerate top face");
            }
            if(!visibleTop)throw new InvalidDataException(item.Name+" has no visible top surface");
            models++;triangles+=indices/3;
        }
        if(bank.BaseStream.Position!=bank.BaseStream.Length)throw new InvalidDataException("Unmapped furniture meshes");
        Console.WriteLine($"Furniture: {models} catalogue meshes, {triangles} triangles. Footprints, floor anchors and surfaces passed.");
    }
    internal static void Check(string root)
    {
        Cook(root);
        CheckFurniture(root);
        CheckKobanDuty();
        string temp=Path.Combine(Path.GetTempPath(),"animaltown-building-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try{
            foreach(string folder in new[]{"assets/definitions/buildings","assets/definitions/interiors","assets/models/buildings","assets/models/interiors","assets/models/furniture"})
                foreach(string source in Directory.GetFiles(Path.Combine(root,folder),"*",SearchOption.AllDirectories)){string target=Path.Combine(temp,Path.GetRelativePath(root,source));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target);}
            string file=Path.Combine(temp,"assets/definitions/buildings/cottage_small.json"),inside=Path.Combine(temp,"assets/definitions/interiors/cottage_small.json");string original=File.ReadAllText(file),interior=File.ReadAllText(inside);
            void Reject(string label){bool failed=false;try{Cook(temp);}catch(Exception e)when(e is IOException||e is InvalidDataException||e is InvalidOperationException||e is KeyNotFoundException){failed=true;}if(!failed)throw new InvalidDataException(label+" accepted");File.WriteAllText(file,original);File.WriteAllText(inside,interior);}
            void Building(string key,object value){var node=System.Text.Json.Nodes.JsonNode.Parse(original)!;node[key]=JsonSerializer.SerializeToNode(value);File.WriteAllText(file,node.ToJsonString());}
            void Interior(string key,object value){var node=System.Text.Json.Nodes.JsonNode.Parse(interior)!;node[key]=JsonSerializer.SerializeToNode(value);File.WriteAllText(inside,node.ToJsonString());}
            Building("exterior","../outside.glb");Reject("source escape");Building("footprint",new[]{4,4});Reject("footprint mismatch");Building("hinge",new[]{20,0,3});Reject("door socket bounds");Building("type",2);Reject("type ID reorder");Interior("size",32);Reject("navigation grid overflow");Interior("activities",new[]{new[]{100,100}});Reject("activity bounds");Interior("fixtures",new[]{new{x=1.5,z=3,width=1,depth=.5,height=.5,kind=1}});Reject("blocked exit");
            string model=Path.Combine(temp,"assets/models/buildings/cottage_small/exterior.glb");byte[] modelBytes=File.ReadAllBytes(model);var oversized=new MeshData();for(int i=0;i<70;i++)oversized.Box(0,0,0,1,1,1,0);Write(model,oversized,File.ReadAllBytes(Path.Combine(root,"assets/textures/buildings/cottage_small/cottage-atlas.png")));Reject("triangle budget");File.WriteAllBytes(model,modelBytes);
            Cook(temp);
            var before=ReadMergePart(model,out var sourcePng,out _);var doorData=ReadMergePart(Path.Combine(temp,"assets/models/buildings/cottage_small/door.glb"),out _,out _);
            var combined=ReadMergePart(Path.Combine(temp,"out/derived-buildings/cottage-exterior-closed.glb"),out var mergedPng,out _,allowIndices:true);
            if(!sourcePng.AsSpan().SequenceEqual(mergedPng)||!combined.Normals.SequenceEqual(before.Normals.Concat(doorData.Normals))||!combined.Uvs.SequenceEqual(before.Uvs.Concat(doorData.Uvs))||!combined.Positions.Take(before.Positions.Count).SequenceEqual(before.Positions))throw new InvalidDataException("Merged building changed original attributes/atlas");
            for(int i=0;i<doorData.Positions.Count;i++){float expected=doorData.Positions[i]+(i%3==0?BuildingCatalog.Get(0).HingeX:i%3==2?BuildingCatalog.Get(0).HingeZ:0);if(combined.Positions[before.Positions.Count+i]!=expected)throw new InvalidDataException("Merged door lost its hinge pivot");}
            // Indexing must preserve seams and even signed zero, not just
            // positions or an approximate vertex comparison.
            var seams=new MeshData();for(int i=0;i<5;i++)seams.Triangle(Vector3.Zero,Vector3.UnitX,Vector3.UnitY,0);
            seams.Uvs[6*2]+=.125f;seams.Normals[9*3]=.25f;seams.Positions[12*3]=BitConverter.Int32BitsToSingle(int.MinValue);
            string seamSource=Path.Combine(temp,"seams.glb"),seamIndexed=Path.Combine(temp,"seams-indexed.glb");
            Write(seamSource,seams,sourcePng);IndexStatic(seamSource,seamIndexed);
            byte[] indexedBytes=File.ReadAllBytes(seamIndexed);using var indexedJson=JsonDocument.Parse(indexedBytes.AsMemory(20,BitConverter.ToInt32(indexedBytes,12)));
            if(indexedJson.RootElement.GetProperty("accessors")[0].GetProperty("count").GetInt32()!=6)throw new InvalidDataException("Static vertex indexing merged a seam or failed to share an exact vertex");
            Console.WriteLine("Building checks passed: source confinement, explicit IDs, collision frame, sockets, activity/fixture bounds, exit clearance, triangle budgets and bit-exact static indexing with UV/normal seams");
        }finally{Directory.Delete(temp,true);Cook(root);}
    }
    private static void MergeClosed(string exterior,string door,string output,float hingeX,float hingeZ)
    {
        // Match the 1/1024 m sockets written to buildings.bin and used by
        // the animated door, including the closed-to-opening handoff.
        hingeX=(int)(hingeX*1024)/1024f;hingeZ=(int)(hingeZ*1024)/1024f;
        var body=ReadMergePart(exterior,out byte[] atlas,out var template);
        var leaf=ReadMergePart(door,out byte[] doorAtlas,out var doorTemplate);
        foreach(string key in new[]{"materials","textures","samplers"})
            if(!System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(template.GetProperty(key).GetRawText()),System.Text.Json.Nodes.JsonNode.Parse(doorTemplate.GetProperty(key).GetRawText())))throw new InvalidDataException("Closed building material mismatch: "+key);
        if(!atlas.AsSpan().SequenceEqual(doorAtlas))throw new InvalidDataException("Closed building atlas mismatch");
        for(int i=0;i<leaf.Positions.Count;i+=3){leaf.Positions[i]+=hingeX;leaf.Positions[i+2]+=hingeZ;}
        body.Positions.AddRange(leaf.Positions);body.Normals.AddRange(leaf.Normals);body.Uvs.AddRange(leaf.Uvs);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);Write(output,body,atlas,template);Audit(output,"exterior");
    }
    // Narrow, validated cooker for this static kit. Unsupported source layouts
    // fail the build instead of silently dropping a node transform or material.
    private static MeshData ReadMergePart(string path,out byte[] png,out JsonElement template,bool allowIndices=false)
    {
        byte[] bytes=File.ReadAllBytes(path);using var doc=JsonDocument.Parse(bytes.AsMemory(20,BitConverter.ToInt32(bytes,12)));var root=doc.RootElement;template=root.Clone();
        if(root.GetProperty("meshes").GetArrayLength()!=1||root.GetProperty("nodes").GetArrayLength()!=1||root.GetProperty("materials").GetArrayLength()!=1||root.GetProperty("images").GetArrayLength()!=1)throw new InvalidDataException("Closed building requires one static mesh/material/atlas");
        var node=root.GetProperty("nodes")[0];foreach(var property in node.EnumerateObject())if(property.Name!="mesh"&&property.Name!="name")throw new InvalidDataException("Closed building node transform/extension is unsupported");
        var primitives=root.GetProperty("meshes")[0].GetProperty("primitives");if(primitives.GetArrayLength()!=1)throw new InvalidDataException("Closed building requires one primitive");var primitive=primitives[0];
        foreach(var property in primitive.EnumerateObject())if(property.Name!="attributes"&&property.Name!="material"&&property.Name!="mode"&&!(allowIndices&&property.Name=="indices"))throw new InvalidDataException("Closed building primitive extension/index layout is unsupported");
        if(primitive.GetProperty("material").GetInt32()!=0||primitive.GetProperty("mode").GetInt32()!=4)throw new InvalidDataException("Closed building requires triangles");
        int bin=28+BitConverter.ToInt32(bytes,12);var mesh=new MeshData();var attrs=primitive.GetProperty("attributes");
        foreach(var property in attrs.EnumerateObject())if(property.Name!="POSITION"&&property.Name!="NORMAL"&&property.Name!="TEXCOORD_0")throw new InvalidDataException("Closed building vertex attribute unsupported");
        Read("POSITION",3,mesh.Positions);Read("NORMAL",3,mesh.Normals);Read("TEXCOORD_0",2,mesh.Uvs);
        if(mesh.Positions.Count!=mesh.Normals.Count||mesh.Positions.Count/3*2!=mesh.Uvs.Count)throw new InvalidDataException("Closed building attribute counts");
        if(primitive.TryGetProperty("indices",out var index)){
            var accessor=root.GetProperty("accessors")[index.GetInt32()];var view=root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
            int count=accessor.GetProperty("count").GetInt32();
            if(accessor.GetProperty("componentType").GetInt32()!=5125||accessor.GetProperty("type").GetString()!="SCALAR"||accessor.TryGetProperty("sparse",out _)||accessor.TryGetProperty("byteOffset",out _)||view.GetProperty("buffer").GetInt32()!=0||view.TryGetProperty("byteStride",out _)||count<3||count%3!=0||(long)count*4!=view.GetProperty("byteLength").GetInt32())throw new InvalidDataException("Derived building index layout unsupported");
            int start=bin+view.GetProperty("byteOffset").GetInt32();var expanded=new MeshData();
            for(int i=0;i<count;i++){
                uint vertex=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(start+i*4,4));
                if(vertex>=mesh.Positions.Count/3)throw new InvalidDataException("Derived building index bounds");
                for(int axis=0;axis<3;axis++){expanded.Positions.Add(mesh.Positions[(int)vertex*3+axis]);expanded.Normals.Add(mesh.Normals[(int)vertex*3+axis]);}
                for(int axis=0;axis<2;axis++)expanded.Uvs.Add(mesh.Uvs[(int)vertex*2+axis]);
            }
            mesh=expanded;
        }
        if(mesh.Positions.Count%9!=0)throw new InvalidDataException("Closed building triangle counts");
        var image=root.GetProperty("bufferViews")[root.GetProperty("images")[0].GetProperty("bufferView").GetInt32()];png=bytes.AsSpan(bin+image.GetProperty("byteOffset").GetInt32(),image.GetProperty("byteLength").GetInt32()).ToArray();return mesh;
        void Read(string name,int width,List<float> output){
            var accessor=root.GetProperty("accessors")[attrs.GetProperty(name).GetInt32()];var view=root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
            if(accessor.GetProperty("componentType").GetInt32()!=5126||accessor.GetProperty("type").GetString()!=(width==3?"VEC3":"VEC2")||accessor.TryGetProperty("sparse",out _)||view.GetProperty("buffer").GetInt32()!=0)throw new InvalidDataException("Closed building accessor unsupported");
            int offset=accessor.TryGetProperty("byteOffset",out var o)?o.GetInt32():0,stride=view.TryGetProperty("byteStride",out var st)?st.GetInt32():width*4,count=accessor.GetProperty("count").GetInt32();
            if(count<1||stride<width*4||offset<0||(long)offset+(long)(count-1)*stride+width*4>view.GetProperty("byteLength").GetInt32())throw new InvalidDataException("Closed building accessor bounds");
            int start=bin+view.GetProperty("byteOffset").GetInt32()+offset;
            for(int i=0;i<count;i++)for(int axis=0;axis<width;axis++){float value=BitConverter.ToSingle(bytes,start+i*stride+axis*4);if(!float.IsFinite(value))throw new InvalidDataException("Closed building non-finite vertex");output.Add(value);}
        }
    }
    // Only the derived static building imports are indexed. Authored sources
    // and MergeClosed inputs retain their deliberately narrow source contract;
    // animated models never pass through this cooker.
    private static void IndexStatic(string source,string output,bool bakeVertexColors=false)
    {
        var original=ReadMergePart(source,out byte[] png,out var template);var unique=new MeshData();
        var lookup=new Dictionary<(int,int,int,int,int,int,int,int),int>();int count=original.Positions.Count/3;var indices=new int[count];
        int Bits(float f)=>BitConverter.SingleToInt32Bits(f);
        for(int i=0;i<count;i++){
            var key=(Bits(original.Positions[i*3]),Bits(original.Positions[i*3+1]),Bits(original.Positions[i*3+2]),
                     Bits(original.Normals[i*3]),Bits(original.Normals[i*3+1]),Bits(original.Normals[i*3+2]),Bits(original.Uvs[i*2]),Bits(original.Uvs[i*2+1]));
            if(!lookup.TryGetValue(key,out int vertex)){
                vertex=unique.Positions.Count/3;lookup.Add(key,vertex);
                for(int axis=0;axis<3;axis++){unique.Positions.Add(original.Positions[i*3+axis]);unique.Normals.Add(original.Normals[i*3+axis]);}
                for(int axis=0;axis<2;axis++)unique.Uvs.Add(original.Uvs[i*2+axis]);
            }
            indices[i]=vertex;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);Write(output,unique,png,template,indices);
        var expanded=ReadMergePart(output,out byte[] indexedPng,out var indexedTemplate,allowIndices:true);
        bool Same(List<float> a,List<float> b)=>a.Select(Bits).SequenceEqual(b.Select(Bits));
        if(!Same(original.Positions,expanded.Positions)||!Same(original.Normals,expanded.Normals)||!Same(original.Uvs,expanded.Uvs)||!png.AsSpan().SequenceEqual(indexedPng))throw new InvalidDataException("Static building indexing changed expanded attributes/atlas");
        foreach(string key in new[]{"materials","textures","samplers"})
            if(!System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(template.GetProperty(key).GetRawText()),System.Text.Json.Nodes.JsonNode.Parse(indexedTemplate.GetProperty(key).GetRawText())))throw new InvalidDataException("Static building indexing changed material: "+key);
        if(bakeVertexColors){
            string vertexColorOutput=Path.ChangeExtension(output,null)+TexturePolicy.BuildingVertexColorSuffix+".glb";
            Write(vertexColorOutput,unique,png,template,indices,textureFree:true);
        }
    }
    private static void ValidateName(string name){if(name.Length<1||name.Length>64||name.Any(c=>!(c>='a'&&c<='z'||c>='0'&&c<='9'||c=='_'||c=='-')))throw new InvalidDataException("Invalid asset identifier");}
    private static void Audit(string path,string part)
    {
        byte[] b=File.ReadAllBytes(path);if(b.Length<20||b.Length>512*1024||BitConverter.ToUInt32(b)!=0x46546c67)throw new InvalidDataException("Invalid or oversized building GLB");using var doc=JsonDocument.Parse(b.AsMemory(20,BitConverter.ToInt32(b,12)));var root=doc.RootElement;if(root.TryGetProperty("skins",out _)||root.TryGetProperty("animations",out _))throw new InvalidDataException("Building parts must be static");int triangles=0;var accessors=root.GetProperty("accessors");foreach(var mesh in root.GetProperty("meshes").EnumerateArray())foreach(var primitive in mesh.GetProperty("primitives").EnumerateArray()){int count=primitive.TryGetProperty("indices",out var i)?accessors[i.GetInt32()].GetProperty("count").GetInt32():accessors[primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32()].GetProperty("count").GetInt32();triangles+=count/3;
            var position=accessors[primitive.GetProperty("attributes").GetProperty("POSITION").GetInt32()];var min=position.GetProperty("min");var max=position.GetProperty("max");
            float edge=part=="exterior"?3.3f:part=="door"?1.2f:4.2f,height=part=="exterior"?4:3;
            for(int axis=0;axis<3;axis++){float lo=min[axis].GetSingle(),hi=max[axis].GetSingle();if(!float.IsFinite(lo+hi)||lo<-.3f||hi>(axis==1?height:part=="exterior"&&axis==2?4:edge)||lo>hi)throw new InvalidDataException("Building part exceeds its collision/socket frame");}
            if(!primitive.GetProperty("attributes").TryGetProperty("NORMAL",out _)||!primitive.GetProperty("attributes").TryGetProperty("TEXCOORD_0",out _))throw new InvalidDataException("Building normals and UVs required");
        }
        if(triangles<1||triangles>(part=="exterior"?800:600)||root.GetProperty("materials").GetArrayLength()>2)throw new InvalidDataException("Building geometry/material budget");
    }
    private sealed class MeshData
    {
        internal readonly List<float> Positions=new(),Normals=new(),Uvs=new();
        internal void Triangle(Vector3 a,Vector3 b,Vector3 c,int swatch){Vector3 n=Vector3.Normalize(Vector3.Cross(b-a,c-a));if(!float.IsFinite(n.X))throw new InvalidDataException("Degenerate building face");int i=0;foreach(var p in new[]{a,b,c}){Positions.AddRange(new[]{p.X,p.Y,p.Z});Normals.AddRange(new[]{n.X,n.Y,n.Z});float u=(swatch%4+.1f+(i==1?.8f:0))/4,v=(swatch/4+.1f+(i==2?.8f:0))/4;Uvs.Add(u);Uvs.Add(v);i++;}}
        internal void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int swatch){Triangle(a,b,c,swatch);Triangle(a,c,d,swatch);}
        internal void Box(float x,float y,float z,float w,float h,float d,int swatch){Vector3 a=new(x,y,z),b=new(x+w,y,z),c=new(x+w,y+h,z),e=new(x,y+h,z),f=new(x,y,z+d),g=new(x+w,y,z+d),j=new(x+w,y+h,z+d),k=new(x,y+h,z+d);Quad(a,e,c,b,swatch);Quad(f,g,j,k,swatch);Quad(a,f,k,e,swatch);Quad(b,c,j,g,swatch);Quad(e,k,j,c,swatch);Quad(a,b,g,f,swatch);}
    }
    private static void Write(string path,MeshData mesh,byte[] png,JsonElement? template=null,int[]? indices=null,bool textureFree=false)
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);foreach(float f in mesh.Positions)writer.Write(f);int normal=(int)stream.Position;foreach(float f in mesh.Normals)writer.Write(f);int uv=(int)stream.Position;foreach(float f in mesh.Uvs)writer.Write(f);
        int image=(int)stream.Position;
        if(textureFree)WriteVertexColors(writer,mesh,png);else writer.Write(png);
        int appearanceBytes=(int)stream.Position-image;
        while(stream.Length%4!=0)writer.Write((byte)0);
        int indexOffset=(int)stream.Position;if(indices!=null)foreach(int index in indices)writer.Write(index);
        int count=mesh.Positions.Count/3;float[] min={float.MaxValue,float.MaxValue,float.MaxValue},max={float.MinValue,float.MinValue,float.MinValue};for(int i=0;i<count;i++)for(int axis=0;axis<3;axis++){min[axis]=Math.Min(min[axis],mesh.Positions[i*3+axis]);max[axis]=Math.Max(max[axis],mesh.Positions[i*3+axis]);}
        var gltf=new{asset=new{version="2.0",generator="AnimalTown original cottage kit"},buffers=new[]{new{byteLength=stream.Length}},bufferViews=new[]{new{buffer=0,byteOffset=0,byteLength=normal},new{buffer=0,byteOffset=normal,byteLength=uv-normal},new{buffer=0,byteOffset=uv,byteLength=image-uv},new{buffer=0,byteOffset=image,byteLength=appearanceBytes}},accessors=new object[]{new{bufferView=0,componentType=5126,count,type="VEC3",min,max},new{bufferView=1,componentType=5126,count,type="VEC3"},new{bufferView=2,componentType=5126,count,type="VEC2"}},images=new[]{new{bufferView=3,mimeType="image/png"}},samplers=new[]{new{magFilter=9729,minFilter=9987,wrapS=33071,wrapT=33071}},textures=new[]{new{sampler=0,source=0}},materials=new[]{new{name="Shared cottage palette",pbrMetallicRoughness=new{baseColorTexture=new{index=0},metallicFactor=0,roughnessFactor=1}}},meshes=new[]{new{primitives=new[]{new{attributes=new{POSITION=0,NORMAL=1,TEXCOORD_0=2},material=0,mode=4}}}},nodes=new[]{new{mesh=0,name=Path.GetFileNameWithoutExtension(path)}},scenes=new[]{new{nodes=new[]{0}}},scene=0};
        var document=System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(gltf))!;
        if(indices!=null){
            document["bufferViews"]!.AsArray().Add(System.Text.Json.JsonSerializer.SerializeToNode(new{buffer=0,byteOffset=indexOffset,byteLength=indices.Length*4}));
            document["accessors"]!.AsArray().Add(System.Text.Json.JsonSerializer.SerializeToNode(new{bufferView=4,componentType=5125,count=indices.Length,type="SCALAR"}));
            document["meshes"]![0]!["primitives"]![0]!["indices"]=3;
        }
        if(template.HasValue)foreach(string key in new[]{"materials","textures","samplers"})document[key]=System.Text.Json.Nodes.JsonNode.Parse(template.Value.GetProperty(key).GetRawText());
        if(textureFree){
            foreach(string key in new[]{"images","textures","samplers"})document.AsObject().Remove(key);
            document["materials"]![0]!["pbrMetallicRoughness"]!.AsObject().Remove("baseColorTexture");
            var accessors=document["accessors"]!.AsArray();
            document["meshes"]![0]!["primitives"]![0]!["attributes"]!["COLOR_0"]=accessors.Count;
            accessors.Add(JsonSerializer.SerializeToNode(new{bufferView=3,componentType=5121,normalized=true,count,type="VEC4"}));
        }
        byte[] json=Encoding.UTF8.GetBytes(document.ToJsonString());int padded=(json.Length+3)&~3;using var output=File.Create(path);using var dst=new BinaryWriter(output);dst.Write(0x46546c67);dst.Write(2);dst.Write(12+8+padded+8+(int)stream.Length);dst.Write(padded);dst.Write(0x4e4f534a);dst.Write(json);for(int i=json.Length;i<padded;i++)dst.Write((byte)32);dst.Write((int)stream.Length);dst.Write(0x004e4942);dst.Write(stream.ToArray());
    }
    private static void WriteVertexColors(BinaryWriter writer,MeshData mesh,byte[] png)
    {
        using var atlas=SKBitmap.Decode(png)??throw new InvalidDataException("Missing building palette");
        for(int i=0;i<mesh.Positions.Count/3;i++){
            int x=Math.Clamp((int)(mesh.Uvs[i*2]*atlas.Width),0,atlas.Width-1);
            int y=Math.Clamp((int)(mesh.Uvs[i*2+1]*atlas.Height),0,atlas.Height-1);
            var color=atlas.GetPixel(x,y);
            float shade=1+.12f*LowPolyTree.BlossomNoise(mesh.Positions[i*3],mesh.Positions[i*3+1],mesh.Positions[i*3+2]);
            writer.Write(Shade(color.Red,shade));writer.Write(Shade(color.Green,shade));writer.Write(Shade(color.Blue,shade));writer.Write(color.Alpha);
        }
        static byte Shade(byte channel,float shade)=>(byte)Math.Clamp((int)MathF.Round(channel*shade),0,255);
    }
}
