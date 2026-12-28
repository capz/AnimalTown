#if ANIMALTOWN_TMEM_BENCHMARK || ANIMALTOWN_TMEM_GAME
using System;
using Dolphin.Graphics;

internal static class NativeTmemBenchmark
{
    internal static int Configure(int kib)=>throw new PlatformNotSupportedException("Native TMEM bridge required");
    internal static int Promote(Texture2D texture)=>throw new PlatformNotSupportedException("Native TMEM bridge required");
#if ANIMALTOWN_TMEM_BENCHMARK
    internal static int Stats(int[] stats)=>throw new PlatformNotSupportedException("Native TMEM bridge required");
    internal static int Stop()=>throw new PlatformNotSupportedException("Native TMEM bridge required");
#endif
}
#endif

#if ANIMALTOWN_TMEM_GAME
internal sealed partial class TownGame
{
    // Only enable a profile that was qualified on the target console. The
    // fixed layout lasts for the GX lifetime, across title/session changes.
    internal void PinTownTextures()
    {
#if ANIMALTOWN_TMEM_512
        const int budget=512;
#elif ANIMALTOWN_TMEM_256
        const int budget=256;
#else
        const int budget=128;
#endif
        if(NativeTmemBenchmark.Configure(budget)!=1)return;
        font.PinPages();
        terrain.PinWater();
    }
}
internal sealed partial class TerrainRenderer
{
    internal void PinWater()=>waterMaterial.PinImages();
}
#endif
