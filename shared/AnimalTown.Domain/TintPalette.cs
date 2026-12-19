namespace AnimalTown;

// The catalog indexes appearance IDs, not playable species IDs. Slot zero is
// always Original. Save files and online profiles store the stable slot only.
public static class TintPalette
{
    public const int Length=128;
    public const string FileName="villager-tints.bin";

    public static uint Word(byte[] b,int at)=>(uint)b[at]<<24|(uint)b[at+1]<<16|(uint)b[at+2]<<8|b[at+3];
    public static uint Hash(byte[] b,int at)
    {
        uint h=2166136261;
        for(int i=0;i<124;i++)h=unchecked((h^b[at+i])*16777619);
        return h;
    }
    public static bool Valid(byte[] b,int at)
    {
        if(at<0||at>b.Length-Length||Word(b,at)!=0x544e5431||Word(b,at+124)!=Hash(b,at))return false;
        for(int p=at+4;p<at+116;p+=16){
            bool used=b[p+3]!=0,padding=false,visible=false;
            if(!used&&Word(b,p)!=0)return false;
            for(int j=p+4;j<p+16;j++){
                if(b[j]==0)padding=true;
                else if(padding||!used||b[j]<32||b[j]>126)return false;
                else if(b[j]>32)visible=true;
            }
            if(used!=visible)return false;
        }
        return Word(b,at+116)==0&&Word(b,at+120)==0;
    }
    public static int Mask(byte[] b,int at)
    {
        int mask=1;
        if(Valid(b,at))for(int slot=1;slot<8;slot++)if(b[at+7+16*(slot-1)]!=0)mask|=1<<slot;
        return mask;
    }
    public static int Resolve(int mask,int slot)=>(uint)slot<8&&(mask&(1<<slot))!=0?slot:0;
    public static int Next(int mask,int slot,int step)
    {
        for(int i=0;i<8;i++){
            slot=(slot+step+8)%8;
            if((mask&(1<<slot))!=0)return slot;
        }
        return 0;
    }
    // Probe from a stable identity, avoiding other residents' choices. If
    // all slots are taken, prefer a repeat over matching the local player.
    public static int Neighbor(int mask,int identity,int used,int playerSlot)
    {
        int candidates=mask&~used;
        if(candidates==0)candidates=mask&~(1<<playerSlot);
        return Next(candidates,identity&7,1);
    }
}
