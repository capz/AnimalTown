namespace AnimalTown;

// Explicitly admitted, bounded rolling capture. 64-byte records; no objects or
// formatted strings are created by Record. Counters remain useful without it.
public sealed partial class ProfileCapture
{
    public const int Capacity=240,WordsPerFrame=16,ReservedBytes=20480;
    public const int FineBins=512,FineBinWidthMicroseconds=250,QualificationWords=32;
    public const uint IntervalsAvailable=1,HeapAvailable=2,Mem1Available=4,RetracesAvailable=8,OnlineAvailable=16,ServiceAvailable=32,AllocationWindowAvailable=64,PresentationsAvailable=128;
    public const uint GameplayPresentations=0x10000,SetupPresentations=0x20000;
    public const uint InvalidClock=1,CounterOverflow=2,InvalidHeap=4,HeapChanged=8,InvalidRetraces=16,InvalidScope=32,InvalidIdentity=64,InvalidNetwork=128,MixedPresentationPhases=256,UnrecordedPresentations=512;
    public readonly uint[] Words=new uint[Capacity*WordsPerFrame];
    public readonly uint[] IntervalHistogram=new uint[32];
    public readonly uint[] PhasePeaks=new uint[16];
    public readonly int[] MemoryPeaks=new int[32];
    public readonly uint[] Events=new uint[64*4];
    public readonly uint[] FineIntervalHistogram=new uint[FineBins];
    // Schema is carried by the export record. Minima remain uint.MaxValue
    // until their corresponding availability bit and sample count are set.
    public readonly uint[] Qualification=new uint[QualificationWords];
    private uint heapEpoch,previousRetraces,previousPresentations,presentationObservations;
    private bool haveRetraces,havePresentations;
    public bool Frozen {get;private set;}
    public int EventCount {get;private set;}
    public int DroppedEvents {get;private set;}
    public uint Session {get;}
    public uint Total {get;private set;}
    public uint Overwritten=>Total>Capacity?Total-Capacity:0;
    public int Count=>(int)Math.Min((uint)Capacity,Total);
    public ProfileCapture(uint session,int declaredRetracesPerPresentation=0)
    {
        Session=session;
        for(int i=17;i<=20;i++)Qualification[i]=uint.MaxValue;
        Qualification[23]=declaredRetracesPerPresentation>0?(uint)declaredRetracesPerPresentation:0;
        Qualification[24]=FineBinWidthMicroseconds;Qualification[25]=FineBins;
    }
    public static bool CanAdmit(int[] heap)
    {
        return heap.Length>=16&&heap[0]==2&&(heap[1]&3)==3&&(heap[1]&0x0700)==0&&
            heap[2]>=0&&heap[3]>=heap[2]&&heap[4]>=heap[3]&&heap[5]>=0&&
            (long)heap[2]+heap[5]<=heap[4]&&
            heap[5]>=ReservedBytes+32768&&heap[6]>=ReservedBytes+32768&&
            heap[6]<=heap[5]&&heap[7]>=0&&heap[8]>=heap[7]&&heap[8]<=heap[4]&&heap[7]<=heap[5]&&
            heap[9]>=ReservedBytes+262144&&heap[10]>=0&&heap[14]!=0&&heap[15]>=heap[2]&&heap[15]<=heap[4];
    }
    public void Invalidate(uint reason){if(!Frozen)Qualification[1]|=reason;}
    private void Add(int slot,uint value)
    {
        uint current=Qualification[slot];
        if(value>uint.MaxValue-current){Qualification[slot]=uint.MaxValue;Qualification[1]|=CounterOverflow;}
        else Qualification[slot]=current+value;
    }
    public void Freeze()
    {
        if(Frozen)return;
        FreezeObservations();
        if(Total>0)
        {
            bool complete=havePresentations&&(presentationObservations==Total||Total<uint.MaxValue&&presentationObservations==Total+1)&&
                (Qualification[1]&UnrecordedPresentations)==0;
            if(complete)Qualification[0]|=PresentationsAvailable;
            else{Qualification[0]&=~PresentationsAvailable;Invalidate(UnrecordedPresentations);}
        }
        Frozen=true;
    }
    public void Event(uint sequence,uint stage,uint clock,uint used)
    {
        if(Frozen)return;
        if(EventCount==64){if(DroppedEvents==int.MaxValue)Invalidate(CounterOverflow);else DroppedEvents++;return;}
        int at=EventCount++*4;Events[at]=sequence;Events[at+1]=stage;Events[at+2]=clock;Events[at+3]=used;
    }
    public void Record(uint sequence,long intervalMicroseconds,int[] packet,int[] memory)
    {
        if(Frozen)return;
        uint interval=intervalMicroseconds<0?0:intervalMicroseconds>uint.MaxValue?uint.MaxValue:(uint)intervalMicroseconds;
        if(intervalMicroseconds>0&&intervalMicroseconds<=uint.MaxValue)
        {
            int fine=(int)Math.Min(FineBins-1,interval/FineBinWidthMicroseconds);
            if(FineIntervalHistogram[fine]==uint.MaxValue)Qualification[1]|=CounterOverflow;
            else FineIntervalHistogram[fine]++;
            Add(2,1);Qualification[0]|=IntervalsAvailable;
            Qualification[3]=Math.Max(Qualification[3],interval);
        }
        else if(Total!=0||intervalMicroseconds!=0)Qualification[1]|=InvalidClock;
        int at=(int)(Total%Capacity)*WordsPerFrame;
        Words[at]=sequence;Words[at+1]=interval;
        for(int i=0;i<8;i++)Words[at+2+i]=(uint)(packet[4+i*2]&65535)|((uint)(packet[5+i*2]&65535)<<16);
        Words[at+10]=(uint)packet[20]|((uint)packet[21]<<16);
        Words[at+11]=(uint)(packet[26]&65535)|((uint)(packet[28]&65535)<<16);
        Words[at+12]=(uint)(packet[27]&65535)|((uint)(packet[29]&65535)<<16);
        Words[at+13]=(uint)(packet[23]&65535)|((uint)(packet[30]&65535)<<16);
        Words[at+14]=(uint)(packet[3]&65535)|((uint)(packet[24]&65535)<<16);
        Words[at+15]=(uint)(packet[22]&65535)|((uint)(packet[25]&65535)<<16);
        uint value=interval;int bucket=0;while(value>1&&bucket<31){value>>=1;bucket++;}
        if(IntervalHistogram[bucket]==uint.MaxValue)Qualification[1]|=CounterOverflow;else IntervalHistogram[bucket]++;
        for(int i=0;i<16;i++)PhasePeaks[i]=Math.Max(PhasePeaks[i],(uint)packet[4+i]);
        for(int i=0;i<MemoryPeaks.Length;i++)MemoryPeaks[i]=Math.Max(MemoryPeaks[i],memory[i]);
        if(Total==uint.MaxValue)Qualification[1]|=CounterOverflow;else Total++;
    }
    public void ObserveHeap(int[] heap)
    {
        if(Frozen)return;
        if(heap.Length<16||heap[0]!=2){Invalidate(InvalidHeap);return;}
        if((heap[1]&2)!=0&&heap[9]>=0&&heap[10]>=0)
        {
            Qualification[0]|=Mem1Available;
            Qualification[20]=Math.Min(Qualification[20],(uint)heap[9]);
            Qualification[21]=Math.Max(Qualification[21],(uint)heap[10]);
        }
        if((heap[1]&1)==0||(heap[1]&0x0700)!=0||heap[2]<0||heap[3]<heap[2]||heap[4]<heap[3]||heap[4]<=0||heap[5]<0||(long)heap[2]+heap[5]>heap[4]||
           heap[6]<0||heap[6]>heap[5]||heap[7]<0||heap[8]<0||heap[7]>heap[8]||heap[7]>heap[5]||heap[8]>heap[4]||heap[15]<heap[2]||heap[15]>heap[4])
        {Invalidate(InvalidHeap);return;}
        uint epoch=unchecked((uint)heap[14]);
        if(epoch==0){Invalidate(InvalidHeap);return;}
        if(heapEpoch!=0&&heapEpoch!=epoch){Invalidate(HeapChanged);return;}
        if(heapEpoch==0){heapEpoch=epoch;Qualification[26]=(uint)heap[4];Qualification[27]=(uint)heap[8];}
        else if(Qualification[26]!=(uint)heap[4]||Qualification[27]!=(uint)heap[8]){Invalidate(HeapChanged);return;}
        Qualification[0]|=HeapAvailable;Add(14,1);
        Qualification[15]=Math.Max(Qualification[15],(uint)heap[2]);
        Qualification[16]=Math.Max(Qualification[16],(uint)heap[3]);
        Qualification[17]=Math.Min(Qualification[17],(uint)heap[5]);
        Qualification[18]=Math.Min(Qualification[18],(uint)heap[6]);
        Qualification[19]=Math.Min(Qualification[19],(uint)heap[7]);
        Qualification[22]=Math.Max(Qualification[22],unchecked((uint)heap[13]));
    }
    public void ObserveRetraces(uint retraces)
    {
        if(Frozen||Qualification[23]==0)return;
        if(!haveRetraces){previousRetraces=retraces;haveRetraces=true;return;}
        uint delta=unchecked(retraces-previousRetraces);previousRetraces=retraces;
        if(delta==0||delta>=0x80000000u){Add(13,1);Invalidate(InvalidRetraces);return;}
        Qualification[0]|=RetracesAvailable;Add(10,1);
        if(delta>Qualification[23])Add(11,delta-Qualification[23]);
        Qualification[12]=Math.Max(Qualification[12],delta);
    }
    public void ObservePresentation(uint retraces,uint presentations)
    {
        if(Frozen)return;
        if(presentationObservations==uint.MaxValue){Invalidate(CounterOverflow);return;}
        presentationObservations++;
        if(havePresentations&&unchecked(presentations-previousPresentations)!=1)
        {
            previousPresentations=presentations;previousRetraces=retraces;haveRetraces=true;
            Add(13,1);Invalidate(UnrecordedPresentations);return;
        }
        previousPresentations=presentations;havePresentations=true;ObserveRetraces(retraces);
    }
    public void ObserveOnline(long microseconds,uint allocations,uint budgetDenials)
    {
        if(Frozen)return;
        if(microseconds<0||microseconds>uint.MaxValue){Invalidate(InvalidScope);return;}
        Qualification[0]|=OnlineAvailable;Add(4,1);Add(5,(uint)microseconds);
        Qualification[6]=Math.Max(Qualification[6],(uint)microseconds);Add(8,allocations);Add(9,budgetDenials);
    }
    public void ObserveService(long microseconds,uint allocations)
    {
        if(Frozen)return;
        if(microseconds<0||microseconds>uint.MaxValue){Invalidate(InvalidScope);return;}
        Qualification[0]|=ServiceAvailable;Add(28,1);Add(29,allocations);
        Qualification[30]=Math.Max(Qualification[30],(uint)microseconds);
    }
    public void ObserveAllocationWindow(uint allocations,bool valid)
    {
        if(Frozen)return;
        Qualification[31]=allocations;
        if(valid)Qualification[0]|=AllocationWindowAvailable;
        else{Qualification[0]&=~AllocationWindowAvailable;Invalidate(InvalidScope);}
    }
    public void ObserveNetworkMaximum(uint microseconds)
    {if(!Frozen)Qualification[7]=Math.Max(Qualification[7],microseconds);}
    public void ObservePresentationPhase(int phase)
    {
        if(Frozen)return;
        if(phase!=1&&phase!=2){Invalidate(InvalidScope);return;}
        Qualification[0]|=phase==1?GameplayPresentations:SetupPresentations;
        if((Qualification[0]&(GameplayPresentations|SetupPresentations))==(GameplayPresentations|SetupPresentations))Invalidate(MixedPresentationPhases);
    }
    // Nearest-rank quantiles cover every valid interval, including overwritten
    // ring records. The final bucket has no finite upper bound.
    public bool TryIntervalQuantile(int numerator,int denominator,out uint lower,out uint upper)
    {
        lower=upper=0;
        if(numerator<=0||denominator<=0||numerator>denominator||Qualification[2]==0||Qualification[1]!=0)return false;
        ulong rank=((ulong)Qualification[2]*(uint)numerator+(uint)denominator-1)/(uint)denominator,total=0;
        for(int i=0;i<FineBins;i++)
        {
            total+=FineIntervalHistogram[i];if(total<rank)continue;
            lower=(uint)(i*FineBinWidthMicroseconds);
            upper=i==FineBins-1?uint.MaxValue:lower+FineBinWidthMicroseconds-1;
            return i!=FineBins-1;
        }
        return false;
    }
    // CRC-16/CCITT over little-endian 16-bit wire words. Identity CRC covers
    // every band of the same presentation, preventing cross-frame attachment.
    public static int Crc(int crc,int[] words,int count)
    {
        for(int i=0;i<count;i++)for(int octet=0;octet<2;octet++){
            crc^=((words[i]>>(octet*8))&255)<<8;
            for(int bit=0;bit<8;bit++)crc=(crc&32768)!=0?((crc<<1)^0x1021)&65535:(crc<<1)&65535;
        }
        return crc;
    }
}
