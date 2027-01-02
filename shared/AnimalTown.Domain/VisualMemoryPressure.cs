namespace AnimalTown;

// System headroom includes every native owner, rather than adding overlapping
// model/texture budget charges. Free bytes do not promise a contiguous allocation.
public sealed class VisualMemoryPressure
{
    public const int LowBytes=1536*1024,HighBytes=2560*1024,SafetyBytes=256*1024,ReserveBytes=800*1024;
    public const long FailureBackoffUs=1000000,RecoveryGraceUs=3000000;
    public bool UnderPressure {get;private set;}
    public bool Available {get;private set;}
    public int FreeBytes {get;private set;}
    private readonly Action<long>? refresh;
    public VisualMemoryPressure(Action<long>? refresh=null){this.refresh=refresh;}
    public int FailedRequestBytes {get;private set;}
    public long RetryAt {get;private set;}
    private long recoveredAt=-1;
    private readonly int[] tickets=new int[32],reservations=new int[32];
    private readonly bool[] completed=new bool[32],failed=new bool[32];
    private int nextTicket=1;
    private bool ticketsWrapped;
    private int waitingPeak,foregroundPeak;
    private long waitingUntil,foregroundUntil;
    public int ReservedBytes {get;private set;}
    public int WaitingPeakBytes=>waitingPeak;
    public int SpendableBytes=>Available?(int)Math.Max(0L,(long)FreeBytes-ReserveBytes-ReservedBytes):0;
    // A low watermark alone is normal on console and does not imply a stall.
    public int BlockedBytes(long now)=>now<foregroundUntil&&foregroundPeak>SpendableBytes?foregroundPeak:now<RetryAt?FailedRequestBytes:0;
    public bool RequiresObservation {get;private set;}=true;
    public void RequestObservation()=>RequiresObservation=true;
    public void Observe(int freeBytes,int failedRequestBytes,long now)
    {
        if(failedRequestBytes>0){
            // A native failure can precede an async owner's exception. Each
            // open ticket keeps its evidence until that owner drains it.
            for(int i=0;i<tickets.Length;i++)if(tickets[i]!=0&&!completed[i])failed[i]=true;
            AllocationFailed(failedRequestBytes,now);
        }
        Available=freeBytes>=0;
        if(!Available){FreeBytes=0;RequiresObservation=true;recoveredAt=-1;return;}
        // Completed charges remain committed until a successful fresh read
        // includes their published allocations in the physical free space.
        for(int i=0;i<tickets.Length;i++)if(completed[i])Release(i);
        RequiresObservation=false;FreeBytes=freeBytes;
        if(now>=waitingUntil||waitingPeak<=SpendableBytes)waitingPeak=0;
        if(now>=foregroundUntil||foregroundPeak<=SpendableBytes)foregroundPeak=0;
        if(FreeBytes<LowBytes){UnderPressure=true;recoveredAt=-1;}
        else if(UnderPressure&&FreeBytes>=HighBytes&&now>=RetryAt&&waitingPeak==0){
            if(recoveredAt<0)recoveredAt=now;
            if(now-recoveredAt>=RecoveryGraceUs){UnderPressure=false;recoveredAt=-1;}
        }else recoveredAt=-1;
    }
    public bool ReservationFailed(int ticket,long now)
    {
        if(ticket==0)return false;
        refresh?.Invoke(now);
        for(int i=0;i<tickets.Length;i++)if(tickets[i]==ticket)return failed[i];
        return false;
    }
    // A PPC byte[] needs the pinned 24-byte DndArray header and 8-byte
    // alignment. The allocator already excludes block headers and save space.
    // This is a gate for optional reads, never a native reservation or a
    // guarantee against intervening managed allocations on the executor.
    public bool CanStageManagedArray(int length,int largestOrdinary)
    {
        return length>=0&&largestOrdinary>=0&&(((long)length+31)&~7L)<=largestOrdinary;
    }
    public bool CanAdmit(int bytes,long now,bool essential=false)
    {
        if(bytes<0)throw new ArgumentOutOfRangeException("bytes");
        if(bytes==0)return true;
        if(!Available)return false;
        if(now<RetryAt)return false;
        return bytes<=SpendableBytes&&(essential||!UnderPressure);
    }
    // Owners can reject a request before reaching the allocator.
    public void AllocationFailed(int requestedBytes,long now)
    {
        if(requestedBytes<0)throw new ArgumentOutOfRangeException("requestedBytes");
        FailedRequestBytes=requestedBytes;RetryAt=now+FailureBackoffUs;UnderPressure=true;recoveredAt=-1;RequiresObservation=true;
    }
    // Background package planning can request eviction, but its overlap
    // estimate is neither a ticket nor the cost of the visible loading stage.
    public void RequestReclamation(int bytes,long now)
    {
        if(bytes<=0||now<RetryAt||bytes<=SpendableBytes)return;
        if(bytes>waitingPeak)RequiresObservation=true;
        UnderPressure=true;recoveredAt=-1;waitingPeak=Math.Max(waitingPeak,bytes);waitingUntil=now+FailureBackoffUs;
    }
    public bool TryReserve(int bytes,long now,bool essential,out int ticket)
    {
        ticket=0;
        // Recheck the allocator at large grants, startup and after completion.
        // CanAdmit alone is a cheap planning query and never grants a ticket.
        if(bytes>0&&(RequiresObservation||bytes>=64*1024))refresh?.Invoke(now);
        if(!CanAdmit(bytes,now,essential)){
            // An essential restore can need reclamation while total free is
            // still above the ordinary low watermark. Do not invent a malloc
            // failure/backoff; let eligible owners retire immediately.
            if(essential&&bytes>0&&now>=RetryAt){
                RequestReclamation(bytes,now);
                foregroundPeak=Math.Max(foregroundPeak,bytes);foregroundUntil=now+FailureBackoffUs;
            }
            return false;
        }
        if(bytes==0)return true;
        if((long)bytes+ReservedBytes>int.MaxValue)return false;
        for(int i=0;i<tickets.Length;i++)if(tickets[i]==0){
            int id=nextTicket;
            if(id==int.MaxValue){ticketsWrapped=true;nextTicket=1;}else nextTicket=id+1;
            // A wrapped sequence must never alias an older outstanding owner.
            if(ticketsWrapped)while(HasReservation(nextTicket))nextTicket=nextTicket==int.MaxValue?1:nextTicket+1;
            tickets[i]=id;reservations[i]=bytes;completed[i]=false;ReservedBytes+=bytes;ticket=id;return true;
        }
        return false;
    }
    public bool HasReservation(int ticket)
    {if(ticket==0)return false;for(int i=0;i<tickets.Length;i++)if(tickets[i]==ticket)return true;return false;}
    public void Complete(int ticket)
    {
        if(ticket==0)return;
        for(int i=0;i<tickets.Length;i++)if(tickets[i]==ticket){completed[i]=true;RequiresObservation=true;return;}
        throw new InvalidOperationException("Unknown memory reservation");
    }
    public void Cancel(int ticket)
    {
        if(ticket==0)return;
        for(int i=0;i<tickets.Length;i++)if(tickets[i]==ticket){Release(i);return;}
        throw new InvalidOperationException("Unknown memory reservation");
    }
    private void Release(int slot)
    {
        ReservedBytes-=reservations[slot];tickets[slot]=reservations[slot]=0;completed[slot]=failed[slot]=false;
    }
}
