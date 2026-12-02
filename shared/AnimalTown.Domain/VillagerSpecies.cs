namespace AnimalTown;

// Append only: existing profiles and NPCs retain species IDs 0–5. Debug-only
// appearances keep their independent IDs; these four playable additions use 6–9.
public static class VillagerSpecies
{
    public const int Count=10,OriginalCount=6;
    public static readonly string[] Models={"fox","bunny","giraffe","cat","hamster","spaniel","tiger","chihuahua","wolf","horse"};
    public static readonly string[] Names={"Fox","Bunny","Giraffe","Maine coon","Hamster","Spaniel","Tiger","Chihuahua","Wolf","Horse"};
    public static bool Valid(int species)=>(uint)species<Count;
    public static int Appearance(int species)
    {
        if(!Valid(species))throw new ArgumentOutOfRangeException(nameof(species));
        return species<OriginalCount?species:species+12;
    }
}
