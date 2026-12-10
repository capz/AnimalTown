// The shared archive pump handles startup, travel and cold restoration. Keep
// profiler compatibility without creating a second native DMA owner.
internal sealed partial class TerrainArchive
{
    // Both policies use the asynchronous owner. Production retains a small
    // preparation margin; draw-only remains available to comparison fixtures.
    private bool warmPrefetch=true;
    internal bool WarmPrefetch {get=>warmPrefetch;set{if(warmPrefetch!=value){warmPrefetch=value;revision=drawRevision=-1;}}}
    internal bool WarmActive=>Ready&&!CacheSuspended;
    internal int WarmQueued
    {
        get{var requested=WarmPrefetch?selection:drawSelection;int pending=0;for(int i=0;i<requested.Count;i++){int section=requested.Sections[i];if(visible[section]&&!bound[section])pending++;}return pending;}
    }
    internal int WarmLateSelections {get;private set;}
    internal int WarmEvictions {get;private set;}
    internal int WarmCancellations {get;private set;}
}
