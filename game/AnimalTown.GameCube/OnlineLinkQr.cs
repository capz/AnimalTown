// Fixed QR version 4-L, byte mode, mask 0. One Reed-Solomon block.
// Only the short-lived user code belongs in this URL, never the polling secret.
internal sealed class OnlineLinkQr
{
    internal const int Size=33;
    private readonly byte[] modules=new byte[Size*Size];
    internal bool Dark(int x,int y)=>modules[y*Size+x]==2;
    private void Set(int x,int y,bool dark)=>modules[y*Size+x]=(byte)(dark?2:1);

    internal static OnlineLinkQr? Create(string url)
    {
        if(url.Length>78)return null;
        for(int i=0;i<url.Length;i++)if(url[i]>127)return null;
        return new OnlineLinkQr(url);
    }

    private OnlineLinkQr(string url)
    {
        byte[] words=new byte[100];
        // 4 mode bits, 8 length bits, then ASCII and a 4-bit terminator.
        words[0]=(byte)(64+(url.Length>>4));
        words[1]=(byte)(url.Length<<4);
        for(int i=0;i<url.Length;i++){
            words[i+1]|=(byte)(url[i]>>4);
            words[i+2]=(byte)(url[i]<<4);
        }
        for(int i=url.Length+2;i<80;i++)words[i]=(byte)(((i-url.Length)&1)==0?236:17);
        AppendParity(words);
        for(int i=0;i<Size;i++){
            Set(6,i,(i&1)==0);
            Set(i,6,(i&1)==0);
        }
        Target(3,3,4);Target(29,3,4);Target(3,29,4);Target(26,26,2);
        // Precomputed BCH format bits for L/0, written in both copies.
        for(int i=0;i<15;i++){
            bool bit=(0x77c4&(1<<i))!=0;
            if(i<8)Set(8,i<6?i:i+1,bit);
            else Set(i==8?7:14-i,8,bit);
            if(i<8)Set(32-i,8,bit);
            else Set(8,18+i,bit);
        }
        Set(8,25,true);
        int index=0;
        bool up=true;
        for(int right=Size-1;right>0;right-=2){
            if(right==6)right--;
            for(int row=0;row<Size;row++){
                int y=up?Size-1-row:row;
                for(int x=right;x>=right-1;x--){
                    if(modules[y*Size+x]!=0)continue;
                    bool bit=index<800&&(words[index/8]&(128>>(index%8)))!=0;
                    Set(x,y,bit!=(((x+y)&1)==0));
                    index++;
                }
            }
            up=!up;
        }
    }

    private void Target(int cx,int cy,int radius)
    {
        for(int y=-radius;y<=radius;y++)for(int x=-radius;x<=radius;x++){
            if(cx+x<0||cy+y<0||cx+x>=Size||cy+y>=Size)continue;
            int d=System.Math.Max(System.Math.Abs(x),System.Math.Abs(y));
            Set(cx+x,cy+y,radius==2?d!=1:d!=2&&d!=4);
        }
    }

    private static void AppendParity(byte[] words)
    {
        // Generate the degree-20 divisor over GF(256), roots alpha^0..alpha^19.
        var divisor=new byte[20];
        divisor[19]=1;
        byte root=1;
        for(int i=0;i<20;i++){
            for(int j=0;j<20;j++){
                divisor[j]=Multiply(divisor[j],root);
                if(j<19)divisor[j]^=divisor[j+1];
            }
            root=Multiply(root,2);
        }
        for(int i=0;i<80;i++){
            byte factor=(byte)(words[i]^words[80]);
            for(int j=0;j<20;j++)
                words[80+j]=(byte)((j==19?0:words[81+j])^Multiply(divisor[j],factor));
        }
    }

    private static byte Multiply(int a,int b)
    {
        int result=0;
        while(b>0){
            if((b&1)!=0)result^=a;
            b>>=1;a<<=1;
            if(a>=256)a^=0x11d;
        }
        return (byte)result;
    }
}
