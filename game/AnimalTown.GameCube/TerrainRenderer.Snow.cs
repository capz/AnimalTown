using System;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Timing;

internal sealed partial class TerrainRenderer
{
    internal Action? ReconcileMemory;
    private bool ReserveSnowMemory(int bytes,long now,out int ticket)
    {
        ticket=0;if(Memory==null)return true;
        if(bytes>0&&Memory.RequiresObservation)ReconcileMemory?.Invoke();
        return Memory.TryReserve(bytes,now,true,out ticket);
    }
    private const int SnowMaskBytes=256*1024,SnowMaskPeakBytes=SnowMaskBytes+16*1024;
    private const int SnowStripBytes=136*1024,SnowStripRows=67;
    private bool snowMaskPrepared,snowMaskReady=true,snowHasWear;
    private SnowWear? snowMaskOwner;
    private Town? snowDemandTown;
    private SnowWear? snowDemandOwner;
    private int snowDemandRevision=-1,snowDemandTerrainRevision=-1,snowDemandMinZ=-1,snowDemandMaxZ=-1;
    private long snowRetryAt;
    private SnowEdges? snowEdges;
    private bool snowHasEdges;
    private int[]? snowTickets;
    private int snowTicketCount;
    private VisualMemoryPressure? snowTicketOwner;
    partial void RetireSnowGeometry();
    private int SnowNativeBytes()=>NativeShadows.Stats(14)+NativeShadows.Stats(15)+NativeShadows.Stats(17);
    private void CompleteSnowTicket(int ticket)
    {
        if(ticket==0||Memory==null)return;
        if(snowTicketOwner!=Memory){CancelSnowTickets();snowTicketOwner=Memory;}
        snowTickets??=new int[32];
        for(int i=0;i<snowTicketCount;)if(!Memory.HasReservation(snowTickets[i]))snowTickets[i]=snowTickets[--snowTicketCount];else i++;
        if(snowTicketCount==snowTickets.Length)throw new InvalidOperationException("Snow reservation budget exceeded");
        Memory.Complete(ticket);snowTickets[snowTicketCount++]=ticket;
    }
    private void CancelSnowTickets()
    {
        for(int i=0;i<snowTicketCount;i++)if(snowTicketOwner?.HasReservation(snowTickets![i])==true)snowTicketOwner.Cancel(snowTickets[i]);
        snowTickets=null;snowTicketCount=0;snowTicketOwner=null;
    }

