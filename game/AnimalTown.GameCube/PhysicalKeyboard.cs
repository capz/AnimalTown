// SI channels are zero-based. Channel zero belongs to the player pad.
internal sealed class PhysicalKeyboard
{
    private static int Read(int channel)=>throw new PlatformNotSupportedException("Native SI keyboard bridge required");
    private readonly int[] previous=new int[4];
    private readonly bool[] caps=new bool[4];
    private readonly char[] events=new char[9];
    internal bool Connected {get;private set;}
    internal int Count {get;private set;}
    internal char Key(int index)=>events[index];

    internal void Poll()=>Update(Read(1),Read(2),Read(3));
    internal void Update(int port2,int port3,int port4)
    {
        Connected=false;Count=0;
        Sample(1,port2);Sample(2,port3);Sample(3,port4);
    }
    private static bool Held(int report,int key)=>(report&255)==key||((report>>8)&255)==key||((report>>16)&255)==key;
    private void Sample(int channel,int report)
    {
        int old=previous[channel];previous[channel]=report;
        if(report==0){caps[channel]=false;return;}
        Connected=true;
        // A key held while plugging in is a baseline, not a fresh press.
        if(old==0||report==old)return;
        if(Held(report,0x53)&&!Held(old,0x53))caps[channel]=!caps[channel];
        bool shift=Held(report,0x54)||Held(report,0x55);
        for(int offset=16;offset>=0;offset-=8){
            int code=(report>>offset)&255;
            if(code==0||Held(old,code)||Held(report>>(offset+8),code))continue;
            char key=Decode(code,shift,caps[channel]);
            if(key!=0)events[Count++]=key;
        }
    }
    private static char Decode(int code,bool shift,bool capsLock)
    {
        if(code>=0x10&&code<=0x29)return (char)(((shift!=capsLock)?'A':'a')+code-0x10);
        if(code>=0x2a&&code<=0x3f&&code!=0x36){
            const string normal="1234567890-= [];'\\,./\\";
            const string shifted="!@#$%^&*()_+ {}:\"|<>?|";
            return (shift?shifted:normal)[code-0x2a];
        }
        if(code==0x4f)return shift?'~':'`';
        if(code==0x59)return ' ';
        if(code==0x50)return '\b';
        if(code==0x4c)return '\u001b';
        if(code==0x61)return '\r';
        return '\0';
    }
}
