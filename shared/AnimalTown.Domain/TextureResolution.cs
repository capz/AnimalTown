namespace AnimalTown;

// Bounding dimensions, never a request to stretch or enlarge a source.
// Keep existing numeric values; wide policies use a distinct high bit.
public enum TextureResolution { Size32=32, Size64=64, Size128=128, Size256=256, Size512=512, Size1024=1024, Size64Wide=0x10040, Size128Wide=0x10080, Size256Wide=0x10100 }
public static class TexturePolicy
{
    public const string BuildingVertexColorSuffix="-vertex-color";
    public const TextureResolution Default=TextureResolution.Size256;
    public const TextureResolution VillagerDefault=TextureResolution.Size128;
    public static bool IsVillagerModel(string name)=>Array.IndexOf(VillagerAppearance.Models,name)>=0;
    public static TextureResolution DefaultForModel(string name)=>IsVillagerModel(name)?VillagerDefault:Default;
    public static int Width(TextureResolution resolution)
    {
        int height=Height(resolution);return (int)resolution>=0x10000?height*2:height;
    }
    public static int Height(TextureResolution resolution)=>resolution switch {
        TextureResolution.Size32=>32,TextureResolution.Size64 or TextureResolution.Size64Wide=>64,
        TextureResolution.Size128 or TextureResolution.Size128Wide=>128,TextureResolution.Size256 or TextureResolution.Size256Wide=>256,
        TextureResolution.Size512=>512,TextureResolution.Size1024=>1024,_=>throw new ArgumentOutOfRangeException("resolution")};
    public static int Edge(TextureResolution resolution)=>Width(resolution);
    public static int ModelEdge(string name,TextureResolution resolution)
    {
        int edge=Edge(resolution);
        if(edge!=Height(resolution)||(edge!=128&&edge!=256))throw new ArgumentOutOfRangeException("resolution","Model packages support only square 128px and 256px textures");
        return edge;
    }
    public static string ModelPath(string name)=>ModelPath(name,DefaultForModel(name));
    public static string ModelPath(string name,TextureResolution resolution)
    {int edge=ModelEdge(name,resolution);return ContentPaths.Root+name+(edge==256?"":"-tex"+edge)+".dndmodel";}
    public static string BuildingModelFile(string name,bool textureFree)
        =>name+(textureFree?BuildingVertexColorSuffix:"-tex128")+".dndmodel";
}
