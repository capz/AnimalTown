// Reads actual system MEM1 headroom, including allocations outside graphics.
// A total-free count cannot promise a contiguous block; allocation failures
// remain an independent pressure signal. Call between native render frames.
internal static class NativeMemory
{
    internal static void Overlay(int idleTextureBytes)=>throw new System.PlatformNotSupportedException();
    internal const int SnapshotLength=5;
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
    internal const int QualificationLength=AnimalTown.ProfileMemoryTrace.SampleWords;
#else
    internal const int QualificationLength=16;
#endif
    // Total free, libc free, unclaimed arena, failure sequence, last failed bytes.
    internal static int Read(int[] snapshot)=>throw new System.PlatformNotSupportedException();
}
