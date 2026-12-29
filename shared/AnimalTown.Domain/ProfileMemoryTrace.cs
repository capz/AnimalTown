namespace AnimalTown;

// Allocated once by diagnostic builds, outside the capture's 20 KiB lease.
// Keep complete simultaneous observations. Independent owner peaks cannot
// be added together to reconstruct the working set at a transition.
public sealed class ProfileMemoryTrace
{
    public const int SampleWords=102,HeaderWords=12,Words=HeaderWords+5*SampleWords;
    public readonly int[] Data=new int[Words];
    // The native sampler selects its layout by array length. Latch it at
    // capture start, including for all subsequent replays of a frozen export.
    private readonly int[] standard=new int[16],extended=new int[SampleWords];
    public bool Enabled {get;private set;}
    public int[] Sample=>Enabled?extended:standard;
    public int PacketCount=>ProfileQualificationExport.PacketCount+(Enabled?ProfileQualificationExport.MemoryPacketCount:0);
    private const int First=HeaderWords,Low=First+SampleWords,Fragmented=Low+SampleWords,
        Overlap=Fragmented+SampleWords,Last=Overlap+SampleWords;
    public int PeakReserved=>Data[Overlap+92];

    public void Reset(bool enabled=true)
    {
        Enabled=enabled;
        if(!enabled)return;
        Array.Clear(Data,0,Words);
        Data[0]=1;
    }

    public void Observe(int[] sample)
    {
        if(!Enabled)return;
        if(sample.Length<SampleWords||sample[0]!=2||(sample[1]&0x703)!=3||
           (sample[24]&9)!=9||sample[14]==0||sample[9]<0||sample[6]<0||
           sample[6]>sample[16]||sample[16]>sample[5])
        {
            Data[1]|=1;return;
        }
        if((sample[24]&6)!=0)Data[1]|=2;
        bool first=Data[2]==0;
        if(first)Array.Copy(sample,0,Data,First,SampleWords);
        else
        {
            if(sample[14]!=Data[First+14])Data[1]|=4;
            // Last observation held until the next sample. The guest clock's
            // low word wraps after ~71 minutes. Reject ambiguous gaps.
            uint delta=unchecked((uint)(sample[12]-Data[Last+12]));
            if(delta>int.MaxValue)Data[1]|=8;
            else if(Data[Last+9]<VisualMemoryPressure.SafetyBytes)
            {
                if(delta>int.MaxValue-Data[3])Data[1]|=8;
                else Data[3]+=(int)delta;
            }
        }
        if(Data[2]==int.MaxValue)Data[1]|=8;else Data[2]++;
        if(first||sample[9]<Data[Low+9])Array.Copy(sample,0,Data,Low,SampleWords);
        if(first||sample[6]<Data[Fragmented+6])Array.Copy(sample,0,Data,Fragmented,SampleWords);
        if(first||sample[92]>Data[Overlap+92])Array.Copy(sample,0,Data,Overlap,SampleWords);
        Array.Copy(sample,0,Data,Last,SampleWords);
        Data[4]=Math.Max(Data[4],sample[13]);
        Data[5]=Math.Max(Data[5],sample[90]);
        Data[6]=Math.Max(Data[6],sample[91]);
        Data[7]=Math.Max(Data[7],sample[85]);
        Data[8]=Math.Max(Data[8],sample[93]);
        Data[9]=Math.Max(Data[9],sample[18]);
        Data[10]=Math.Max(Data[10],sample[83]);
        Data[11]=Math.Max(Data[11],sample[84]);
    }
}
