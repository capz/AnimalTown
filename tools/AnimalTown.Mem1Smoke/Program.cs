using AnimalTown;

// Keep this path in the console AOT subset. Run the same assertions on the
// host before compiling the actual admission and packet code with the SDK.
internal static class Program
{
    private static int Main()
    {
        var pressure=new VisualMemoryPressure();
        if(pressure.CanStageManagedArray(65536,63488)||!pressure.CanStageManagedArray(65536,65560))return 1;
#if ANIMALTOWN_MEMORY_DIAGNOSTICS
        if(pressure.Denials!=1||pressure.LastDenial!=6||pressure.ManagedRequestBytes!=65560)return 2;
#endif
        if(!pressure.TryReserve(int.MaxValue,0,true,out int huge)||pressure.SpendableBytes!=0)return 3;
        if(pressure.TryReserve(1,0,true,out _))return 4;
        pressure.Cancel(huge);
        pressure.Observe(VisualMemoryPressure.SafetyBytes+4096,0,0,1);
        if(!pressure.TryReserve(4096,2,true,out int ticket)||pressure.SpendableBytes!=0)return 5;
        pressure.Complete(ticket);
        if(!pressure.HasReservation(ticket)||!pressure.RequiresObservation)return 6;

        var config=new DevConfig();
        var trace=new ProfileMemoryTrace();
        trace.Reset(config.Mem1Enabled);
        int[] sample=trace.Sample;
        if(sample.Length!=ProfileMemoryTrace.SampleWords||trace.PacketCount!=416)return 13;
        sample[0]=2;sample[1]=3;sample[5]=262144;sample[6]=63488;sample[9]=131072;
        sample[12]=-100;sample[14]=1;sample[16]=131072;sample[24]=9;sample[92]=pressure.ReservedBytes;
        trace.Observe(sample);
        pressure.Observe(VisualMemoryPressure.SafetyBytes+2048,0,0,3);
        if(pressure.HasReservation(ticket)||pressure.SpendableBytes!=2048)return 7;
        sample[9]=pressure.FreeBytes;sample[12]=100;sample[92]=pressure.ReservedBytes;
        trace.Observe(sample);
        if(trace.Data[1]!=0||trace.Data[2]!=2||trace.Data[3]!=200||trace.PeakReserved!=4096)return 8;

        var capture=new ProfileCapture(23);
        int[] packet=new int[16];
        if(ProfileQualificationExport.WriteMemoryPacket(capture,trace,2,0,packet))return 9;
        capture.Freeze();
        config.Adjust(DevConfig.Mem1Option,1);
        if(config.Mem1Enabled||!trace.Enabled||trace.PacketCount!=416)return 14;
        for(int i=0;i<ProfileQualificationExport.MemoryPacketCount;i++){
            if(!ProfileQualificationExport.WriteMemoryPacket(capture,trace,2,i,packet))return 10;
            if(packet[0]!=0x4148||packet[6]!=i||packet[15]!=ProfileCapture.Crc(65535,packet,15))return 11;
            for(int j=0;j<3;j++)
                if((packet[9+j*2]|packet[10+j*2]<<16)!=trace.Data[i*3+j])return 12;
        }
        trace.Reset(config.Mem1Enabled);
        if(trace.Sample.Length!=16||trace.PacketCount!=ProfileQualificationExport.PacketCount||
           ProfileQualificationExport.WriteMemoryPacket(capture,trace,2,0,packet))return 15;
        config.Adjust(DevConfig.Mem1Option,-1);
        if(!config.Mem1Enabled||trace.Enabled)return 16;
        trace.Reset(config.Mem1Enabled);
        if(trace.Sample!=sample||trace.Data[2]!=0)return 17;
        return 0;
    }
}
