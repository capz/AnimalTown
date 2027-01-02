using System;
using AnimalTown;
using Dolphin.Graphics;
using Dolphin.Timing;
using Dolphin.Diagnostics;
using Hypercube.GameCube;

// Shared meshes combine season and ambient shading with grain from either
// one mipmapped texture or the existing vertex colors.
internal sealed class LowPolyTrees : IDisposable
{
    internal const int Capacity=TreeDrawBatch.Capacity;
    private readonly DynamicMesh[] geometry=new DynamicMesh[LowPolyTree.KindCount];
    private readonly VertexPositionColorTexture[][] streams=new VertexPositionColorTexture[LowPolyTree.KindCount][];
    private readonly Material material=new Material{Cull=CullMode.Back,Lighting=LightingMode.Unlit,Color=Color32.White};
    private Texture2D? detail;
    private bool textureFree;
    private int preparedSeason=-1;
    private bool preparedBloom;
    private readonly int[] kindSeason={-1,-1,-1,-1};
    private long lastOutdoorUse;
    private const long IndoorGraceUs=3000000;
    internal const int ColdPeakBytes=LowPolyTree.KindCount*(LowPolyTree.TriangleBudget*3*36+512)+LowPolyTree.DetailBytes+512+8192;
    internal VisualMemoryPressure? Memory;
    // One POS/CLR/TEX list per kind. Keep palette storage for smaller props.
    internal const int CommandBudget=(3+LowPolyTree.TriangleBudget*3*6+31)&~31;
    private long retryAt;
    private readonly Transform[] poses=new Transform[Capacity],batchTransforms=new Transform[Capacity];
    private readonly Mesh[] batchMeshes=new Mesh[Capacity];
    private readonly int[] kinds=new int[Capacity];
    internal LowPolyTrees(Transform world)
    {
        for(int i=0;i<Capacity;i++)poses[i]=new Transform{Parent=world};
    }
    public void Dispose()
    {
        // Batch entries borrow the shared meshes; dispose each owner once.
        Array.Clear(batchMeshes,0,batchMeshes.Length);
        for(int i=0;i<geometry.Length;i++){geometry[i]?.Dispose();geometry[i]=null!;streams[i]=null!;}
        ReleaseDetail();
        preparedSeason=-1;Array.Fill(kindSeason,-1);
    }
    internal void SetTextureFree(bool enabled)
    {
        if(textureFree==enabled)return;
        if(enabled)ReleaseDetail();
        textureFree=enabled;
        Array.Fill(kindSeason,-1);
        retryAt=0;
        DebugOverlay.WriteLine("ANIMALTOWN TREE VERTEX NOISE "+(enabled?1:0));
    }
    private void ReleaseDetail()
    {
        if(detail==null)return;
        material.Texture=null;
        detail.Dispose();detail=null;
        Memory?.RequestObservation();
    }
    internal bool ReleaseUnused(bool outdoorDemand,long now,bool pressure)
    {
        if(outdoorDemand){lastOutdoorUse=now;return false;}
        if(preparedSeason<0||(!pressure&&now-lastOutdoorUse<IndoorGraceUs))return false;
        Dispose();return true;
    }
    internal bool Prepare(int season,bool bloom,int requiredKinds=15)
    {
        if(requiredKinds==0)return true;
        long now=Clock.Timestamp;
        bool cold=preparedSeason<0,loadDetail=!textureFree&&detail==null;
        if(now<retryAt)return false;
        bloom=bloom&&season==0;
        int changed=0;
        for(int kind=0;kind<geometry.Length;kind++)if((requiredKinds&(1<<kind))!=0&&(kindSeason[kind]!=season||kind==LowPolyTree.Cherry&&preparedBloom!=bloom))changed|=1<<kind;
        if(changed==0&&!loadDetail)return true;
        int peak=loadDetail?LowPolyTree.DetailBytes+512+8192:0;
        for(int kind=0;kind<geometry.Length;kind++)if((changed&(1<<kind))!=0&&geometry[kind]==null)peak+=LowPolyTree.TriangleBudget*3*36+512;
        int ticket=0,created=0;
        if(Memory!=null&&!Memory.TryReserve(peak,now,true,out ticket))return false;
        try{
            if(loadDetail){
                Texture2D? loaded=null;
                try{
                    loaded=Texture2D.FromPackage(LowPolyTree.DetailTexture(),true);
                    loaded.ConfigureSampler(TextureWrapMode.Repeat,TextureWrapMode.Repeat,TextureMinFilter.LinearMipmapLinear,TextureMagFilter.Linear);
                    detail=loaded;material.Texture=loaded;loaded=null;
                }finally{loaded?.Dispose();}
            }
            for(int kind=0;kind<geometry.Length;kind++){
                if((changed&(1<<kind))==0)continue;
                var tree=LowPolyTree.Build(kind);
                var vertices=streams[kind];if(vertices==null){vertices=new VertexPositionColorTexture[tree.Triangles*3];streams[kind]=vertices;}
                WriteVertices(tree,kind,season,1,vertices,bloom,textureFree);
                if(geometry[kind]==null){
                    geometry[kind]=DynamicMesh.Create(vertices);
                    created|=1<<kind;
                }else geometry[kind].SetVertices(vertices);
                kindSeason[kind]=season;
            }
            preparedSeason=season;if((changed&(1<<LowPolyTree.Cherry))!=0)preparedBloom=bloom;Memory?.Complete(ticket);
        }catch(Exception error){
            if(cold)Dispose();else if(loadDetail)ReleaseDetail();
            Memory?.Cancel(ticket);Memory?.AllocationFailed(peak,now);
            retryAt=now+VisualMemoryPressure.FailureBackoffUs;
            DebugOverlay.WriteLine("ANIMALTOWN TREE VISUAL RETRY "+error.Message);return false;
        }
        // Optional commands never prevent a tree from appearing. Seasonal
        // uploads retain topology. A different texture layout falls back.
        for(int kind=0;kind<geometry.Length;kind++){
            if((created&(1<<kind))==0||Memory==null||!Memory.TryReserve(CommandBudget+96,now,false,out int commands))continue;
            if(MeshBatch.PrepareInstances(geometry[kind],material,CommandBudget)>0)Memory.Complete(commands);
            else Memory.Cancel(commands);
        }
        return true;
    }
    internal static void WriteVertices(LowPolyTree tree,int kind,int season,float uvScale,VertexPositionColorTexture[] vertices,bool bloom=false,bool vertexNoise=false)
    {
        Color32 leaf=kind==1?new Color32(61,139,77):kind==2?new Color32(50,111,69):season==2?new Color32(184,121,49):season==3?new Color32(124,158,143):new Color32(84,147,65);
        var colors=new[]{new Color32(123,85,49),new Color32((byte)(leaf.R*3/4),(byte)(leaf.G*3/4),(byte)(leaf.B*3/4)),leaf,season==3&&kind!=1?new Color32(229,237,230):new Color32((byte)Math.Min(255,leaf.R+24),(byte)Math.Min(255,leaf.G+24),(byte)Math.Min(255,leaf.B+24))};
        bool flowering=bloom&&kind==LowPolyTree.Cherry;
        if(flowering){
            colors[1]=new Color32(190,109,141);
            colors[2]=new Color32(231,153,180);
            colors[3]=new Color32(255,216,227);
        }
        // Keep the original part/triangle order and multiply its palette in RGB only.
        int at=0;
        for(int part=0;part<4;part++)for(int t=0;t<tree.Triangles;t++)if(tree.Parts[t]==part)for(int v=0;v<3;v++){
            int vertex=t*3+v,p=vertex*3,uv=vertex*2,ambient=tree.Ambient[vertex];
            var position=new Vector3(tree.Positions[p],tree.Positions[p+1],tree.Positions[p+2]);
            Color32 color=colors[part];
            if(flowering&&part!=0)color=BlossomColor(color,position);
            float shade=vertexNoise?Math.Clamp(.90f+.58f*LowPolyTree.BlossomNoise(position.X,position.Y,position.Z),.54f,1.24f):1;
            var rgb=new Color32(Shade(color.R,ambient,shade),Shade(color.G,ambient,shade),Shade(color.B,ambient,shade),color.A);
            vertices[at++]=new VertexPositionColorTexture(position,rgb,new Vector2(tree.Uvs[uv]*uvScale,tree.Uvs[uv+1]*uvScale));
        }
    }
    private static byte Shade(byte channel,int ambient,float shade)
        =>(byte)Math.Min(255,(int)(((channel*ambient+127)/255)*shade+.5f));
    private static Color32 BlossomColor(Color32 color,Vector3 position)
    {
        float noise=LowPolyTree.BlossomNoise(position.X,position.Y,position.Z);
        // Keep some patches in the original pink, and blend the rest towards
        // blush or rose. GX interpolates these colors across the canopy faces.
        float amount=Math.Max(0,Math.Abs(noise)-.12f)*.85f;
        var tint=noise>0?new Color32(255,237,245):new Color32(153,67,111);
        return new Color32(
            (byte)(color.R+(tint.R-color.R)*amount+.5f),
            (byte)(color.G+(tint.G-color.G)*amount+.5f),
            (byte)(color.B+(tint.B-color.B)*amount+.5f));
    }
    internal void Draw(Renderer renderer,Town town,int[] selected,int selectedCount,float focusZ)
    {
        if(preparedSeason<0)return;
        int count=0;
        for(int n=0;n<selectedCount;n++){var g=town.Ground[selected[n]];float scale=g.Kind==2?.75f:3;var p=CylinderWorld.Surface(g.Z,focusZ,TerrainElevation.At(town,g.X,g.Z));float angle=p.Pitch*.5f;var pose=poses[count];pose.LocalPosition=new Vector3(g.X,p.Y,p.Z);pose.LocalScale=new Vector3(scale,scale,scale);pose.LocalRotation=new Quaternion((float)Math.Sin(angle),0,0,(float)Math.Cos(angle));kinds[count++]=g.Item switch{Catalog.CherrySapling=>LowPolyTree.Cherry,Catalog.PineSapling=>2,2=>1,_=>0};}
        for(int kind=0;kind<geometry.Length;kind++){
            if(geometry[kind]==null)continue;
            int used=WriteBatch(geometry[kind],kind,kinds,poses,count,batchMeshes,batchTransforms);
            if(used>0)renderer.DrawMeshes(batchMeshes,batchTransforms,material,0,used);
        }
    }
    internal static int WriteBatch(Mesh geometry,int kind,int[] kinds,Transform[] poses,int count,Mesh[] meshes,Transform[] transforms)
    {
        int used=0;
        for(int n=0;n<count;n++)if(kinds[n]==kind){meshes[used]=geometry;transforms[used++]=poses[n];}
        return used;
    }
}
