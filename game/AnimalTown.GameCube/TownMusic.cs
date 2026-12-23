using System;
using AnimalTown;
using Dolphin.Audio;
using Dolphin.Diagnostics;
using File=Dolphin.IO.File;
using FileStream=Dolphin.IO.FileStream;
using Dolphin.Memory;

// The disc and the installed app use the same optional bank. Nothing runs
// on the gameplay frame path. The SDK owns the ARAM lease after TryPlay.
internal static class TownMusic
{
    private const int Limit=7*1024*1024;
    private static bool playing;

    internal static void Start(int day)
    {
        try{
            string path=ContentPaths.Asset("town-music.bin");
            if(!File.Exists(path))return;
            using var file=File.OpenRead(path);
            playing=Load(file,day);
            if(!playing)DebugOverlay.WriteLine("ANIMALTOWN MUSIC SKIPPED");
        }catch(Exception error){DebugOverlay.WriteLine("ANIMALTOWN MUSIC SKIPPED "+error.Message);}
    }

    private static int Word(byte[] b,int at)=>b[at]<<24|b[at+1]<<16|b[at+2]<<8|b[at+3];
    private static bool Read(FileStream file,byte[] buffer,int count)
    {
        int at=0;
        while(at<count){
            int n=file.Read(buffer,at,count-at);
            if(n<=0)return false;
            at+=n;
        }
        return true;
    }

    private static bool Load(FileStream file,int day)
    {
        var page=new byte[4096];
        if(!Read(file,page,8)||Word(page,0)!=0x41544231)return false; // ATB1
        int count=Word(page,4);
        if(count<1||count>256)return false;
        file.Position=8+8*((day%count+count)%count);
        if(!Read(file,page,8))return false;
        int offset=Word(page,0),length=Word(page,4);
        if(offset<8+8*count||length<32||(long)offset+length>file.Length)return false;
        file.Position=offset;
        if(!Read(file,page,32))return false;
        int magic=Word(page,0),loopStart=Word(page,28);
        if(magic!=0x41544d32&&(magic!=0x41544d31||loopStart!=0))return false;
        int mode=Word(page,4),rate=Word(page,8),channels=Word(page,12),frames=Word(page,16);
        int bytes=Word(page,20),expected=Word(page,24);
        if((mode!=1&&mode!=2)||(channels!=2&&!(mode==1&&channels==1))||
           (rate!=16000&&rate!=24000&&rate!=32000)||frames<1024||frames>Limit||
           loopStart<0||loopStart>=frames||bytes<=0||bytes>Limit||length!=bytes+32)return false;
        int raw=mode==1?frames*channels*2:((frames+13)/14)*16;
        if(bytes!=((raw+31)&~31))return false;

        var stats=Aram.Statistics;
        if(stats.FreeBytes<bytes+512*1024||stats.LargestFreeBlockBytes<bytes||
           stats.AllocationCount>=248||!Aram.TryAllocate(bytes,out var buffer))return false;
        using(buffer){
            int hash=unchecked((int)2166136261u);
            if(magic==0x41544d32){
                for(int i=0;i<32;i++)
                    if(i<24||i>=28)hash=unchecked((hash^page[i])*16777619);
            }
            for(int at=0;at<bytes;at+=page.Length){
                int n=Math.Min(page.Length,bytes-at);
                if(!Read(file,page,n))return false;
                for(int i=0;i<n;i++){
                    if(mode==2&&(i&7)==0&&page[i]>=128)return false;
                    hash=unchecked((hash^page[i])*16777619);
                }
                buffer.WriteAsync(page,0,at,n).GetAwaiter().GetResult();
                if((at+page.Length)%(32*4096)==0)LoadingScreen.Pulse();
            }
            if(hash!=expected)return false;
            var format=mode==2?AramMusicFormat.StereoDspAdpcm:
                channels==1?AramMusicFormat.Mono16:AramMusicFormat.Stereo16;
            if(!AramMusic.TryPlayLoop(buffer,format,frames,rate,loopStart,frames,0.375f))return false;
            DebugOverlay.WriteLine(mode==1?"ANIMALTOWN MUSIC DIRECT DSP":"ANIMALTOWN MUSIC BUFFERED ADPCM");
            return true;
        }
    }

    internal static void Stop()
    {
        if(!playing)return;
        int underruns=AramMusic.Underruns;
        AramMusic.Stop();
        playing=false;
        if(underruns!=0)DebugOverlay.WriteLine("ANIMALTOWN MUSIC UNDERRUNS "+underruns);
    }
}
