namespace AnimalTown;

// These authored UV layouts travel with their own textures. They are whole
// model variants, never interchangeable pages of the generated villager atlas.
public static class VillagerAuthoredModels
{
    public const int Count=2,LodCount=3;
    public static readonly string[] Names={"raccoon","axolotl"};
    public static readonly int[] AppearanceIds={10,16};
    public static bool Contains(string name)=>name=="raccoon"||name=="axolotl";
    public static bool Contains(int appearance)=>appearance==10||appearance==16;
    public static string ModelFile(string name,int lod)
    {
        if(!Contains(name)||(uint)lod>=LodCount)throw new System.ArgumentOutOfRangeException();
        return name+(lod==0?"-tex128":"-lod"+lod+"-tex128")+".dndmodel";
    }
    public static string SourceFile(string name,int lod)
    {
        if(!Contains(name)||(uint)lod>=LodCount)throw new System.ArgumentOutOfRangeException();
        return "assets/models/villagers/authored/"+name+"/LOD"+lod+".dndmodel";
    }
}
