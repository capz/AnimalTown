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
    internal void PinTownTextures(int budget)
    {
        if(budget==0)return;
        if(NativeTmemBenchmark.Configure(budget)!=1){
            Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN TMEM unavailable, using default cache");
            return;
        }
        font.PinPages();
        terrain.PinWater();
        Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN TMEM budget KiB "+budget);
    }
}
internal sealed partial class TerrainRenderer
{
    internal void PinWater()=>waterMaterial.PinImages();
}
#endif
