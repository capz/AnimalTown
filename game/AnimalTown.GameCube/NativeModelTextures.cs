using System;
using Dolphin.Graphics;

internal static class NativeModelTextures
{
    internal static int State(Model model,float pixels,int[] info)=>throw new PlatformNotSupportedException("Native model texture state requires AOT");
    internal static int Apply(Model model,int texture,byte[] source)=>throw new PlatformNotSupportedException("Native model texture publication requires AOT");
}
