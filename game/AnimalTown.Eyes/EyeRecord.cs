// ATEY v1. This 96-byte record follows the six aligned model sections;
// an optional TNT1 tint record may follow it.
// Keep this reader usable by both the desktop cooker and the GameCube AOT.
internal static class EyeRecord
{
    internal const int Length=96,Count=22;
    internal static int U16(byte[] b,int at)=>b[at]*256+b[at+1];
    internal static int I16(byte[] b,int at)=>unchecked((short)U16(b,at));
    internal static int I8(byte b)=>b<128?b:b-256;
    internal static uint Word(byte[] b,int at)=>((uint)U16(b,at)<<16)|(uint)U16(b,at+2);
    internal static uint Hash(byte[] b)
    {
        uint h=2166136261;
        for(int i=0;i<92;i++)h=unchecked((h^b[i])*16777619);
        return h;
    }
    internal static bool Valid(byte[] b,int nodes)
    {
        if(b.Length!=Length||Word(b,0)!=0x41544559||b[4]!=1||b[5]>=Count||
           b[6]==0||b[6]>Count||b[7]>1||Hash(b)!=Word(b,92))return false;
        int seen=0;
        for(int i=0;i<b[6];i++){
            int id=b[8+i];
            if(id>=Count||(seen&(1<<id))!=0)return false;
            seen|=1<<id;
        }
        if(U16(b,30)>=nodes||b[34]>100||(b[34]>0&&U16(b,32)>=nodes))return false;
        for(int at=36;at<=44;at+=8){
            if(U16(b,at)>500||U16(b,at+2)>1000||I16(b,at+4)<-500||I16(b,at+4)>500||
               U16(b,at+6)<1||U16(b,at+6)>250)return false;
        }
        return U16(b,56)>0&&U16(b,56)<=300&&U16(b,58)>0&&U16(b,58)<=300;
    }
    internal static int Resolve(byte[] b,int requested)
    {
        for(int i=0;i<b[6];i++)if(b[8+i]==requested)return requested;
        return b[8];
    }
}
