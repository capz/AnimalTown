namespace AnimalTown.GameCube;

internal static class NativeTexturePages
{
    internal static int PlatformPage(int page,byte[] pixels,int[] metrics)=>throw new System.PlatformNotSupportedException("Native IPL page extraction requires AOT");
    internal static int Collect()=>throw new System.PlatformNotSupportedException("Native texture collection requires AOT");
}
