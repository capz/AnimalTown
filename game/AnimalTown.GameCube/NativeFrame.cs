internal static class NativeFrame
{
    internal static void Service()=>throw new System.PlatformNotSupportedException("Native frame service required");
    internal static void StaticBuildings(int enabled)=>throw new System.PlatformNotSupportedException("Native building loader required");
#if ANIMALTOWN_MANAGED_MIP_ADMISSION
    internal static int LargestOrdinary()=>throw new System.PlatformNotSupportedException("Native managed allocator required");
#endif
    internal static int TakeMeshAllocationFailure()=>throw new System.PlatformNotSupportedException("Native mesh allocation result required");
    internal static int Create(Dolphin.Graphics.VertexPositionNormalColorTexture[] vertices,int count,ushort[] indices,int indexCount)=>throw new System.PlatformNotSupportedException("Native terrain mesh required");
    internal static int Recycle(int token,Dolphin.Graphics.VertexPositionNormalColorTexture[] vertices,int count,ushort[] indices,int indexCount)=>throw new System.PlatformNotSupportedException("Native terrain mesh required");
}
