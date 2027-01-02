using Dolphin.Graphics;
using Hypercube.GameCube;

// All box coordinates are projected into world space before submission. No
// parent is applied: TownGame's worldRoot is an identity transform.
internal sealed class BoxBatch
{
    private readonly MeshBatch batch=new MeshBatch(128,1,1);
    private readonly Renderer renderer;
    private readonly int mesh,material;
    internal BoxBatch(Renderer renderer,Mesh cube)
    {this.renderer=renderer;mesh=batch.RegisterMesh(cube);material=batch.RegisterMaterial(new Material{Cull=CullMode.Back,Lighting=LightingMode.Unlit});}
    private bool prepared;
    internal void PrepareInstances(AnimalTown.VisualMemoryPressure memory,long now)
    {
        // 36 position indices plus a ten-copy list, aligned independently.
        const int commandBytes=96+1088;
        if(prepared||!memory.TryReserve(commandBytes+96,now,false,out int ticket))return;
        prepared=true;
        if(batch.PrepareInstances(mesh,material,commandBytes)>0)memory.Complete(ticket);
        else memory.Cancel(ticket);
    }
    internal void Add(Vector3 position,Vector3 scale,Quaternion rotation,Color32 color)
    {
        if(batch.Count==batch.Capacity)Flush();
        if(!batch.TryAdd(mesh,material,position,rotation,scale,color))throw new System.InvalidOperationException("Box batch full after flush");
    }
    internal void Flush()=>batch.Flush(renderer);
}
