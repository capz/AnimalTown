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
    // A small dead band around each mip boundary prevents repeated reads
    // when an actor animates or the camera rocks across the threshold.
    public static int TextureEdge(float pixels,int previous)
    {
        if(pixels>=(previous==128?92:100))return 128;
        return pixels>=(previous>=64?54:60)?64:32;
    }
    public static int Select(float pixels,int previous)=>previous==0?(pixels<=CoarsePixels?1:0):(pixels>=FullPixels?0:1);
    public static int SelectAnimation(float pixels,int previous)=>previous==0?(pixels<=AnimationCoarsePixels?1:0):(pixels>=AnimationFullPixels?0:1);
    public static float DepthAtPixels(float pixels)=>ModelHeight*480/(2*RenderView.TanY*pixels);
    public static int AnimationStride(int geometryLod)=>geometryLod==0?1:2;
}
