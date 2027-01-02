internal sealed partial class TerrainArchive
{
    // Both policies use the asynchronous owner. Production retains a small
    // preparation margin; draw-only remains available to comparison fixtures.
    private bool warmPrefetch=true;
    internal bool WarmPrefetch {get=>warmPrefetch;set{if(warmPrefetch!=value){warmPrefetch=value;revision=drawRevision=-1;}}}
}
