using System;
using AnimalTown;
using Dolphin.Audio;
using Dolphin.Diagnostics;
using File=Dolphin.IO.File;
using FileStream=Dolphin.IO.FileStream;
using Dolphin.Memory;

// A single session-owned allocation holds every track. Only the directory
// survives in MEM1. Day changes switch the DSP's range without reading a file.
internal static class TownMusic
{
    private const int Limit=7*1024*1024;
    private struct Track
    {
        internal int Offset,Frames,Rate,LoopStart;
        internal AramMusicFormat Format;
    }
    private static AramBuffer? bank;
    private static Track[]? tracks;
    private static int current=-1;

    internal static void Start(int day)
    {
        Stop();
        try{
            string path=ContentPaths.Asset("town-music.bin");
            if(!File.Exists(path))return;
            using(var file=File.OpenRead(path)){
                if(!Load(file)){DebugOverlay.WriteLine("ANIMALTOWN MUSIC SKIPPED");return;}
            }
            SelectDay(day);
        }catch(Exception error){Stop();DebugOverlay.WriteLine("ANIMALTOWN MUSIC SKIPPED "+error.Message);}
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

    private static bool Load(FileStream file)
    {
        var page=new byte[4096];
        if(!Read(file,page,8)||Word(page,0)!=0x41544231)return false; // ATB1
        int count=Word(page,4);
        if(count<1||count>256)return false;
        long payload=file.Length-8-40*count;
        if(payload<=0||payload>Limit||(payload&31)!=0||!Read(file,page,count*8))return false;
        int total=0;
        var index=new Track[count];
        for(int i=0;i<count;i++){
            int length=Word(page,i*8+4);
            if(Word(page,i*8)!=8+8*count+32*i+total||length<=32||
               (length&31)!=0||length-32>payload-total)return false;
            index[i].Offset=total;
            total+=length-32;
        }
        if(total!=payload)return false;
        var stats=Aram.Statistics;
        if(stats.FreeBytes<total+ModelResidency.AramReserve+ModelResidency.ColdBudget||
           stats.LargestFreeBlockBytes<total||stats.AllocationCount>=248||
           !Aram.TryAllocate(total,out var allocation))return false;
        try{
            for(int i=0;i<count;i++){
                int offset=index[i].Offset;
                int bytes=(i+1<count?index[i+1].Offset:total)-offset;
                if(!Read(file,page,32))return false;
                int magic=Word(page,0),loopStart=Word(page,28);
                if(magic!=0x41544d32&&(magic!=0x41544d31||loopStart!=0))return false;
                int rate=Word(page,8),channels=Word(page,12),frames=Word(page,16);
                if(Word(page,4)!=1||(channels!=1&&channels!=2)||
                   (rate!=16000&&rate!=24000&&rate!=32000)||frames<1024||frames>Limit||
                   loopStart<0||loopStart>=frames||Word(page,20)!=bytes||
                   ((frames*channels*2+31)&~31)!=bytes)return false;
                index[i].Rate=rate;
                index[i].Frames=frames;
                index[i].Format=channels==1?AramMusicFormat.Mono16:AramMusicFormat.Stereo16;
                index[i].LoopStart=loopStart;

                int expected=Word(page,24),hash=unchecked((int)2166136261u);
                if(magic==0x41544d32){
                    for(int j=0;j<32;j++)
                        if(j<24||j>=28)hash=unchecked((hash^page[j])*16777619);
                }
                for(int at=0;at<bytes;at+=page.Length){
                    int n=Math.Min(page.Length,bytes-at);
                    if(!Read(file,page,n))return false;
                    for(int j=0;j<n;j++)hash=unchecked((hash^page[j])*16777619);
                    allocation.WriteAsync(page,0,offset+at,n).GetAwaiter().GetResult();
                    if((at+page.Length)%(32*4096)==0)LoadingScreen.Pulse();
                }
                if(hash!=expected)return false;
            }
            DebugOverlay.WriteLine("ANIMALTOWN MUSIC RESIDENT tracks "+count+" bytes "+total+" ARAM free "+Aram.Statistics.FreeBytes);
            tracks=index;
            bank=allocation;
            return true;
        }finally{if(bank==null)allocation.Dispose();}
    }

    internal static void SelectDay(int day)
    {
        if(tracks==null||bank==null)return;
        int next=(day%tracks.Length+tracks.Length)%tracks.Length;
        if(next==current)return;
        if(current>=0){AramMusic.Stop();current=-1;}
        var track=tracks[next];
        if(AramMusic.TryPlayLoopAt(bank,track.Offset,track.Format,track.Frames,track.Rate,track.LoopStart,track.Frames,0.375f)){
            current=next;
            DebugOverlay.WriteLine("ANIMALTOWN MUSIC DIRECT DSP track "+next);
        }else{
            Stop();
            DebugOverlay.WriteLine("ANIMALTOWN MUSIC VOICE UNAVAILABLE");
        }
    }

    internal static void Stop()
    {
        if(current>=0)AramMusic.Stop();
        current=-1;
        bank?.Dispose();
        bank=null;
        tracks=null;
    }
}
