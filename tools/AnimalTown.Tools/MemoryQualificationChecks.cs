using System.Reflection;
using AnimalTown;

internal static class MemoryQualificationChecks
{
    private static void Check(bool valid,string message)
    {
        if(!valid)throw new InvalidDataException("MEM1 check failed. "+message);
    }

    internal static void Run(string root)
    {
        Settings();
        Admission();
        Reservations();
        RefreshAndRetry();
        Console.WriteLine("MEM1 checks passed for debug settings, managed staging, reservation lifetime, reserve recovery and failure delivery.");
    }

    private static void Settings()
    {
        static void Rehash(byte[] record)
        {
            uint hash=2166136261;
            for(int i=0;i<record.Length-4;i++)hash=unchecked((hash^record[i])*16777619);
            for(int i=0;i<4;i++)record[record.Length-4+i]=(byte)(hash>>(8*i));
        }
        static void Reject(byte[] record)
        {
            try{DevConfig.Decode(record);}
            catch(IOException){return;}
            Check(false,"Invalid dev config accepted.");
        }
        Check(new DevConfig().Mem1Enabled,
            "MEM1 should be enabled by default and persist across sessions.");
        for(int version=1;version<=9;version++){
            var old=new byte[version==1?36:version<6?40:version<9?44:48];
            old[0]=65;old[1]=84;old[2]=68;old[3]=(byte)version;
            Rehash(old);
            Check(DevConfig.Decode(old).Mem1Enabled,"Older debug records must enable MEM1.");
        }
        for(int flags=0;flags<8;flags++)
        for(int level=0;level<=3;level++){
            var settings=new DevConfig{TextureFreeTrees=(flags&1)!=0,TextureFreeBuildings=(flags&2)!=0,
                EnableCliffVisibility=(flags&4)!=0,TexturePreloadLevel=level};
            settings.Values[DevConfig.SnowEnabledIndex]=0;
            var legacy=settings.Encode();
            int version=level!=0?14:flags>=4?13:flags>=2?12:flags!=0?11:10;
            Check(legacy[3]==version&&DevConfig.Decode(legacy).Mem1Enabled&&settings.Mem1Label=="MEM1 optimizations: On",
                "Enabled MEM1 must preserve each prior debug record format.");
            settings.Adjust(DevConfig.Mem1Option,-1);
            var disabled=settings.Encode();
            Check(disabled.Length==52&&disabled[3]==15&&disabled[46]==1&&disabled[47]==0,
                "The MEM1 opt-out must use byte 46 of v15.");
            var restored=DevConfig.Decode(disabled);
            Check(!restored.Mem1Enabled&&restored.Mem1Label=="MEM1 optimizations: Off"&&restored.Encode().SequenceEqual(disabled),
                "Disabled MEM1 must round-trip.");
            restored.Adjust(DevConfig.Mem1Option,1);
            Check(restored.Encode().SequenceEqual(legacy),"Re-enabling MEM1 must restore the exact original record.");
        }
        var off=new DevConfig{Mem1Enabled=false}.Encode();
        Reject(off[..48]);
        off[46]=0;
        Reject(off); // Changed preference without a new checksum.
        Rehash(off);
        Check(DevConfig.Decode(off).Encode().SequenceEqual(new DevConfig().Encode()),"A clear opt-out must restore defaults.");
        foreach(var (index,value) in new[]{(3,16),(45,4),(46,2),(47,1)}){
            var invalid=(byte[])off.Clone();
            invalid[index]=(byte)value;
            Rehash(invalid);
            Reject(invalid);
        }
        off[3]=14;off[46]=1;
        Rehash(off);
        Reject(off); // Byte 46 remains padding on v14 cards.
    }

    private static void Admission()
    {
        var pressure=new VisualMemoryPressure();
        Check(!pressure.CanStageManagedArray(65536,63488),"Fragmented ordinary space cannot use save-only bytes.");
        Check(pressure.CanStageManagedArray(65536,65560)&&!pressure.CanStageManagedArray(65537,65560),
            "The largest eligible payload must fit an eight-byte aligned array.");
        Check(pressure.CanStageManagedArray(0,24)&&!pressure.CanStageManagedArray(1,24),
            "A managed-only sample still supports managed admission.");
        Check(!pressure.CanStageManagedArray(-1,65560)&&!pressure.CanStageManagedArray(int.MaxValue,65560),
            "Invalid array lengths must fail before alignment.");
        Check(!pressure.CanStageManagedArray(0,-1),
            "Invalid heap statistics cannot authorize optional staging.");
        pressure.Observe(4<<20,0,0);
        Check(pressure.ReservedBytes==0&&pressure.TryReserve(1<<20,0,false,out _),
            "Managed fragmentation must not reject an independently affordable native allocation.");
    }

