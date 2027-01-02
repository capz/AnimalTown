using AnimalTown;

// Run the same admission and save-array paths on .NET and through the
// console compiler. The native fixture also collects at each allocation.
internal static class Program
{
    private static int Main()
    {
        var pressure=new VisualMemoryPressure();
        if(pressure.CanStageManagedArray(65536,63488)||!pressure.CanStageManagedArray(65536,65560))return 1;
        if(pressure.TryReserve(1,0,false,out int denied)||denied!=0)return 2;
        pressure.Observe(819200+4095,0,1);
        if(pressure.TryReserve(4096,2,true,out denied)||denied!=0)return 3;
        pressure.Observe(819200+4096,0,3);
        if(!pressure.TryReserve(4096,4,true,out int ticket)||pressure.SpendableBytes!=0)return 4;
        pressure.Complete(ticket);
        pressure.Observe(-1,0,5);
        if(!pressure.HasReservation(ticket)||!pressure.RequiresObservation)return 5;
        pressure.Observe(819200+2048,0,6);
        if(pressure.HasReservation(ticket)||pressure.SpendableBytes!=2048)return 6;
        var world=new byte[2*1024*1024];
        world[0]=42;
        var record=SaveStaging.Allocate(435040);
        record[0]=27;record[record.Length-1]=31;
        var concurrent=SaveStaging.Allocate(380000);
        if(concurrent[0]!=0||record[0]!=27||record[record.Length-1]!=31||world[0]!=42)return 7;
        return 0;
    }
}
