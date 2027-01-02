#if ANIMALTOWN_TMEM_GAME
using System;
using Dolphin.Graphics;

internal static class NativeTexturePreload
{
    internal static int Configure(int kib)=>throw new PlatformNotSupportedException("Native TMEM bridge required");
    internal static int Promote(Texture2D texture)=>throw new PlatformNotSupportedException("Native TMEM bridge required");
}
#endif

#if ANIMALTOWN_TMEM_GAME
internal sealed partial class TownGame
{
    internal void PinTownTextures(int budget)
    {
        if(budget==0)return;
        long now=Dolphin.Timing.Clock.Timestamp;
        visualMemory.Sample(now,true);
        var pressure=visualMemory.Pressure;
        if(!pressure.Available||pressure.UnderPressure||now<pressure.RetryAt||pressure.SpendableBytes==0)return;
        if(NativeTexturePreload.Configure(budget)!=1){
            Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN TMEM unavailable, using default cache");
            return;
        }
        font.PinPages();
        terrain.PinWater();
        visualMemory.Sample(Dolphin.Timing.Clock.Timestamp,true);
    }
}
internal sealed partial class TerrainRenderer
{
    internal void PinWater()=>waterMaterial.PinImages();
}
#endif
