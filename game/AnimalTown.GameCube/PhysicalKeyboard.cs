using Dolphin.Input;

// SI channels are zero-based. Channel zero belongs to the player pad.
internal sealed class PhysicalKeyboard
{
    private static int Read(int channel)=>throw new PlatformNotSupportedException("Native SI keyboard bridge required");
    private const int ReportsPerPort=16,More=1<<25;
    internal readonly KeyboardInput Input=new KeyboardInput();
    private readonly int[] indices=new int[196];
    private int consumed;
    internal bool Connected=>Input.Connected;
    internal int Count {get;private set;}
    internal int Code(int index)=>Input.Code(indices[index]);
    internal bool Shift(int index)=>Input.Shift(indices[index]);
    internal bool Control(int index)=>Input.Control(indices[index]);
    internal char Key(int index)=>Input.Character(indices[index]);
    internal void BeginFrame(){Input.BeginFrame();Count=consumed=0;}
    private void Collect()
    {
        while(consumed<Input.Count){
            int i=consumed++;
            if(Input.Released(i)||Input.Alt(i))continue;
            int k=Input.Code(i);
            if(Input.Character(i)!=0||k>=6&&k<=9||k>=64&&k<=75||k==78||k==81||k>=92&&k<=95||
               Input.Control(i)&&(k>=16&&k<=41||k==97))indices[Count++]=i;
        }
    }
    internal void Sample(int port,int report){Input.Sample(port,report);Collect();}
    internal void Poll(int elapsed=0)
    {
        BeginFrame();
        for(int channel=1;channel<=3;channel++){
            for(int i=0;i<ReportsPerPort;i++){
                int report=Read(channel);
                Sample(channel,report&~More);
                if((report&More)==0)break;
            }
            Input.Advance(channel,elapsed);Collect();
        }
    }
}
