using AnimalTown;

internal static class TerrainStreamChecks
{
    public static void Run()
    {
        bool wasWide=RenderView.AspectRatio>1.5f;
        try{
            foreach(bool wide in new[]{false,true}){
                RenderView.SetWidescreen(wide);
                var stream=new TerrainStream();
                int highWater=TerrainStream.InitialCapacity;
                // Cross the diagonal and reverse at half-metre bucket centers.
                // The one-row guard no longer fills all 256 slots.
                foreach(var (x,z) in new[]{
                    (30.25f,42.25f),(31.75f,43.75f),(30.25f,42.25f),
                    (32.25f,38.75f),(32.25f,39.25f),(32.25f,39.75f),(32.25f,40.25f),
                    (32.25f,39.75f),(32.25f,39.25f),(32.25f,38.75f)}){
                    stream.Prepare(x,z);
                    highWater=Math.Max(highWater,stream.WantedCount);
                    Check(stream.WantedCount>stream.VisibleCount&&stream.WantedCount<=(wide?180:144),"prefetch limit");
                    for(int i=0;stream.BuildSlot>=0;i++){
                        Check(i<TerrainStream.Capacity,"stream did not settle");
                        stream.Complete();
                        stream.Prepare(x,z);
                    }
                    Check(stream.Ready&&stream.Presentable&&stream.MissingWanted==0,"incomplete view");
                    Check(stream.Count<=highWater,"cache grew beyond simultaneous demand");
                    CheckCoverage(stream,x,z);
                    if(wide&&z==39.75f){
                        // Keep the near guard on both passes through this row.
                        var slots=new HashSet<(int,int)>();
                        for(int i=0;i<stream.Count;i++)slots.Add((stream.X[i],stream.Z[i]));
                        Check(slots.Count==stream.Count,"duplicate cache slot");
                        Check(slots.Contains((16,52))&&slots.Contains((40,52)),"late prefetch discarded");
                        Check(!slots.Contains((-48,-20))&&!slots.Contains((104,-20)),"distant prefetch retained");
                    }
                }
            }
            CheckWidescreenResidency();
        }finally{RenderView.SetWidescreen(wasWide);}
        Console.WriteLine("Terrain stream checks passed for 4:3 and 16:9 movement, reversals, coverage and bounded prefetch");
    }

    private static void CheckWidescreenResidency()
    {
        RenderView.SetWidescreen(true);
        var stream=new TerrainStream(compactPrefetch:true);
        int peak=0;
        // Cover every half-metre offset within an 8 x 4 section, including
        // repeated turns. Jump far enough to force recycling on the way back.
        foreach(int start in new[]{32,96,32})
        for(int row=0;row<8;row++)for(int column=0;column<16;column++){
            float x=start+((row&1)==0?column:15-column)*.5f+.25f,z=36+row*.5f+.25f;
            stream.Prepare(x,z);
            peak=Math.Max(peak,stream.WantedCount);
            for(int i=0;stream.BuildSlot>=0;i++){
                Check(i<TerrainStream.Capacity,"compact stream did not settle");
                int slot=stream.BuildSlot;
                stream.Hold();stream.Prepare(x,z);
                Check(stream.BuildSlot==slot&&!stream.Visible[slot],"partial mesh published");
                stream.Complete();stream.Prepare(x,z);
            }
            Check(stream.Ready&&stream.Presentable&&stream.MissingWanted==0,"compact view incomplete");
            Check(stream.WantedCount>stream.VisibleCount&&stream.Count<=peak&&peak<=185,"widescreen mesh budget");
            CheckCoverage(stream,x,z);
        }
    }

    // Test the camera against each section directly, independently of the
    // stream's row widths and the order in which it admits prefetch requests.
    private static void CheckCoverage(TerrainStream stream,float x,float z)
    {
        var visible=new HashSet<(int,int)>();
        for(int i=0;i<stream.Count;i++)
            if(stream.Visible[i])Check(visible.Add((stream.X[i],stream.Z[i])),"duplicate visible section");
        Check(visible.Count==stream.VisibleCount,"missing visible section");
        var motion=new CylinderMotion(z);
        const float guard=TerrainSectionBounds.SideGuard;
        const int width=TerrainStream.Width,height=TerrainStream.Height;
        int firstRow=(int)Math.Floor((z-TerrainTiles.GroundRowsAhead)/height)*height;
        int firstColumn=(int)Math.Floor((x-CylinderWorld.ViewHalfWidth)/width)*width;
        for(int top=firstRow;top<=z+TerrainTiles.GroundRowsBehind;top+=height){
            var center=stream.CylinderRows.At(top+TerrainStream.Height/2,1);
            motion.Point(center.Y,center.Z,out float y,out float depth);
            if(!RenderView.TerrainHorizon(y,depth,TerrainStream.HorizonRadius,z))continue;
            var bounds=new TerrainSectionBounds(stream.CylinderRows,motion,top,z);
            for(int left=firstColumn;left<=x+CylinderWorld.ViewHalfWidth;left+=width){
                if(RenderView.Box(left-guard,bounds.MinY,bounds.MinZ,left+width+guard,bounds.MaxY,bounds.MaxZ,x,z))
                    Check(visible.Contains((left,top)),"visible section lost to prefetch");
            }
        }
    }

    private static void Check(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException("Terrain stream: "+message);
    }
}
