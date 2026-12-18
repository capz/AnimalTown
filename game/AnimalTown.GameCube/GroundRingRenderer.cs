using System;
using AnimalTown;
using Dolphin.Graphics;

// One indexed, uniform-colour mesh for the dominant neutral floor material.
// UVs stay in logical world coordinates, including the cloud-shadow layer.
internal sealed class GroundRingRenderer : IDisposable
{
    private readonly GroundRingPlan plan=new GroundRingPlan();
    private readonly CylinderRows rows=new CylinderRows();
    private readonly GroundRingIndices indices=new GroundRingIndices();
    private SnowGroundVisibility? lastVisibility;
    private int coverageRevision=-1;
    private bool moved=true;
    internal int BaseTriangles=>indices.BaseCount/3;
    internal int SnowTriangles=>indices.FullCount/3;
    private readonly VertexPositionColorTexture[] vertices=new VertexPositionColorTexture[GroundRingPlan.VertexCount];
    private readonly VertexPositionColorTexture[] row=new VertexPositionColorTexture[GroundRingPlan.Columns*4];
    private DynamicMesh? mesh;
    internal int ResidentBytes=>vertices.Length*24+row.Length*24+GroundRingPlan.Rows*4+GroundRingPlan.Columns*4+(CylinderRows.Maximum-CylinderRows.Minimum+1)*20+indices.ResidentBytes+(mesh?.NativeBytes??0);
    internal bool Uploaded {get;private set;}
    internal void Prepare(GameState state,byte[] data,int material,bool invalidate,bool winter)
    {
        plan.Prepare(state.X,state.Z,invalidate);Uploaded=plan.RowCount>0||plan.ColumnCount>0;
        if(!Uploaded)return;
        moved=true;
        for(int n=0;n<plan.RowCount;n++)for(int x=plan.MinX;x<plan.MinX+GroundRingPlan.Columns;x++)Cell(state,data,x,plan.EnteringRows[n],material,rows,winter);
        if(!plan.Reset)for(int n=0;n<plan.ColumnCount;n++)for(int z=plan.MinZ;z<plan.MinZ+GroundRingPlan.Rows;z++)Cell(state,data,plan.EnteringColumns[n],z,material,rows,winter);
        if(mesh==null){
            // Reserve the original fixed index capacity. The native bridge
            // publishes only the compact prefix; no index buffer recreation.
            mesh=DynamicMesh.Create(vertices,indices.Indices);
        }else if(plan.Reset||plan.ColumnCount>0||plan.RowCount>1){
            // The SDK rescans colour and flushes the native allocation on each
            // update. Coalesce scattered column edits into one upload.
            mesh.SetVertices(vertices);
        }else for(int n=0;n<plan.RowCount;n++){
            int at=GroundRingPlan.Wrap(plan.EnteringRows[n],GroundRingPlan.Rows)*row.Length;
            Array.Copy(vertices,at,row,0,row.Length);mesh.SetVertices(row,at,row.Length);
        }
    }
    private void Cell(GameState state,byte[] data,int x,int z,int material,CylinderRows rows,bool winter)
    {
        int at=GroundRingPlan.Vertex(x,z),slot=FloorStrips.At(state,data,x,z,0);
        bool eligible=GroundRingPlan.Uses(state.Town,x,z,slot,material);
        indices.SetActive(at,eligible);
        if(!eligible){
            var empty=new VertexPositionColorTexture(Vector3.Zero,Color32.White,Vector2.Zero);
            for(int i=0;i<4;i++)vertices[at+i]=empty;return;
        }
        var a=rows.At(z);var b=rows.At(z+1);
        var tint=winter&&TerrainRenderer.SnowTile(state.Town,x,z)?TerrainRenderer.SnowReceiver:Color32.White;
        vertices[at]=V(x,a,x*.5f,z*.5f,tint);vertices[at+1]=V(x+1,a,(x+1)*.5f,z*.5f,tint);
        vertices[at+2]=V(x+1,b,(x+1)*.5f,(z+1)*.5f,tint);vertices[at+3]=V(x,b,x*.5f,(z+1)*.5f,tint);
    }
    private static VertexPositionColorTexture V(float x,CylinderPose p,float u,float v,Color32 tint)=>new VertexPositionColorTexture(new Vector3(x,p.Y,p.Z),tint,new Vector2(u,v));
    internal void PrepareCoverage(SnowGroundVisibility? visibility,bool drawSnow)
    {
        if(!drawSnow)visibility=null;
        int revision=visibility?.Revision??-1;
        if(moved||visibility!=lastVisibility||revision!=coverageRevision){
            if(visibility!=null){
                const int halo=SnowGroundVisibility.Halo;
                for(int z=plan.MinZ;z<plan.MinZ+GroundRingPlan.Rows;z++)
                for(int x=plan.MinX;x<plan.MinX+GroundRingPlan.Columns;x++){
                    int at=GroundRingPlan.Vertex(x,z);
                    if(!indices.Active(at))continue;
                    bool covered=x>=plan.MinX+halo&&x<plan.MinX+GroundRingPlan.Columns-halo
                        &&z>=plan.MinZ+halo&&z<plan.MinZ+GroundRingPlan.Rows-halo
                        &&visibility.CoveredStreamCell(x,z);
                    indices.SetCovered(at,covered);
                }
            }else if(lastVisibility!=null){
                for(int at=0;at<GroundRingPlan.VertexCount;at+=4)indices.SetCovered(at,false);
            }
            moved=false;lastVisibility=visibility;coverageRevision=revision;
        }
        if(mesh!=null&&indices.Rebuild()){
            if(NativeGroundRing.Update(mesh,indices.Indices,indices.BaseCount,indices.FullCount)!=1)
                throw new InvalidOperationException("Ground ring index update rejected");
            Uploaded=true;
        }
    }
    internal void Draw(Renderer renderer,Material material,Transform transform,bool snow=false)
    {
        if(mesh==null||(snow?indices.FullCount:indices.BaseCount)==0)return;
        if(NativeGroundRing.Select(mesh,snow?1:0)!=1)throw new InvalidOperationException("Ground ring index selection rejected");
        renderer.DrawMesh(mesh,material,transform);
    }
    public void Dispose(){mesh?.Dispose();mesh=null;lastVisibility=null;}
}

internal static class NativeGroundRing
{
    internal static int Update(Mesh mesh,ushort[] indices,int baseCount,int fullCount)=>throw new PlatformNotSupportedException("Native ground ring bridge required");
    internal static int Select(Mesh mesh,int full)=>throw new PlatformNotSupportedException("Native ground ring bridge required");
}

