using Dolphin.Graphics;
internal static class NativeTerrain
{
    internal static int Reset(int sections)=>throw new System.PlatformNotSupportedException();
    internal static int Regions(int sections)=>throw new System.PlatformNotSupportedException();
    internal static int BeginRegion(int section)=>throw new System.PlatformNotSupportedException();
    internal static int CancelRegion()=>throw new System.PlatformNotSupportedException();
    internal static int DropRegion(int section)=>throw new System.PlatformNotSupportedException();
    internal static int AppendIndexed(int section,int kind,VertexPositionNormalColorTexture[] vertices,int count,ushort[] indices,int indexCount)=>throw new System.PlatformNotSupportedException();
    internal static int AppendColor(int section,int kind,VertexPositionColorTexture[] vertices,int count)=>throw new System.PlatformNotSupportedException();
    internal static int Append(int section,int kind,Mesh mesh,int used)=>throw new System.PlatformNotSupportedException();
    internal static int Complete(int section)=>throw new System.PlatformNotSupportedException();
    internal static int Info(int section,int kind)=>throw new System.PlatformNotSupportedException();
    internal static int Kind(int entry)=>throw new System.PlatformNotSupportedException();
    internal static int View()=>throw new System.PlatformNotSupportedException();
    internal static int BindStep(int handle,int entry)=>throw new System.PlatformNotSupportedException();
    internal static int CancelBind()=>throw new System.PlatformNotSupportedException();
    internal static int Suspend()=>throw new System.PlatformNotSupportedException();
    internal static int Resume()=>throw new System.PlatformNotSupportedException();
    internal static int Trim()=>throw new System.PlatformNotSupportedException();
    internal static int Grow()=>throw new System.PlatformNotSupportedException();
    internal static int Unbind(int handle)=>throw new System.PlatformNotSupportedException();
    internal static int CacheCapacityBytes=>throw new System.PlatformNotSupportedException();
    internal static int RegionWorkspaceBytes=>throw new System.PlatformNotSupportedException();
}
