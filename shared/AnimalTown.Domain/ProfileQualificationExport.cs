namespace AnimalTown;

// Frozen counter records only. The caller owns the one reusable packet and
// snapshots; this writer never allocates or changes the measurement window.
public static class ProfileQualificationExport
{
    public const int CanonicalWords=709,DataPackets=240,PacketCount=242;
    // Supplemental records share the frozen capture's session and sequence.
    // Use their own magic so older schema 2 readers can skip the extension.
    public const int MemoryPacketCount=ProfileMemoryTrace.Words/3;
    public static bool WriteMemoryPacket(ProfileCapture capture,ProfileMemoryTrace trace,uint lastSequence,int index,int[] packet)
    {
        if(!trace.Enabled||!capture.Frozen||packet.Length<16||index<0||index>=MemoryPacketCount)return false;
        packet[0]=0x4148;packet[1]=1;Pair(packet,2,capture.Session);Pair(packet,4,lastSequence);
        packet[6]=index;packet[7]=MemoryPacketCount;packet[8]=3;
        for(int i=0;i<3;i++)Pair(packet,9+i*2,unchecked((uint)trace.Data[3*index+i]));
        packet[15]=ProfileCapture.Crc(65535,packet,15);
        return true;
    }
    public static bool ReadSourceIdentity(string identity,uint[] words)
    {
        const string prefix="ANIMALTOWN-CONTENT-1\n";
        for(int i=0;i<Math.Min(5,words.Length);i++)words[i]=0;
        if(words.Length<5||identity.Length<prefix.Length+41||identity[prefix.Length+40]!='\n')return false;
        for(int i=0;i<prefix.Length;i++)if(identity[i]!=prefix[i])return false;
        for(int word=0;word<5;word++)
        {
            uint value=0;
            for(int digit=0;digit<8;digit++)
            {
                char c=identity[prefix.Length+word*8+digit];
                int nibble=c>='0'&&c<='9'?c-'0':c>='a'&&c<='f'?c-'a'+10:c>='A'&&c<='F'?c-'A'+10:-1;
                if(nibble<0){for(int i=0;i<5;i++)words[i]=0;return false;}
                value=(value<<4)|(uint)nibble;
            }
            words[word]=value;
        }
        return true;
    }
    public static int AggregateCrc(ProfileCapture capture,int[] heap,int[] memory,uint[] source,int[] network)
    {
        if(!Valid(capture,heap,memory,source,network))return -1;
        int crc=65535;
        for(int kind=2;kind<=9;kind++)for(int at=0;at<Length(kind);at++)crc=WordCrc(crc,Word(capture,heap,memory,source,network,kind,at));
        return crc;
    }
    public static bool WritePacket(ProfileCapture capture,int[] heap,int[] memory,uint[] source,int[] network,
        uint lastSequence,int index,int aggregateCrc,int[] packet)
    {
        if(!Valid(capture,heap,memory,source,network)||packet.Length<16||index<0||index>=PacketCount||aggregateCrc<0||aggregateCrc>65535)return false;
        for(int i=0;i<16;i++)packet[i]=0;
        packet[0]=0x4151;packet[1]=2;Pair(packet,2,capture.Session);Pair(packet,4,lastSequence);
        if(index==0||index==PacketCount-1)
        {
            packet[6]=index==0?1:255;packet[8]=3;
            Pair(packet,9,index==0?2u:(uint)DataPackets);Pair(packet,11,CanonicalWords);Pair(packet,13,(uint)aggregateCrc);
        }
        else
        {
            int remaining=index-1,kind=2;
            while(kind<9&&remaining>=(Length(kind)+2)/3){remaining-=(Length(kind)+2)/3;kind++;}
            int offset=remaining*3,count=Math.Min(3,Length(kind)-offset);
            packet[6]=kind;packet[7]=offset;packet[8]=count;
            for(int i=0;i<count;i++)Pair(packet,9+i*2,Word(capture,heap,memory,source,network,kind,offset+i));
        }
        packet[15]=ProfileCapture.Crc(65535,packet,15);return true;
    }
    private static bool Valid(ProfileCapture capture,int[] heap,int[] memory,uint[] source,int[] network)
        =>capture.Frozen&&heap.Length>=16&&memory.Length>=32&&source.Length>=5&&network.Length>=16;
    public static bool WriteLivePacket(ProfileCapture capture,uint sequence,int kind,uint first,uint second,uint third,int[] packet)
    {
        if(capture.Frozen||packet.Length<16||kind<0x90||kind>0x92)return false;
        for(int i=0;i<16;i++)packet[i]=0;
        packet[0]=0x4152;packet[1]=1;Pair(packet,2,capture.Session);Pair(packet,4,sequence);packet[6]=kind;packet[8]=3;
        Pair(packet,9,first);Pair(packet,11,second);Pair(packet,13,third);packet[15]=ProfileCapture.Crc(65535,packet,15);return true;
    }
    private static int Length(int kind)=>kind==2?32:kind==3?16:kind==4?512:kind==5||kind==6?32:kind==7?5:kind==8?16:ProfileCapture.ObservationWords;
    private static uint Word(ProfileCapture capture,int[] heap,int[] memory,uint[] source,int[] network,int kind,int at)
        =>kind==2?capture.Qualification[at]:kind==3?unchecked((uint)heap[at]):kind==4?capture.FineIntervalHistogram[at]:
          kind==5?unchecked((uint)memory[at]):kind==6?unchecked((uint)capture.MemoryPeaks[at]):kind==7?source[at]:kind==8?unchecked((uint)network[at]):capture.ObservationWord(at);
    private static void Pair(int[] packet,int at,uint value){packet[at]=(int)(value&65535);packet[at+1]=(int)(value>>16);}
    private static int WordCrc(int crc,uint word)
    {
        for(int octet=0;octet<4;octet++)
        {
            crc^=(int)((word>>(octet*8))&255)<<8;
            for(int bit=0;bit<8;bit++)crc=(crc&32768)!=0?((crc<<1)^0x1021)&65535:(crc<<1)&65535;
        }
        return crc;
    }
}
