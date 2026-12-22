namespace AnimalTown;

// Each authored package owns a matching UV layout, textures and eye profile.
public static class VillagerAuthoredModels
{
    // The first records are the existing selectable appearances. Service
    // actors follow them without consuming a saved species or debug ID.
    public const int AppearanceCount=2,LodCount=3;
    public const string Shopkeeper="duck-shopkeeper";
    public const int ShopkeeperLevels=4,ShopkeeperProfile=21;
    public const int TotalLevels=AppearanceCount*LodCount+ShopkeeperLevels;
    public static readonly string[] Names={"raccoon","axolotl",Shopkeeper};
    public static readonly int[] AppearanceIds={10,16};
    public static bool Contains(string name)=>name=="raccoon"||name=="axolotl"||name==Shopkeeper;
    public static bool Contains(int appearance)=>appearance==10||appearance==16;
    public static int Levels(string name)=>name==Shopkeeper?ShopkeeperLevels:LodCount;
    public static string ModelFile(string name,int lod)
    {
        if(!Contains(name)||(uint)lod>=Levels(name))throw new System.ArgumentOutOfRangeException();
        return name+(lod==0?"-tex128":"-lod"+lod+"-tex128")+".dndmodel";
    }
    public static string SourceFile(string name,int lod)
    {
        if(!Contains(name)||(uint)lod>=Levels(name))throw new System.ArgumentOutOfRangeException();
        string prefix=name==Shopkeeper?"villager_duck_shopkeeper_":"";
        return "assets/models/villagers/authored/"+name+"/"+prefix+"LOD"+lod+".dndmodel";
    }
}
