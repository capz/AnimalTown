using Dolphin.Input;

// Keep ownership until unplugged, even if a lower-numbered port becomes available.
internal static class PlayerController
{
    private static int port;

    internal static ControllerState Read()
    {
        Controller.Update();
        var current=Controller.GetState(port);
        if(current.IsConnected)return current;
        for(int i=0;i<Controller.PortCount;i++){
            if(i==port)continue;
            var candidate=Controller.GetState(i);
            if(!candidate.IsConnected)continue;
            port=i;
            return candidate;
        }
        return current;
    }
}