    private static void Reservations()
    {
        var memory=new VisualMemoryPressure();
        Check(!memory.TryReserve(1,0,false,out int denied)&&denied==0&&memory.SpendableBytes==0,
            "An unavailable allocator cannot grant a speculative ticket.");
        memory.Observe(int.MaxValue,0,0);
        Check(!memory.TryReserve(int.MaxValue,0,true,out denied)&&denied==0&&memory.ReservedBytes==0,
            "A widened grant cannot wrap past the reserve.");
        memory=new VisualMemoryPressure();
        memory.Observe(4<<20,0,0);
        var tickets=new int[32];
        Check(memory.TryReserve(32,0,false,out tickets[0]),"Initial reservation failed.");
        // Force one full ticket cycle while an old request remains in flight.
        typeof(VisualMemoryPressure).GetField("nextTicket",BindingFlags.Instance|BindingFlags.NonPublic)!
            .SetValue(memory,int.MaxValue);
        for(int i=1;i<tickets.Length;i++)Check(memory.TryReserve(32,0,false,out tickets[i]),"Unexpected ticket exhaustion.");
        Check(tickets[1]==int.MaxValue&&tickets.Distinct().Count()==32&&!tickets.Contains(0),
            "Wrapped tickets must skip outstanding owners.");
        Check(!memory.TryReserve(32,0,true,out int refused)&&refused==0&&memory.ReservedBytes==1024,
            "Slot exhaustion must preserve all existing charges.");
        memory.Complete(tickets[0]);
        for(int i=1;i<tickets.Length;i++)memory.Cancel(tickets[i]);
        Check(memory.ReservedBytes==32&&memory.HasReservation(tickets[0])&&memory.RequiresObservation,
            "Completion must stay charged until a physical sample.");
        memory.Observe(VisualMemoryPressure.ReserveBytes+32,0,1);
        Check(!memory.HasReservation(tickets[0])&&memory.ReservedBytes==0&&memory.SpendableBytes==32,
            "The fresh sample must reconcile completed tickets exactly once.");
        bool rejected=false;
        try{memory.Cancel(tickets[0]);}catch(InvalidOperationException){rejected=true;}
        Check(rejected&&memory.ReservedBytes==0,"A late cancellation must not release another owner's charge.");
        Check(!memory.TryReserve(33,2,true,out _)&&memory.WaitingPeakBytes==33&&memory.RetryAt==0,
            "Budget pressure must request reclamation without allocator backoff.");
        memory.AllocationFailed(32,3);
        Check(!memory.TryReserve(32,4,true,out _),"An allocator refusal must enforce backoff.");
    }

    private static void RefreshAndRetry()
    {
        const int grant=128*1024,floor=819200;
        int free=floor+grant-1,failed=0;
        VisualMemoryPressure? policy=null;
        policy=new VisualMemoryPressure(now=>{policy!.Observe(free,failed,now);failed=0;});
        Check(!policy.TryReserve(grant,1,true,out int denied)&&denied==0&&policy.ReservedBytes==0,
            "A one-byte shortfall must leave no orphan commitment.");
        free++;
        Check(policy.TryReserve(grant,2,true,out int ticket)&&policy.SpendableBytes==0,
            "An exact-fit grant must succeed immediately after reclamation.");
        policy.Complete(ticket);
        free=-1;
        Check(!policy.TryReserve(grant,3,true,out denied)&&denied==0&&policy.HasReservation(ticket)&&
            policy.RequiresObservation&&!policy.Available,"Unavailable reads must retain completed debt.");
        free=floor+grant*2;
        Check(policy.TryReserve(grant,4,true,out int first)&&!policy.HasReservation(ticket)&&
            policy.SpendableBytes==grant,"Fresh reads must only charge outstanding work.");
        Check(policy.TryReserve(grant,5,true,out int second)&&policy.SpendableBytes==0,
            "Concurrent grants may consume the exact available headroom.");
        failed=grant;
        Check(policy.ReservationFailed(second,6)&&policy.ReservationFailed(first,7)&&
            policy.RetryAt==6+VisualMemoryPressure.FailureBackoffUs,"A pending failure must reach both affected owners exactly once.");
        policy.Cancel(first);policy.Cancel(second);
        Check(!policy.TryReserve(grant,8,true,out denied)&&denied==0&&
            policy.TryReserve(grant,policy.RetryAt,true,out ticket),"A failed allocation must be retryable after backoff.");
        policy.Cancel(ticket);
    }
}
