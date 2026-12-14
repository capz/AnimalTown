using System;
using Dolphin.Graphics;

internal static class NativeModelTextures
{
    internal static int Tint(int enabled)=>throw new PlatformNotSupportedException("Native villager tint requires AOT");
    internal static int State(Model model,float targetEdge,int[] info)=>throw new PlatformNotSupportedException("Native model texture state requires AOT");
    internal static int Apply(Model model,int edge,byte[] source)=>throw new PlatformNotSupportedException("Native model texture publication requires AOT");
}
