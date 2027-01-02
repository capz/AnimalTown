internal static class NativeMemory
{
    internal static bool Mem1Enabled {get;private set;}=true;
    internal static void SetMem1(bool enabled)
    {
        NativeFrame.StaticBuildings(enabled?1:0);
        Mem1Enabled=enabled;
    }

    // Only the coordinator consumes pending failures. FreeBytes returns -1
    // during drawing or if the native allocator cannot provide a reading.
    internal static int FreeBytes()=>throw new System.PlatformNotSupportedException();
    internal static int TakeFailure()=>throw new System.PlatformNotSupportedException();
}
