internal static class NativeFrame
{
    internal static void Reset(int enabled)=>throw new System.PlatformNotSupportedException("Native frame counters required");
    internal static void Snapshot(int[] data)=>throw new System.PlatformNotSupportedException("Native frame counters required");
    internal static void OnlineProbe(int stage)=>throw new System.PlatformNotSupportedException("Native online probe required");
    internal static void Service()=>throw new System.PlatformNotSupportedException("Native frame service required");
    internal static void Memory(int[] data)=>throw new System.PlatformNotSupportedException("Native memory snapshot required");
    internal static int QualificationMemory(int[] data)=>throw new System.PlatformNotSupportedException("Native qualification memory snapshot required");
    internal static void StaticBuildings(int enabled)=>throw new System.PlatformNotSupportedException("Native building loader required");
#if ANIMALTOWN_MANAGED_MIP_ADMISSION
    internal static int LargestOrdinary()=>throw new System.PlatformNotSupportedException("Native managed allocator required");
#endif
    internal static uint Retraces()=>throw new System.PlatformNotSupportedException("Native VI retrace counter required");
    internal static uint Presentations()=>throw new System.PlatformNotSupportedException("Native presentation counter required");
    internal static void AllocationWindow(int enabled)=>throw new System.PlatformNotSupportedException("Native allocation window required");
    internal static uint AllocationCount()=>throw new System.PlatformNotSupportedException("Native allocation window required");
    internal static int AllocationValid()=>throw new System.PlatformNotSupportedException("Native allocation window required");
    internal static void CaptureStart(uint session,uint sequence,uint clockLow,uint clockHigh)=>throw new System.PlatformNotSupportedException("Native capture start marker required");
    internal static void QualificationEvent(uint kind,uint session,uint first,uint second,uint clockLow,uint clockHigh)=>throw new System.PlatformNotSupportedException("Native qualification event marker required");
    internal static void NetworkWindow(int enabled)=>throw new System.PlatformNotSupportedException("Native network profiling required");
    internal static int NetworkSnapshot(int[] data)=>throw new System.PlatformNotSupportedException("Native network profiling required");
    internal static uint NetworkMaximum()=>throw new System.PlatformNotSupportedException("Native network profiling required");
    internal static int NetworkTimingValid()=>throw new System.PlatformNotSupportedException("Native network profiling required");
    internal static int TakeMeshAllocationFailure()=>throw new System.PlatformNotSupportedException("Native mesh allocation result required");
    internal static void Dump(uint[] words,int count,int capacity,int[] memory,uint session,uint total)=>throw new System.PlatformNotSupportedException("Native profiling export required");
    internal static void DumpQualificationPacket(int[] packet)=>throw new System.PlatformNotSupportedException("Native qualification export required");
    internal static void DumpMetrics(uint[] histogram,uint[] peaks,uint[] events,int count,int dropped,uint session)=>throw new System.PlatformNotSupportedException("Native profiling export required");
    internal static int Create(Dolphin.Graphics.VertexPositionNormalColorTexture[] vertices,int count,ushort[] indices,int indexCount)=>throw new System.PlatformNotSupportedException("Native terrain mesh required");
    internal static int Recycle(int token,Dolphin.Graphics.VertexPositionNormalColorTexture[] vertices,int count,ushort[] indices,int indexCount)=>throw new System.PlatformNotSupportedException("Native terrain mesh required");
}
