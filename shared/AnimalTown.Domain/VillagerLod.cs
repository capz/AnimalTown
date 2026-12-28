namespace AnimalTown;

// Thresholds derive from the fixed camera projection, not gameplay distance.
// Useful coarse meshes enter at 24px and retain up to 30px. The cooker and
// native pose probes require >=12.5% fewer triangles and <=.05 normalized
// sampled animation error, at most an estimated 1.5px at the return threshold.
public static class VillagerLod
{
    public const float CoarsePixels=24,FullPixels=30,ModelHeight=1.8f;
    public const float AnimationCoarsePixels=48,AnimationFullPixels=60;
    public const float MaximumLocalError=.04f;
    public const float MaximumPoseError=.05f;
    public const float MinimumTriangleReduction=.125f;
    public static bool CoarseAvailable(int species)=>species>=0&&species<=2;
    public static float PixelHeight(float y,float z,float focusZ,float eyeHeight)
    {
        float depth=(y-CylinderWorld.CameraHeight-eyeHeight)*RenderView.ForwardY+
            (z-focusZ-CylinderWorld.CameraBack)*RenderView.ForwardZ;
        return depth<=.1f?float.MaxValue:ModelHeight*480/(2*RenderView.TanY*depth);
    }
    // On level ground the camera sees about 17.4 metres from the player
    // to the cylinder horizon. Divide that arc into three equal bands.
    public const float TextureBand=5.8f;
    public static int TextureAtOffset(float dx,float dz)
    {
        float distanceSquared=dx*dx+dz*dz;
        return distanceSquared<TextureBand*TextureBand?128:distanceSquared<4*TextureBand*TextureBand?64:32;
    }
    // Use the same half-metre return guard as geometry. An actor that
    // projects to fewer than 24 pixels needs only the resident base.
    public static int TextureForView(float dx,float dz,float pixels,int previous)
    {
        if(pixels<=CoarsePixels)return 32;
        int band=previous==0?TextureAtOffset(dx,dz):128>>SelectAuthored(dx,dz,previous==128?0:previous==64?1:2);
        return pixels<FullPixels?Math.Min(band,64):band;
    }
    public static int Select(float pixels,int previous)=>previous==0?(pixels<=CoarsePixels?1:0):(pixels>=FullPixels?0:1);
    // Authored packages carry a matching UV layout and texture chain at each
    // level. Keep their two distance boundaries separate from automatic mesh
    // simplification, with a half-metre return guard to prevent repeated reads.
    public const float AuthoredReturnGuard=.5f;
    public static int SelectAuthored(float dx,float dz,int previous)
    {
        float distanceSquared=dx*dx+dz*dz;
        float near=TextureBand,far=TextureBand*2;
        if(previous==0)return distanceSquared>=far*far?2:distanceSquared>=near*near?1:0;
        float nearReturn=near-AuthoredReturnGuard,farReturn=far-AuthoredReturnGuard;
        if(previous==2)return distanceSquared<nearReturn*nearReturn?0:distanceSquared<farReturn*farReturn?1:2;
        return distanceSquared<nearReturn*nearReturn?0:distanceSquared>=far*far?2:1;
    }
    public static int SelectAnimation(float pixels,int previous)=>previous==0?(pixels<=AnimationCoarsePixels?1:0):(pixels>=AnimationFullPixels?0:1);
    public static float DepthAtPixels(float pixels)=>ModelHeight*480/(2*RenderView.TanY*pixels);
    public static int AnimationStride(int geometryLod)=>geometryLod==0?1:2;
}
