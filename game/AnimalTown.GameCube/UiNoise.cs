using System;
using AnimalTown;

// One shared UI texture, also needed after title/setup views are retired.
// Native scopes flush painter order and modulate fills only; text keeps its atlas.
internal static class UiNoise
{
    private static int prepared=-1,depth;
    internal static void Prepare()
    {
        int percent=UiNoiseSettings.DefaultPercent;if(prepared==percent)return;
        if(NativePrepare(percent==0?null:LowPolyTree.DetailTexture(percent,uniform:true))!=0)throw new InvalidOperationException("UI noise texture preparation failed");
        prepared=percent;
    }
    internal static void ReleaseForUpdater()
    {
        // This small allocation can separate the freed title textures from
        // the end of the native heap. A failed launch redraws the title.
        if(depth!=0||NativePrepare(null)!=0)throw new InvalidOperationException("UI noise texture release failed");
        prepared=-1;
    }
    internal static void Begin()
    {
        if(depth==0&&UiNoiseSettings.DefaultPercent>0&&NativeScope(1)!=0)throw new InvalidOperationException("UI noise scope failed");
        depth++;
    }
    internal static void End()
    {
        if(depth==1&&UiNoiseSettings.DefaultPercent>0&&NativeScope(0)!=0)throw new InvalidOperationException("UI noise scope restoration failed");
        depth--;
    }
    internal static int NativePrepare(byte[]? package)=>throw new PlatformNotSupportedException("UI noise native bridge required");
    internal static int NativeScope(int enabled)=>throw new PlatformNotSupportedException("UI noise native bridge required");
}
