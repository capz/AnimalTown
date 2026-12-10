using System;
using AnimalTown;
using Dolphin.Memory;
using Dolphin.Timing;

internal sealed partial class TerrainArchive
{
    internal bool Regional;
    private readonly bool[] prepared=new bool[TerrainArchivePlan.Count],regionWanted=new bool[TerrainArchivePlan.Count];
    private readonly uint[] regionUse=new uint[TerrainArchivePlan.Count];
    private uint useStamp;
    private int region=-1,regionPhase,archiveCursor,regionTicket,regionCancelReason;
    private const int CancelRegionPhase=-1;
    private const int PreemptedGuard=1,AbandonedGuard=2;
    private bool initialReady,regionBudgetBlocked;
    internal const int RegionPeakBytes=384*1024;
    internal int RegionsBuilt {get;private set;}
    internal int RegionsEvicted {get;private set;}
    internal int RegionWorkSteps {get;private set;}
    internal int RegionCancelled {get;private set;}
    internal int GuardPreemptions {get;private set;}
    internal int GuardAbandoned {get;private set;}
    internal bool InitialReady=>!Regional?Presentable:initialReady&&Presentable;
    internal bool InitialPrepared=>initialReady;
    internal int GuardCount=>selection.Count;
    internal int GuardSection(int index)=>selection.Sections[index];
    internal bool DrawableRegion(int section)=>drawable[section];
    private bool RegionGuardReady
    {
        get{if(regionBudgetBlocked)return true;for(int i=0;i<selection.Count;i++)if(!prepared[selection.Sections[i]])return false;return true;}
    }
    private void RequestRegionCancellation(int reason)
    {
        if(region<0||regionPhase==CancelRegionPhase)return;
        regionCancelReason=reason;regionPhase=CancelRegionPhase;
    }
    private bool CancelRegion(int reason=0)
    {
        if(!Regional)return true;
        // A cancelled DMA must finish draining even if a later camera change
        // wants this unpublished region again. Reuse the phase field as the
        // latch; no extra owner or preparation buffer is needed.
        RequestRegionCancellation(reason);
        int rc=NativeTerrain.CancelRegion();if(rc==0){Aram.WakeTransfers();return false;}
        if(rc<0)throw new InvalidOperationException("Regional terrain cancellation: "+rc);
        if(region>=0){
            RegionCancelled++;
            if(regionCancelReason==PreemptedGuard)GuardPreemptions++;
            else if(regionCancelReason==AbandonedGuard)GuardAbandoned++;
        }
        regionCancelReason=0;
        // The reusable workspace survives cancellation. Retain its allocation
        // debt until a fresh physical sample, even though no region publishes.
        Memory?.Complete(regionTicket);regionTicket=0;region=-1;regionPhase=archiveCursor=half=0;building=false;return true;
    }
    private bool EvictRegion()
    {
        int candidate=-1;uint oldest=uint.MaxValue;
        for(int i=0;i<prepared.Length;i++)if(prepared[i]&&!regionWanted[i]&&regionUse[i]<=oldest){
            candidate=i;oldest=regionUse[i];
        }
        if(candidate<0)return false;
        // A transfer finishing after a reversal can temporarily pin an old
        // page. Give another victim priority on the next bounded opportunity.
        if(NativeTerrain.DropRegion(candidate)!=1){regionUse[candidate]=useStamp;return false;}
        prepared[candidate]=bound[candidate]=false;first[candidate]=count[candidate]=triangles[candidate]=0;RegionsEvicted++;return true;
    }
    private int NextRegion()
    {
        for(int i=0;i<drawSelection.Count;i++){int s=drawSelection.Sections[i];if(!prepared[s])return s;}
        if(!regionBudgetBlocked)for(int i=0;i<selection.Count;i++){int s=selection.Sections[i];if(!prepared[s])return s;}
        return -1;
    }
    private bool BakeRegion(GameState state,TerrainRenderer owner,FloorStrips staging,byte[] data)
    {
        if(!TryInitialize()||CacheSuspended)return false;
        if(region>=0&&(regionPhase==CancelRegionPhase||!regionWanted[region])){if(!CancelRegion(AbandonedGuard))return false;return true;}
        if(region<0){
            int next=NextRegion();if(next<0)return false;
            long now=Clock.Timestamp;if(now<retryAt)return false;
            int peak=NativeTerrain.Stat(16)>0?AllocationGuardBytes:RegionPeakBytes;
            // This small margin is necessary for uninterrupted movement, even
            // below the low watermark. Only cold workspace creation yields
            // to a larger foreground request; warm metadata must keep moving.
            if(Memory!=null){
                if(peak>AllocationGuardBytes&&!drawable[next]&&Memory.WaitingPeakBytes>peak)return false;
                if(!Memory.TryReserve(peak,now,true,out regionTicket))return false;
            }
            int rc=NativeTerrain.BeginRegion(next);
            if(rc!=1){
                Memory?.Cancel(regionTicket);regionTicket=0;
                if(rc==-4&&EvictRegion())return true;
                if(rc==-4&&!drawable[next]){regionBudgetBlocked=true;return false;}
                if(rc==-2){Memory?.AllocationFailed(RegionPeakBytes,now);retryAt=now+250000;return false;}
                if(rc==-4)return false;
                throw new InvalidOperationException("Begin terrain region: "+rc);
            }
            region=next;regionPhase=archiveCursor=half=0;building=false;
            scratch??=owner.CreateArchiveSection();return true;
        }
        if(regionPhase==0){
            if(!building){scratch!.Begin(state,TerrainArchivePlan.X(region),TerrainArchivePlan.Z(region)+half*TerrainStream.Height,owner.Rows);building=true;}
            if(!scratch!.Advance(state,owner,staging,data))return true;
            regionPhase=1;archiveCursor=0;return true;
        }
        if(regionPhase==1){
            if(!scratch!.ArchiveStep(region,ref archiveCursor))return true;
            building=false;if(++half<2)regionPhase=0;else regionPhase=2;return true;
        }
        int result=NativeTerrain.Complete(region);
        if(result==0){Aram.WakeTransfers();return false;}
        if(result==2)return true;
        if(result==-4){
            if(EvictRegion())return true;
            if(!drawable[region]){regionBudgetBlocked=true;return CancelRegion(AbandonedGuard);}
            return false;
        }
        if(result<0){
            int failed=result;if(!CancelRegion())return false;
            if(failed==-2){Memory?.AllocationFailed(RegionPeakBytes,Clock.Timestamp);retryAt=Clock.Timestamp+250000;return false;}
            throw new InvalidOperationException("Publish terrain region: "+failed);
        }
        first[region]=NativeTerrain.Info(region,0);count[region]=NativeTerrain.Info(region,1);triangles[region]=NativeTerrain.Info(region,2);
        prepared[region]=true;bound[region]=false;RegionsBuilt++;
        // Keep the scheduling signal current between publication and the next
        // selection pass. Empty regions need no MEM1 binding opportunity.
        if(drawable[region]){
            if(missingPreparedDrawCount>0)missingPreparedDrawCount--;
            if(count[region]>0)requiredUnboundDrawCount++;
            else bound[region]=true;
        }
        Memory?.Complete(regionTicket);regionTicket=0;region=-1;regionPhase=archiveCursor=half=0;
        // A newly prepared page needs the same normal DMA/cache selection;
        // geometry remains invisible until every required part is bound.
        revision=drawRevision=-1;selecting=true;return true;
    }
    internal void PumpRegions(GameState state,TerrainRenderer owner,FloorStrips staging,byte[] data,long deadline,int maximumSteps=64,bool stopForRequiredBinding=false)
    {
        if(!Regional)return;
        int builtAtEntry=RegionsBuilt;
        for(int step=0;step<maximumSteps&&Clock.Timestamp<deadline;step++){
            if(!BakeRegion(state,owner,staging,data))break;
            RegionWorkSteps++;owner.RecordRegionStage();
            // Return the unused grant to binding as soon as required payload
            // publishes, before another speculative construction can spend it.
            if(stopForRequiredBinding&&RegionsBuilt!=builtAtEntry&&RequiredBindingsPending)break;
        }
        if(!initialReady&&presentable&&RegionGuardReady&&!selecting){
            initialReady=true;
            Dolphin.Diagnostics.DebugOverlay.WriteLine("ANIMALTOWN TERRAIN REGIONS READY regions "+RegionsBuilt+" / "+TerrainArchivePlan.Count+
                " archive bytes "+NativeTerrain.Stat(5)+" cache bytes "+NativeTerrain.Stat(8));
        }
    }
}