    private bool SnowNeedsStorage(Town town,int minZ,int maxZ)
    {
        var snow=town.Traffic.Snow!;
        if(snowHasEdges)return true;
        // Match logical rows before native strip projection. GX clamps the
        // snow texture at town edges; the curved world does not wrap its dents.
        // Two rows include neighboring stamps, bilinear filtering and relief.
        int first=Math.Max(0,minZ-2),past=Math.Min(Town.Height,maxZ+2);
        if(snowDemandTown!=town||snowDemandOwner!=snow||snowDemandRevision!=snow.Revision||snowDemandTerrainRevision!=town.TerrainVersion||snowDemandMinZ!=first||snowDemandMaxZ!=past){
            snowDemandTown=town;snowDemandOwner=snow;snowDemandRevision=snow.Revision;snowDemandTerrainRevision=town.TerrainVersion;
            snowDemandMinZ=first;snowDemandMaxZ=past;snowHasWear=false;
            for(int z=first;z<past&&!snowHasWear;z++)for(int x=0;x<Town.Width;x++){
                int cell=z*Town.Width+x;
                if(((snow.Packed[cell/2]>>((cell%2)*4))&15)==0)continue;
                // Native stamp depth can spill from a changed terrain tile
                // onto eligible grass beside it. Keep that neighboring case.
                for(int dz=-1;dz<=1&&!snowHasWear;dz++)for(int dx=-1;dx<=1;dx++)
                    if(SnowWear.Covers(town,x+dx,z+dz)){snowHasWear=true;break;}
                if(snowHasWear)break;
            }
        }
        return snow.Winter&&(snowHasWear||snowHasEdges);
    }
    internal bool PrepareSnowForExit(Town town,float x,float z)
    {
        // The visible row interval follows the selected immutable geometry;
        // legacy stream selection is finalized by the first outdoor Prepare.
        if(!town.Traffic.Winter)return true;
        if(legacy||archive==null||!archive.Ready)return true;
        if(!archive.Presentable)return false;
        archive.GroundBounds(season==3?snowGroundMask:ulong.MaxValue,out int minZ,out int maxZ);
        return PrepareSnowMask(town,x,z,minZ,maxZ);
    }
    internal bool ReleaseSnowMask(Town town,bool retireGeometry=true)
    {
        town.Traffic.Snow?.ReleaseRecoveryStamps();
        if(retireGeometry){
            RetireSnowGeometry();snowEdges=null;snowHasEdges=false;
            snowDemandTown=null;snowDemandOwner=null;snowDemandRevision=snowDemandTerrainRevision=-1;snowRetryAt=0;
            CancelSnowTickets();
        }
        if(!snowMaskPrepared&&SnowNativeBytes()==0){
            snowMaskOwner?.ReleaseMaskChanges();snowMaskOwner=null;snowMaskReady=true;return true;
        }
        bool released=NativeShadows.Snow(null,null,null,null,null,0,0,0,-1,0,0,0,0,-1,-1)==1;
        if(released){snowMaskPrepared=false;snowMaskReady=true;snowMaskOwner?.ReleaseMaskChanges();snowMaskOwner=null;}
        else snowMaskReady=false;
        return released;
    }
    private bool PrepareSnowMask(Town town,float x,float z,int minZ,int maxZ)
    {
        minZ=Math.Max(0,minZ);maxZ=Math.Min(Town.Height,maxZ);
        if(!town.Traffic.Winter||minZ>=maxZ)return ReleaseSnowMask(town);
        var snow=town.Traffic.Snow!;
        // Native revisions belong to one SnowWear owner. Different towns can
        // have equal revisions; retire the previous snapshot before switching.
        if(snowMaskOwner!=snow){
            if((snowMaskPrepared||SnowNativeBytes()!=0)&&!ReleaseSnowMask(town,false))return false;
            snow.ReleaseMaskChanges();snowMaskOwner=snow;
        }
        // A far dent may exist inside the native strip's spare rows. Bypass
        // native creation entirely for a fresh visible region, so a zero-byte
        // scene never waits for a mask reservation it cannot actually use.
        if(!SnowNeedsStorage(town,minZ,maxZ))return ReleaseSnowMask(town,false);
        long now=Clock.Timestamp;
        if(now<snowRetryAt){snowMaskReady=false;return false;}
        // Match native's 512x272 strip: 67 logical rows after its publication
        // gutter cover normal 64-row terrain selections and both guards.
        // Wider demands still use the 256 KiB fallback. An existing strip can
        // grow or shrink, so an existing mask alone cannot bypass admission.
        // Smooth transitions resume automatically after temporary memory pressure.
        int near=Math.Max(0,minZ-1),far=maxZ+1;
        int desiredBytes=far-near<=SnowStripRows?SnowStripBytes:SnowMaskBytes,currentBytes=NativeShadows.Stats(14);
        bool preview=Memory?.UnderPressure!=true;
        int guard=SnowMaskPeakBytes-SnowMaskBytes;
        int nativeBefore=SnowNativeBytes();
        int requestedBytes=desiredBytes!=currentBytes?Math.Max(0,desiredBytes-currentBytes)+guard:0;
        if(preview&&NativeShadows.Stats(15)==0)requestedBytes=Math.Max(requestedBytes,guard);
        int ticket=0;
        if(requestedBytes>0&&!ReserveSnowMemory(requestedBytes,now,out ticket)){
            snowMaskReady=false;return false;
        }
        if(requestedBytes>0)preview=Memory?.UnderPressure!=true;
        try{
            int focus=-1,elapsedMs=0;
            if(!preview)snow.ReleaseRecoveryStamps();
            if(preview){
                int tileX=Math.Max(0,Math.Min(Town.Width-1,(int)Math.Floor(x)));
                int tileZ=Math.Max(0,Math.Min(Town.Height-1,(int)Math.Floor(z)));
                focus=tileZ*Town.Width+tileX;elapsedMs=unchecked((int)(now/1000));
            }
            snowMaskPrepared=true;
            int revision=snow.Revision;
            long maskAt=FrameProfile.Start();
            int restored=NativeShadows.Snow(snow.Packed,town.Tiles,snowEdges?.Levels??town.Elevation,preview?snow.RecoveryStamps:null,
                snow.MaskChanges,revision,snowEdges?.Revision??town.TerrainVersion,1,focus,elapsedMs,snow.SnowfallTicks,minZ,maxZ,
                snow.MaskChangeBaseRevision,snow.MaskChangeCount);
            FrameProfile.SlowUpdate("snow_mask",maskAt,threshold:15000);
            if(restored!=1)
                throw new InvalidOperationException("Native snow coverage allocation or publication rejected");
            // Rejections/backoff retain the complete journal. Acknowledgement
            // only follows a published snapshot, including offscreen changes.
            snow.AcknowledgeMaskChanges(revision);
            // A dent elsewhere in town can make the conservative request
            // unnecessary for these streamed rows. Avoid forcing a new system
            // allocator sample when the native owner gained no storage.
            if(SnowNativeBytes()>nativeBefore)CompleteSnowTicket(ticket);
            else Memory?.Cancel(ticket);
            ticket=0;
            snowMaskReady=true;return true;
        }catch(Exception error){
            Memory?.Cancel(ticket);
            if(requestedBytes>0)Memory?.AllocationFailed(requestedBytes,now);
            snowRetryAt=now+VisualMemoryPressure.FailureBackoffUs;snowMaskReady=false;
            DebugOverlay.WriteLine("ANIMALTOWN SNOW RESTORE RETRY "+error.Message);return false;
        }
    }
    private bool SuspendSnowMask()
    {
        // Authoritative dents and their sparse recovery clocks remain in town
        // state; only native streamed coverage and preview buffers are retired.
        int before=SnowNativeBytes();
        if(before==0&&snowEdges==null&&snowTicketCount==0)return true;
        var town=cachedTown??snowDemandTown;if(town==null)return false;
        bool released=ReleaseSnowMask(town);
        if(released)DebugOverlay.WriteLine("ANIMALTOWN SNOW SUSPENDED reclaimed bytes "+
            Math.Max(0,before-SnowNativeBytes()));
        return released;
    }
}
