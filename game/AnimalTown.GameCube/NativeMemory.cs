// Reads actual system MEM1 headroom, including allocations outside graphics.
// A total-free count cannot promise a contiguous block; allocation failures
// remain an independent pressure signal. Call between native render frames.
internal static class NativeMemory
{
    internal static void Overlay(int idleTextureBytes)=>throw new System.PlatformNotSupportedException();
    internal const int SnapshotLength=5;
    internal static bool Mem1Enabled {get;private set;}=true;
    internal static void SetMem1(bool enabled)
    {
        NativeFrame.StaticBuildings(enabled?1:0);
        Mem1Enabled=enabled;
    }
    // Total free, libc free, unclaimed arena, failure sequence, last failed bytes.
    internal static int Read(int[] snapshot)=>throw new System.PlatformNotSupportedException();
}
