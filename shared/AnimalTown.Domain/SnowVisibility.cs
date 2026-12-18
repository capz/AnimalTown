namespace AnimalTown;

// Hide geometry only beneath uninterrupted, level snow. The halo preserves
// exposed edges, neighbouring dent rims and path cutouts without sampling GX.
public static class SnowVisibility
{
    public const float Height=.10f;
    // Keep a 5 cm margin below the surface before omitting an object.
    private const float BuriedTop=Height-.05f;
    public static bool Buried(Town town,float x,float z,float width,float depth,float top)
    {
        if(!float.IsFinite(x)||!float.IsFinite(z)||!float.IsFinite(width)||!float.IsFinite(depth)||
            !float.IsFinite(top)||width<=0||depth<=0||top<0||top>BuriedTop)return false;
        return CoveredGround(town,(int)Math.Floor(x),(int)Math.Floor(z),
            (int)Math.Ceiling(x+width)-(int)Math.Floor(x),(int)Math.Ceiling(z+depth)-(int)Math.Floor(z));
    }
    public static bool CoveredGround(Town town,int left,int top,int width,int height)
    {
        if(!town.Traffic.Winter||width<=0||height<=0||left<1||top<1||
            left>=Town.Width-width||top>=Town.Height-height)return false;
        // Flat ground only: raised blocks/ramps and their vertical silhouettes
        // keep the complete base pass even where their caps receive snow.
        var packed=town.Traffic.Snow!.Packed;
        for(int z=top-1;z<=top+height;z++)for(int x=left-1;x<=left+width;x++){
            int cell=z*Town.Width+x;
            if(town.Tiles[cell]!=(byte)Terrain.Grass||town.Elevation[cell]!=TerrainElevation.Flat||
                town.Paths.At(x,z)!=0||((packed[cell/2]>>((cell%2)*4))&15)!=0)return false;
        }
        return true;
    }
}

// Classify a complete immutable page once per authoritative coverage change.
// The base is culled only if the upper snow shell can cover it from the view.
public sealed class SnowGroundVisibility
{
    // At the cylinder tangent a .10m snow shell can displace the occluding
    // surface by >3m along a view ray. Include the row chords, widescreen
    // lateral displacement and the native snow mask's two-cell filter guard.
    public const int Halo=6;
    private readonly int[] archiveProof=new int[TerrainArchivePlan.Count];
    private readonly int[] streamProof=new int[TerrainArchivePlan.Count*2];
    private Town? town;
    private SnowWear? wear;
    private SnowEdges? edges;
    private int serial,snowRevision,pathRevision,terrainRevision,edgeRevision;
    public int Revision=>serial;

    // The renderer calls this only after publishing the current snow mask.
    // The identity of each owner also matters across towns and season resets.
    public void Prepare(Town next,SnowEdges? coverage=null)
    {
        var snow=next.Traffic.Snow;
        if(snow==null||coverage==null||!coverage.IsCurrent(next)){
            // Consumers cache the compact index prefix by this serial. A lost
            // receiver proof must retire that prefix even without movement.
            if(town!=null)AdvanceRevision();
            town=null;wear=null;edges=null;return;
        }
        if(town==next&&wear==snow&&edges==coverage&&snowRevision==snow.Revision&&
            pathRevision==next.Paths.Revision&&terrainRevision==next.TerrainVersion&&
            edgeRevision==coverage.Revision)return;
        town=next;wear=snow;edges=coverage;
        snowRevision=snow.Revision;pathRevision=next.Paths.Revision;
        terrainRevision=next.TerrainVersion;edgeRevision=coverage.Revision;
        AdvanceRevision();
    }
    private void AdvanceRevision()
    {
        if(++serial==int.MaxValue){
            Array.Clear(archiveProof,0,archiveProof.Length);
            Array.Clear(streamProof,0,streamProof.Length);serial=1;
        }
    }

    // Archived pages contain TWO of the rolling stream sections, so require
    // proof for the complete 8x8m footprint including the lower half.
    public bool Covered(int section)
    {
        if(town==null||!town.Traffic.Winter||(uint)section>=archiveProof.Length)return false;
        return Classify(archiveProof,section,TerrainArchivePlan.X(section),TerrainArchivePlan.Z(section),TerrainArchivePlan.Height);
    }

    // The ring and ordinary streamed terrain reuse the same aligned 8x4m
    // proof per section. Negative/world-edge cells cannot prove coverage.
    public bool CoveredStreamCell(int x,int z)
    {
        if(town==null||!town.Traffic.Winter||!town.Inside(x,z))return false;
        int left=x-x%TerrainStream.Width,top=z-z%TerrainStream.Height;
        int archiveTop=z-z%TerrainArchivePlan.Height;
        int section=TerrainArchivePlan.Index(left,archiveTop)*2+(top-archiveTop)/TerrainStream.Height;
        return Classify(streamProof,section,left,top,TerrainStream.Height);
    }
    private bool Classify(int[] proofs,int section,int left,int top,int height)
    {
        int result=proofs[section];
        if(result==serial||result==-serial)return result>0;
        bool hidden=Opaque(left,top,TerrainStream.Width,height);
        proofs[section]=hidden?serial:-serial;return hidden;
    }
    private bool Opaque(int left,int top,int width,int height)
    {
        if(left<Halo||top<Halo||left+width+Halo>Town.Width||top+height+Halo>Town.Height)return false;
        var packed=wear!.Packed;var levels=edges!.Levels;var next=town!;
        if(packed.Length!=SnowWear.Bytes)return false;
        for(int z=top-Halo;z<top+height+Halo;z++)for(int x=left-Halo;x<left+width+Halo;x++){
            int cell=z*Town.Width+x;
            // SnowEdges is the actual material/path-aware receiver field
            // sent to GX. Only level grass with the flat snow-receiver tag
            // can be guaranteed opaque; a tint match alone is insufficient.
            if(levels[cell]!=64||next.At(x,z)!=(int)Terrain.Grass||
                next.Elevation[cell]!=TerrainElevation.Flat||next.Paths.At(x,z)!=0||
                ((packed[cell/2]>>((cell%2)*4))&15)!=0)return false;
        }
        return true;
    }
}
