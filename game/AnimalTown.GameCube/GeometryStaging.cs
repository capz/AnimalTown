using System;
using Dolphin.Graphics;
using Hypercube.GameCube;

internal static class GeometryStaging
{
    internal static VertexPositionColorTexture[] ReserveArchive(VertexPositionColorTexture[]? previous,int written,int required)
    {
        int capacity=previous==null?0:previous.Length;
        if(previous!=null&&capacity>=required)return previous;
        var next=new VertexPositionColorTexture[Math.Max(required,Math.Max(24,capacity*2))];
        if(written>0&&previous!=null)Array.Copy(previous,next,written);return next;
    }
    // preview.4.1 Reserve preserves the last committed count. During a rebuild
    // the new prefix may be longer, so preserve that prefix on geometric growth.
    internal static VertexPositionColorTexture[] Reserve(DynamicMeshBuffer mesh,VertexPositionColorTexture[] previous,int written,int required,Hypercube.RenderCounters? counters=null)
    {
        var next=mesh.Reserve(required,counters);
        if(!ReferenceEquals(previous,next)&&written>0)Array.Copy(previous,next,written);
        return next;
    }
}
