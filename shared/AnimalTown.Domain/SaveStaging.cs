namespace AnimalTown;

// The console binds this one allocation to the protected save region. An
// array may stay rooted by pending write/readback work after its creator
// returns. Only its last user can let the collector reuse the region.
public static class SaveStaging
{
    public static byte[] Allocate(int length)=>new byte[length];
}
