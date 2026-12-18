using System;
using AnimalTown;
using Dolphin.Graphics;
using Hypercube.GameCube;

// Pooled soil, terrain caps and independently culled material lip batches. No per-section textures,
// model loads, hidden bottoms or internal walls.
internal sealed class TerrainWalls
{
    private const int Capacity=6144;
    private static readonly VertexPositionColorTexture[] Empty=new VertexPositionColorTexture[0];
    private VertexPositionColorTexture[] soil=new VertexPositionColorTexture[0];
    private DynamicMeshBuffer? soilMesh;
    private long revision;
    private readonly VertexPositionColorTexture[]?[] ground=new VertexPositionColorTexture[]?[FloorStrips.MaximumMaterials];
    private readonly DynamicMeshBuffer?[] groundMesh=new DynamicMeshBuffer?[FloorStrips.MaximumMaterials];
    private readonly int[] used=new int[FloorStrips.MaximumMaterials];
    private readonly TerrainSoil shared;
    private readonly bool archiveOnly;
    internal TerrainWalls(TerrainSoil shared,bool archiveOnly=false){this.shared=shared;this.archiveOnly=archiveOnly;}
    private int soilUsed,total;
    private bool splitLips;
    private CliffBatchBounds soilBounds;
    // Allocate only for lip-bearing sections/materials; no duplicate meshes.
    private sealed class LipBatch
    {
        internal DynamicMeshBuffer? Buffer;
        internal VertexPositionColorTexture[] Data=Empty;
        internal int Used;
        internal CliffBatchBounds Bounds;
        internal void Dispose(){Buffer?.Dispose();Buffer=null;Data=Empty;Used=0;Bounds=default;}
    }
    private LipBatch?[]? lips;
    private Town? town;private float x,z;private int version=-1,materials=-1;private bool gallery;
    private readonly CylinderPose[] rows=new CylinderPose[TerrainStream.Height+1];
    private int rowBase=int.MinValue;
    internal int Triangles=>total/3;
    internal ulong GroundMask {get;private set;}
    internal ulong LipMask {get;private set;}
    internal int SoilTriangles=>soilUsed/3;
    internal int LipTriangles(int slot)=>(lips?[slot]?.Used??0)/3;
    internal Mesh? LipMesh(int slot){var lip=lips?[slot];return lip==null||lip.Used==0?null:lip.Buffer?.Mesh;}
    internal CliffCullResult SoilCull(CliffVisibility view)=>soilBounds.Cull(view);
    internal CliffCullResult LipCull(int slot,CliffVisibility view)
    {var lip=lips?[slot];return lip==null?CliffCullResult.Visible:lip.Bounds.Cull(view);}
    private void ResetVisibility()
    {
        splitLips=false;soilBounds=default;LipMask=0;
        if(lips==null)return;
        for(int i=0;i<lips.Length;i++){
            var lip=lips[i];if(lip==null)continue;
            lip.Used=0;lip.Bounds=default;
            // A pure lip slot reused its original whole mesh last time.
            // Reclaim that backing store for the next chronological build.
            if(groundMesh[i]==null&&lip.Buffer!=null){
                groundMesh[i]=lip.Buffer;ground[i]=lip.Data;lip.Buffer=null;lip.Data=Empty;
            }
        }
    }
    internal Mesh? SoilMesh=>soilUsed==0?null:soilMesh?.Mesh;
    internal Mesh? GroundMesh(int slot)=>used[slot]==0?null:groundMesh[slot]?.Mesh;
    internal void Begin(GameState state,int top,CylinderRows cache)
    {
        ResetVisibility();town=state.Town;z=0;soilUsed=total=0;for(int i=0;i<used.Length;i++)used[i]=0;
        rowBase=top;for(int i=0;i<rows.Length;i++)rows[i]=cache.At(top+i);
    }
    internal void AppendRow(GameState state,TerrainRenderer floor,int left,int cz)
    {
        splitLips=!archiveOnly&&floor.CliffBatchSplitEnabled;
        for(int cx=left;cx<left+TerrainStream.Width;cx++){
            var town=state.Town;
            int mode=WaterTerrain.IsCoast(town.At(cx,cz))?1:TerrainElevation.Mode(town,cx,cz);
            if(town.At(cx,cz)==(int)Terrain.Water){RiverCell(state,floor,cx,cz);continue;}
            if(WaterSurface.IsWater(town,cx,cz))continue;
            if(TerrainElevation.IsCorner(mode)){if(cx%2==0&&cz%2==0)PlacedSection(state,floor,TerrainElevation.Shape(mode)-2,cx,cz,TerrainElevation.Base(mode));continue;}
            Edge(state,floor,cx,cz,cx,cz,cx+1,cz,cx,cz-1);Edge(state,floor,cx,cz,cx+1,cz,cx+1,cz+1,cx+1,cz);
            Edge(state,floor,cx,cz,cx+1,cz+1,cx,cz+1,cx,cz+1);Edge(state,floor,cx,cz,cx,cz+1,cx,cz,cx-1,cz);
        }
    }
    internal void Archive(int section)
    {
        // Archive builds always use the pre-existing combined part schema.
        TerrainSection.ArchivePart(section,106,SoilMesh,soilUsed);
        for(int i=0;i<used.Length;i++)TerrainSection.ArchivePart(section,52+i,GroundMesh(i),used[i]);
    }
    internal int ArchiveRegionPart(int section,int kind)
    {
        int slot=kind-52,count=kind==106?soilUsed:used[slot];
        if(count==0)return 0;
        return NativeTerrain.AppendColor(section,kind,kind==106?soil:ground[slot]!,count);
    }
    internal void Dispose(){soilMesh?.Dispose();soilMesh=null;for(int i=0;i<groundMesh.Length;i++){groundMesh[i]?.Dispose();groundMesh[i]=null;lips?[i]?.Dispose();}lips=null;}
    internal void Finish(){if(!archiveOnly)Commit();}
    internal void PrepareGallery(GameState state,TerrainRenderer floor,bool preview)
    {
        int px=(int)CylinderWorld.ScrollAnchor(state.X),pz=(int)CylinderWorld.ScrollAnchor(state.Z);
        if(town==state.Town&&x==px&&version==pz&&materials==floor.MaterialRevision&&gallery==preview)return;
        town=state.Town;x=px;version=pz;materials=floor.MaterialRevision;gallery=preview;z=0;rowBase=int.MinValue;
        ResetVisibility();soilUsed=total=0;for(int i=0;i<used.Length;i++)used[i]=0;
        if(preview)for(int i=0;i<8;i++){TerrainCliffBinding.PreviewOrigin(px,pz,i,out int ox,out int oz);Section(state,floor,i,ox,oz);}
        Commit();
    }
    private void Commit()
    {
        revision++;GroundMask=LipMask=0;
        if(splitLips)for(int n=0;n<soilUsed;n+=3)Include(ref soilBounds,soil,n);
        if(soilUsed>0)shared.Prepare();
        if(soilUsed>0)soilMesh!.Commit(soilUsed,revision,FrameProfile.Counters);
        else if(soilMesh!=null){soilMesh.Dispose();soilMesh=null;soil=new VertexPositionColorTexture[0];}
        for(int i=0;i<used.Length;i++){
            if(splitLips&&used[i]>0)SeparateLips(i);
            var lip=lips?[i];
            if(lip!=null){
                if(lip.Used>0){LipMask|=1UL<<i;lip.Buffer!.Commit(lip.Used,revision,FrameProfile.Counters);}
                else{lip.Dispose();lips![i]=null;}
            }
            if(used[i]>0){GroundMask|=1UL<<i;groundMesh[i]!.Commit(used[i],revision,FrameProfile.Counters);}
            else if(groundMesh[i]!=null){groundMesh[i]!.Dispose();groundMesh[i]=null;ground[i]=null;}
        }
    }
    private static void Include(ref CliffBatchBounds bounds,VertexPositionColorTexture[] data,int at)
    {
        var a=data[at].Position;var b=data[at+1].Position;var c=data[at+2].Position;
        bounds.Add(a.X,a.Y,a.Z,b.X,b.Y,b.Z,c.X,c.Y,c.Z);
    }
    private static bool SameShadowPage(VertexPositionColorTexture[] data,int first,int last)
    {
        const float factor=2f/3;
        var a=data[first].TextureCoordinate;var b=data[first+1].TextureCoordinate;var c=data[first+2].TextureCoordinate;
        var d=data[last].TextureCoordinate;var e=data[last+1].TextureCoordinate;var f=data[last+2].TextureCoordinate;
        return CliffLipSplit.SameShadowPage((a.X+b.X+c.X)*factor,(a.Y+b.Y+c.Y)*factor,
            (d.X+e.X+f.X)*factor,(d.Y+e.Y+f.Y)*factor);
    }
    private void SeparateLips(int slot)
    {
        // Cap vertices receive projected shadows (alpha=255); wall lips do not
        // (alpha=0). Preview templates and archive staging never use this split.
        var data=ground[slot]!;int count=used[slot],capCount=0,firstCap=-1,lastLip=-1;
        for(int n=0;n<count;n+=3){
            if(data[n].Color.A!=data[n+1].Color.A||data[n].Color.A!=data[n+2].Color.A)return;
            if(data[n].Color.A==255){
                // Don't reorder any coplanar fragments, including shared edges.
                // A combined draw is only split if already caps followed by lips.
                if(lastLip>=0)return;
                if(firstCap<0)firstCap=n;capCount+=3;
            }
            else if(data[n].Color.A==0)lastLip=n;
            else return;
        }
        if(lastLip<0)return;
        // Splitting the original material draw changes its shadow anchor from
        // the first receiver triangle to the last lip triangle. At page seams
        // retain the original chronological combined draw unless page identity
        // is proven. All-lip batches retain the original anchor and mesh.
        if(firstCap>=0&&!SameShadowPage(data,firstCap,lastLip))return;
        LipBatch lip;
        try{
            if(lips==null)lips=new LipBatch?[used.Length];
            lip=lips[slot]??(lips[slot]=new LipBatch());
        }catch(OutOfMemoryException){return;}
        if(capCount==0){
            lip.Buffer?.Dispose();lip.Buffer=groundMesh[slot];lip.Data=data;lip.Used=count;
            groundMesh[slot]=null;ground[slot]=null;used[slot]=0;
            for(int n=0;n<count;n+=3)Include(ref lip.Bounds,data,n);
            return;
        }
        int lipCount=count-capCount;
        DynamicMeshBuffer? caps=null;
        try{
            // The pinned DynamicMeshBuffer uploads its full capacity and
            // pads with alpha-255 degenerate triangles. An extra lip draw
            // must have exact capacity or native shadow selection would
            // pick a padding triangle at (0,0), not the last real lip.
            if(lip.Buffer==null||lip.Buffer.MaximumVertices!=lipCount){
                lip.Dispose();lip.Buffer=new DynamicMeshBuffer(lipCount);
            }
            lip.Data=GeometryStaging.Reserve(lip.Buffer,lip.Data,0,lipCount,FrameProfile.Counters);
            if(lip.Data.Length!=lipCount){lip.Dispose();return;}
            // The original combined allocation cannot remain as a padded
            // cap draw: culling the lip would save no submitted vertices.
            // Keep this experiment only if the final capacities do not exceed
            // the old combined submission, even when both parts are visible.
            caps=new DynamicMeshBuffer(Capacity);
            var capData=caps.Reserve(capCount,FrameProfile.Counters);
            if(capData.Length+lipCount>data.Length){caps.Dispose();lip.Dispose();return;}
            Array.Copy(data,0,capData,0,capCount);
            Array.Copy(data,capCount,lip.Data,0,lipCount);
            for(int n=0;n<lipCount;n+=3)Include(ref lip.Bounds,lip.Data,n);
            // Upload both optional parts before touching the original batch.
            // If allocation fails, the original chronological draw is intact.
            lip.Buffer.Commit(lipCount,revision,FrameProfile.Counters);
            caps.Commit(capCount,revision,FrameProfile.Counters);
            groundMesh[slot]!.Dispose();groundMesh[slot]=caps;ground[slot]=capData;caps=null;
            lip.Used=lipCount;used[slot]=capCount;
        }catch(OutOfMemoryException){caps?.Dispose();lip.Dispose();}
        catch(InvalidOperationException){caps?.Dispose();lip.Dispose();}
    }
    private void PlacedSection(GameState state,TerrainRenderer floor,int orientation,int ox,int oz,float bottom)
    {
        var g=TerrainCliffGeometry.For(orientation);
        int upper=TerrainCliffBinding.Neighbor(state.Town,orientation,ox,oz,true,bottom),lower=TerrainCliffBinding.Neighbor(state.Town,orientation,ox,oz,false,bottom);
        int highSlot=floor.GroundSlot(state,upper%Town.Width,upper/Town.Width),lowSlot=floor.GroundSlot(state,lower%Town.Width,lower/Town.Width);
        for(int t=0;t<g.Triangles;t++){
            int part=g.Parts[t];
            if(part==TerrainCliffGeometry.Top||part==TerrainCliffGeometry.Low){
                var a=Local(g,g.Indices[t*3],ox,oz,bottom);var b=Local(g,g.Indices[t*3+2],ox,oz,bottom);var c=Local(g,g.Indices[t*3+1],ox,oz,bottom);
                var ab=Mid(a,b);var bc=Mid(b,c);var ca=Mid(c,a);int slot=part==TerrainCliffGeometry.Top?highSlot:lowSlot;
                Cap(slot,a,ab,ca);Cap(slot,ab,b,bc);Cap(slot,ca,bc,c);Cap(slot,ab,bc,ca);
            }
            if(part!=TerrainCliffGeometry.Soil||t>0&&g.Parts[t-1]==TerrainCliffGeometry.Soil)continue;
            int ia=g.Indices[t*3],ib=g.Indices[t*3+1];var start=Local(g,ia,ox,oz,bottom);var end=Local(g,ib,ox,oz,bottom);
            // Split at the fine-cell row boundary before cylinder bending.
            // Hidden sides join adjacent terrace caps without internal walls.
            for(int half=0;half<2;half++){
                float ax=start.X+(end.X-start.X)*half*.5f,az=start.Z+(end.Z-start.Z)*half*.5f;
                float bx=start.X+(end.X-start.X)*(half+1)*.5f,bz=start.Z+(end.Z-start.Z)*(half+1)*.5f;
                float high=bottom+TerrainElevation.Height,low=TerrainElevation.At(town!,(ax+bx)*.5f+g.Normals[ia*3]*.01f,(az+bz)*.5f+g.Normals[ia*3+2]*.01f);
                if(low>=high)continue;low=Math.Min(low,bottom);
                Wall(ax,az,bx,bz,high-TerrainCliffGeometry.LipDepth,high-TerrainCliffGeometry.LipDepth,low,low,-1);
                Wall(ax,az,bx,bz,high,high,high-TerrainCliffGeometry.LipDepth,high-TerrainCliffGeometry.LipDepth,highSlot);
            }
        }
    }
    private static Vector3 Local(TerrainCliffGeometry g,int i,int ox,int oz,float bottom)=>new Vector3(ox+g.Positions[i*3],bottom+g.Positions[i*3+1],oz+g.Positions[i*3+2]);
    private static Vector3 Mid(Vector3 a,Vector3 b)=>new Vector3((a.X+b.X)*.5f,(a.Y+b.Y)*.5f,(a.Z+b.Z)*.5f);
    private VertexPositionColorTexture GroundVertex(Vector3 p)=>new VertexPositionColorTexture(Point(p.X,p.Z,p.Y),Color32.White,new Vector2(p.X*.5f,p.Z*.5f));
    private void Cap(int slot,Vector3 a,Vector3 b,Vector3 c)=>Add(slot,GroundVertex(a),GroundVertex(b),GroundVertex(c));
    private Vector3 Point(float px,float pz,float h)
    {
        int row=(int)Math.Floor(pz),at=rowBase==int.MinValue?-2:row-rowBase;float t=pz-row;
        var a=(uint)at<rows.Length?rows[at]:CylinderWorld.Surface(row,z);
        var b=(uint)(at+1)<rows.Length?rows[at+1]:t==0?a:CylinderWorld.Surface(row+1,z);
        float ay=a.Y+h*a.UpY,az=a.Z+h*a.UpZ,by=b.Y+h*b.UpY,bz=b.Z+h*b.UpZ;
        return new Vector3(px,ay+(by-ay)*t,az+(bz-az)*t);
    }
    private VertexPositionColorTexture Vertex(float px,float pz,float h,float u,float v)=>new VertexPositionColorTexture(Point(px,pz,h),new Color32(255,255,255,0),new Vector2(u,v));
    private void Add(int slot,VertexPositionColorTexture a,VertexPositionColorTexture b,VertexPositionColorTexture c)
    {
        if(total+3>Capacity)throw new InvalidOperationException("Cliff geometry exceeds batch budget");total+=3;
        if(archiveOnly){
            if(slot<0){soil=GeometryStaging.ReserveArchive(soil,soilUsed,soilUsed+3);soil[soilUsed++]=a;soil[soilUsed++]=b;soil[soilUsed++]=c;}
            else{int written=used[slot];var data=ground[slot]=GeometryStaging.ReserveArchive(ground[slot],written,written+3);data[written++]=a;data[written++]=b;data[written++]=c;used[slot]=written;}
            return;
        }
        if(slot<0){if(soilMesh==null)soilMesh=new DynamicMeshBuffer(3072);soil=GeometryStaging.Reserve(soilMesh,soil,soilUsed,soilUsed+3,FrameProfile.Counters);soil[soilUsed++]=a;soil[soilUsed++]=b;soil[soilUsed++]=c;return;}
        int at=used[slot];if(groundMesh[slot]==null){
            for(int old=0;old<used.Length;old++)if(used[old]==0&&groundMesh[old]!=null){groundMesh[slot]=groundMesh[old];ground[slot]=ground[old];groundMesh[old]=null;ground[old]=null;break;}
            if(groundMesh[slot]==null)groundMesh[slot]=new DynamicMeshBuffer(Capacity);
        }
        var buffer=ground[slot]=GeometryStaging.Reserve(groundMesh[slot]!,ground[slot]??new VertexPositionColorTexture[0],at,at+3,FrameProfile.Counters);
        buffer[at++]=a;buffer[at++]=b;buffer[at++]=c;used[slot]=at;
    }
    private void Edge(GameState state,TerrainRenderer floor,int cx,int cz,int ax,int az,int bx,int bz,int nx,int nz)
    {
        if(town!.At(cx,cz)==(int)Terrain.Bridge)return;
        if(town.At(cx,cz)==(int)Terrain.Beach&&WaterTerrain.IsSea(town,nx,nz))return;
        int riverSide=cz<nz?0:cx>nx?1:cz>nz?2:3;
        if(RiverBankGeometry.HasEdge(town,nx,nz,riverSide))return;
        float a=TerrainElevation.AtCell(town!,cx,cz,ax,az),b=TerrainElevation.AtCell(town!,cx,cz,bx,bz),la=TerrainElevation.AtCell(town!,nx,nz,ax,az),lb=TerrainElevation.AtCell(town!,nx,nz,bx,bz);
        if(a<=la+.001f&&b<=lb+.001f)return;la=Math.Min(a,la);lb=Math.Min(b,lb);
        int slot=floor.GroundSlot(state,cx,cz);
        float sa=Math.Max(la,a-TerrainCliffGeometry.LipDepth),sb=Math.Max(lb,b-TerrainCliffGeometry.LipDepth);
        Wall(ax,az,bx,bz,sa,sb,la,lb,-1);Wall(ax,az,bx,bz,a,b,sa,sb,slot);
    }
    private VertexPositionColorTexture RiverVertex(RiverBankPoint p,bool soil,float top)
        =>Vertex(p.X,p.Z,p.Height,soil?(p.X+p.Z)*.5f:p.X*.5f,soil?(top-p.Height)/1.94f:p.Z*.5f);
    private void RiverCell(GameState state,TerrainRenderer floor,int cx,int cz)
    {
        for(int side=0;side<4;side++)if(RiverBankGeometry.Edge(town!,cx,cz,side,out var a,out var b,out var c,out var d)){
            int slot=floor.GroundSlot(state,RiverBankGeometry.NeighborX(cx,side),RiverBankGeometry.NeighborZ(cz,side));
            var la=RiverBankGeometry.Lip(a,d);var lb=RiverBankGeometry.Lip(b,c);
            Add(slot,RiverVertex(a,false,0),RiverVertex(b,false,0),RiverVertex(lb,false,0));Add(slot,RiverVertex(a,false,0),RiverVertex(lb,false,0),RiverVertex(la,false,0));
            Add(-1,RiverVertex(la,true,a.Height),RiverVertex(lb,true,b.Height),RiverVertex(c,true,b.Height));Add(-1,RiverVertex(la,true,a.Height),RiverVertex(c,true,b.Height),RiverVertex(d,true,a.Height));
        }
        for(int corner=0;corner<4;corner++)if(RiverBankGeometry.Corner(town!,cx,cz,corner,out var a,out var b,out var c)){
            int nx=cx+(corner==0||corner==3?-1:1),nz=cz+(corner<2?-1:1),slot=floor.GroundSlot(state,nx,nz);
            var lb=RiverBankGeometry.Lip(a,b);var lc=RiverBankGeometry.Lip(a,c);
            Add(slot,RiverVertex(a,false,0),RiverVertex(lb,false,0),RiverVertex(lc,false,0));
            Add(-1,RiverVertex(lb,true,a.Height),RiverVertex(b,true,a.Height),RiverVertex(c,true,a.Height));Add(-1,RiverVertex(lb,true,a.Height),RiverVertex(c,true,a.Height),RiverVertex(lc,true,a.Height));
        }
        for(int corner=0;corner<4;corner++)if(RiverBankGeometry.Join(town!,cx,cz,corner,out var a,out var b,out var c)){
            // Close a height discontinuity between two adjacent dry banks.
            float top=Math.Max(a.Height,b.Height);Add(-1,RiverVertex(a,true,top),RiverVertex(b,true,top),RiverVertex(c,true,top));Add(-1,RiverVertex(a,true,top),RiverVertex(c,true,top),RiverVertex(b,true,top));
        }
    }
    private void Wall(float ax,float az,float bx,float bz,float a,float b,float la,float lb,int slot)
    {
        float origin=Math.Max(a,b);
        float u0=ax==bx?az*.5f:ax*.5f,u1=ax==bx?bz*.5f:bx*.5f;
        float dx=bx-ax,dz=bz-az,length=(float)Math.Sqrt(dx*dx+dz*dz),nx=dz/length,nz=-dx/length;
        var p0=slot<0?Vertex(ax,az,a,u0,(origin-a)/1.94f):LipVertex(ax,az,a,a,nx,nz);
        var p1=slot<0?Vertex(bx,bz,b,u1,(origin-b)/1.94f):LipVertex(bx,bz,b,b,nx,nz);
        var p2=slot<0?Vertex(bx,bz,lb,u1,(origin-lb)/1.94f):LipVertex(bx,bz,lb,b,nx,nz);
        var p3=slot<0?Vertex(ax,az,la,u0,(origin-la)/1.94f):LipVertex(ax,az,la,a,nx,nz);
        Add(slot,p0,p2,p1);Add(slot,p0,p3,p2);
    }
    private VertexPositionColorTexture LipVertex(float px,float pz,float height,float top,float nx,float nz)
        =>Vertex(px,pz,height,TerrainCliffGeometry.SpillUv(px,top-height,nx),TerrainCliffGeometry.SpillUv(pz,top-height,nz));
    private void Section(GameState state,TerrainRenderer floor,int orientation,int ox,int oz)
    {
        var g=TerrainCliffGeometry.For(orientation);int neighbor=TerrainCliffBinding.Neighbor(state.Town,orientation,ox,oz,true);
        int groundSlot=floor.GroundSlot(state,neighbor%Town.Width,neighbor/Town.Width);
        for(int t=0;t<g.Triangles;t++){
            int slot=g.Parts[t]==TerrainCliffGeometry.Soil?-1:g.Parts[t]==TerrainCliffGeometry.Low?floor.GroundSlot(state,neighbor%Town.Width,neighbor/Town.Width):groundSlot;
            int ia=g.Indices[t*3],ib=g.Indices[t*3+2],ic=g.Indices[t*3+1];Add(slot,TemplateVertex(g,ia,ox,oz,slot<0),TemplateVertex(g,ib,ox,oz,slot<0),TemplateVertex(g,ic,ox,oz,slot<0));
        }
    }
    private VertexPositionColorTexture TemplateVertex(TerrainCliffGeometry g,int i,int ox,int oz,bool wall)
    {float px=ox+g.Positions[i*3],pz=oz+g.Positions[i*3+2],h=g.Positions[i*3+1];return Vertex(px,pz,h==0&&!wall?.003f:h,wall?g.Uvs[i*2]:TerrainCliffGeometry.SpillUv(px,Math.Max(0,2-h),g.Normals[i*3]),wall?g.Uvs[i*2+1]:TerrainCliffGeometry.SpillUv(pz,Math.Max(0,2-h),g.Normals[i*3+2]));}
    internal void Draw(Renderer renderer,Transform parent,TerrainRenderer floor)
    {if(soilUsed>0&&soilMesh?.Mesh!=null)renderer.DrawMesh(soilMesh.Mesh!,shared.Material,parent);for(int i=0;i<used.Length;i++){if(used[i]>0)renderer.DrawMesh(groundMesh[i]!.Mesh!,floor.GroundMaterial(i),parent);var lip=LipMesh(i);if(lip!=null)renderer.DrawMesh(lip,floor.GroundMaterial(i),parent);}}
}

internal sealed class TerrainSoil : IDisposable
{
    internal readonly Material Material=new Material{Cull=CullMode.Back,Lighting=LightingMode.Unlit};
    private CachedTexture? texture;
    internal void Prepare(){if(texture!=null)return;texture=TextureCache.LoadFloor(AnimalTown.ContentPaths.Asset("cliff-soil.dndtex"),repeat:true,repeatV:false);Material.Texture=texture.Pages[0];}
    public void Dispose(){Material.Texture=null;if(texture!=null){TextureCache.Release(texture);texture=null;}}
}
