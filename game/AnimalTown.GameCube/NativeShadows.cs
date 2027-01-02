// Native coverage cache and TEV footer on existing ground draws. All storage
// is charged to the SDK's fixed native budget; no framebuffer copies or overlays.
internal static class NativeShadows
{
    internal static int SnowView(int focusMm,int eyeMm,int radiusMm,int backMm,int snowMm,int terraceMm,int darkness,int strength,int spread)=>throw new System.PlatformNotSupportedException("Native snow horizon bridge required");
    internal static int Init(byte[] atlas,byte[] circle,byte[] clouds)=>throw new System.PlatformNotSupportedException("Native shadow union bridge required");
    internal static int Snow(byte[]? visits,byte[]? tiles,byte[]? elevation,ushort[]? recovery,ushort[]? changes,int revision,int terrainRevision,int winter,int focus,int elapsedMs,int snowfallTicks,int minZ,int maxZ,int changeBaseRevision,int changeCount)=>throw new System.PlatformNotSupportedException("Native snow coverage bridge required");
    internal static int Cloud(float[] offset)=>throw new System.PlatformNotSupportedException("Native cloud shadow bridge required");
    internal static int CloudMask(byte[]? pixels)=>throw new System.PlatformNotSupportedException("Native cloud pattern bridge required");
    // A null layout with count zero updates only the global gain.
    internal static int Lights(float[]? sources,int count,int strength)=>throw new System.PlatformNotSupportedException("Native light map bridge required");
    internal static int Points(float[] sources,int count)=>throw new System.PlatformNotSupportedException("Native model light bridge required");
    internal static int Objects(int scope)=>throw new System.PlatformNotSupportedException("Native model light scope required");
    internal static int Environment(int rgb,int shadowStrength)=>throw new System.PlatformNotSupportedException("Native environment tint bridge required");
    internal static int Shutdown()=>throw new System.PlatformNotSupportedException("Native shadow union bridge required");
    internal static int Terrain(byte[] tile,int offset,int mode)=>throw new System.PlatformNotSupportedException("Native cliff shadow bridge required");
    internal static int Begin(int space,int enabled,int size)=>throw new System.PlatformNotSupportedException("Native shadow union bridge required");
    internal static int Mesh(int slot,int count,int profile,float[] uv,float[] bounds)=>throw new System.PlatformNotSupportedException("Native shadow union bridge required");
    internal static int Active(int slot,int active,float[] center)=>throw new System.PlatformNotSupportedException("Native shadow union bridge required");
    internal static int Prepare(int microseconds)=>throw new System.PlatformNotSupportedException("Native shadow union bridge required");
    internal static int Scope(int mode)=>throw new System.PlatformNotSupportedException("Native shadow union bridge required");
    internal static int SnowMaskBytes=>MaskBytes();
    private static int MaskBytes()=>throw new System.PlatformNotSupportedException("Native snow coverage bridge required");
    internal static int SnowVisualBytes=>VisualBytes();
    private static int VisualBytes()=>throw new System.PlatformNotSupportedException("Native snow coverage bridge required");
    internal static int SnowSnapshotBytes=>SnapshotBytes();
    private static int SnapshotBytes()=>throw new System.PlatformNotSupportedException("Native snow coverage bridge required");
}
