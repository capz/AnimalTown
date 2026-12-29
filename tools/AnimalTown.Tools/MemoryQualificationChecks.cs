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
        TraceAndExport(root);
        Console.WriteLine("MEM1 checks passed for debug settings, managed staging, reservation lifetime, sparse samples and frozen packets.");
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
        Check(new DevConfig().Mem1Enabled&&!DevConfig.SessionOnly(DevConfig.Mem1Option),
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
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        Check(pressure.LastDenial==6&&pressure.ManagedRequestBytes==65560&&pressure.ManagedLargestBytes==63488,
            "The failed managed request must include the PPC array header.");
#endif
        Check(pressure.CanStageManagedArray(65536,65560)&&!pressure.CanStageManagedArray(65537,65560),
            "The largest eligible payload must fit an eight-byte aligned array.");
        Check(pressure.CanStageManagedArray(0,24)&&!pressure.CanStageManagedArray(1,24),
            "A managed-only sample still supports managed admission.");
        Check(!pressure.CanStageManagedArray(-1,65560)&&!pressure.CanStageManagedArray(int.MaxValue,65560),
            "Invalid array lengths must fail before alignment.");
        Check(!pressure.CanStageManagedArray(0,-1),
            "Invalid heap statistics cannot authorize optional staging.");
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        Check(pressure.LastDenial==5&&pressure.ManagedLargestBytes==-1,"Invalid contiguity must remain unknown.");
#endif
        pressure.Observe(4<<20,0,0,0);
        Check(pressure.ReservedBytes==0&&pressure.TryReserve(1<<20,0,false,out _),
            "Managed fragmentation must not reject an independently affordable native allocation.");
    }

    private static void Reservations()
    {
        var memory=new VisualMemoryPressure();
        Check(memory.TryReserve(int.MaxValue,0,true,out int huge)&&memory.SpendableBytes==0&&
            !memory.TryReserve(1,0,true,out int denied)&&denied==0&&memory.ReservedBytes==int.MaxValue,
            "Unsampled totals must never wrap or return a ticket on overflow.");
        memory.Cancel(huge);
        memory=new VisualMemoryPressure();
        memory.Observe(4<<20,0,0,0);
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
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        Check(memory.Denials==1&&memory.LastDenial==3&&memory.DeniedBytes==32,"Ticket exhaustion needs a distinct cause.");
#endif
        memory.Complete(tickets[0]);
        for(int i=1;i<tickets.Length;i++)memory.Cancel(tickets[i]);
        Check(memory.ReservedBytes==32&&memory.HasReservation(tickets[0])&&memory.RequiresObservation,
            "Completion must stay charged until a physical sample.");
        memory.Observe(VisualMemoryPressure.SafetyBytes+32,0,0,1);
        Check(!memory.HasReservation(tickets[0])&&memory.ReservedBytes==0&&memory.SpendableBytes==32,
            "The fresh sample must reconcile completed tickets exactly once.");
        bool rejected=false;
        try{memory.Cancel(tickets[0]);}catch(InvalidOperationException){rejected=true;}
        Check(rejected&&memory.ReservedBytes==0,"A late cancellation must not release another owner's charge.");
        Check(!memory.TryReserve(33,2,true,out _)&&memory.WaitingPeakBytes==33&&memory.RetryAt==0,
            "Budget pressure must request reclamation without allocator backoff.");
        memory.AllocationFailed(32,3);
        Check(!memory.TryReserve(32,4,true,out _),"An allocator refusal must enforce backoff.");
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        Check(memory.Denials==3&&memory.LastDenial==1,"Allocator backoff must remain distinct from admission failure.");
#endif
    }

    private static int[] Sample(int index)
    {
        int[] s=new int[ProfileMemoryTrace.SampleWords];
        s[0]=2;s[1]=3;s[2]=3<<20;s[4]=6<<20;s[7]=s[8]=26*65536;
        s[6]=index==2?63488:512*1024;s[9]=index==1?128*1024:2<<20;s[10]=(24<<20)-s[9];
        s[12]=-400000+250000*index;s[13]=10+index;s[14]=1;s[15]=s[2];
        s[17]=s[8]+16;s[18]=32+index;s[19]=s[8];s[3]=s[4]-s[17];
        s[16]=s[3]-s[2]-16*s[18];s[5]=s[16]+s[19];
        s[20]=2;s[21]=300;s[22]=200;s[23]=65560;
        s[24]=9;s[25]=s[26]=s[9]/2;s[34]=16560;s[35]=10;
        for(int i=0;i<10;i++){
            int owner=i+1,bytes=(10-i)*4096;
            s[36+2*owner]=s[37+2*owner]=bytes;
            s[60+2*i]=owner;s[61+2*i]=bytes;s[32]+=bytes;
        }
        s[33]=s[32];s[80]=16<<20;s[81]=2<<20;s[82]=13<<20;s[83]=8;
        s[90]=16384;s[91]=32768;s[92]=index==3?524288:0;s[99]=1+25*index;
        s[100]=index;s[101]=-1;
        return s;
    }

    private static void TraceAndExport(string root)
    {
        var trace=new ProfileMemoryTrace();
        trace.Reset();
        trace.Observe(new int[16]);
        var bad=Sample(0);bad[24]|=2;
        trace.Observe(bad);
        bad[14]++;bad[12]--;
        trace.Observe(bad);
        Check(trace.Data[1]==15&&trace.Data[2]==2,"Truncation, ledger overflow, epoch changes and invalid clock gaps must be flagged.");

        var samples=Enumerable.Range(0,5).Select(Sample).ToArray();
        trace.Reset();
        long before=GC.GetAllocatedBytesForCurrentThread();
        foreach(var sample in samples)trace.Observe(sample);
        Check(before==GC.GetAllocatedBytesForCurrentThread(),"Sparse observation allocated storage.");
        Check(trace.Data[0]==1&&trace.Data[1]==0&&trace.Data[2]==5&&trace.Data[3]==250000&&trace.Data[4]==14&&trace.Data[9]==36,
            "Duration below reserve must span unsigned clock wrap and reset must discard invalid samples.");
        for(int i=0;i<5;i++)
            Check(trace.Data.AsSpan(ProfileMemoryTrace.HeaderWords+i*ProfileMemoryTrace.SampleWords,ProfileMemoryTrace.SampleWords)
                .SequenceEqual(samples[i]),"Each extreme must retain its complete simultaneous observation.");

        var capture=new ProfileCapture(0x12345678);
        var wire=new int[16];
        const int count=ProfileQualificationExport.MemoryPacketCount;
        bool Write(int index)=>ProfileQualificationExport.WriteMemoryPacket(capture,trace,101,index,wire);
        Check(!Write(0),"Unfrozen captures must not export.");
        capture.Freeze();
        Check(!Write(-1)&&!Write(count)&&!ProfileQualificationExport.WriteMemoryPacket(capture,trace,101,0,new int[15]),
            "Invalid memory packet requests must fail.");
        Check(count*3==trace.Data.Length&&Write(0),"Packet count must cover the entire trace.");
        before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<count;i++)Check(Write(i),"Frozen memory packet failed.");
        Check(before==GC.GetAllocatedBytesForCurrentThread(),"Packet writing allocated storage.");
        Directory.CreateDirectory(Path.Combine(root,"out"));
        using var log=File.CreateText(Path.Combine(root,"out","mem1-fixture.log"));
        for(int i=0;i<count;i++){
            Check(Write(i)&&wire[0]==0x4148&&wire[1]==1&&wire[2]==0x5678&&wire[3]==0x1234&&wire[4]==101&&wire[5]==0&&
                wire[6]==i&&wire[7]==count&&wire[8]==3&&wire[15]==ProfileCapture.Crc(65535,wire,15),"Invalid packet header or CRC.");
            for(int j=0;j<3;j++)
                Check((wire[9+2*j]|wire[10+2*j]<<16)==trace.Data[3*i+j],"Payload word did not round-trip.");
            log.WriteLine("ANIMALTOWN MEM1 PACKET "+string.Join(" ",wire.Select(value=>value.ToString("x4"))));
        }
    }
}
