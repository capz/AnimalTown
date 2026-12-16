using System;
using System.Threading.Tasks;
using Dolphin.Diagnostics;
using AnimalTown;
using Dolphin.Storage;

// One destination for the whole session. Probing is read-only and happens only
// at boot, when opening the chooser, or on an explicit recheck, never per frame.
internal static class SaveCards
{
    internal const int RequiredBlocks=NativeCardBlocks.ReservedBlocks+2;
    internal static int Device {get;private set;}=-1;
    internal static bool Enabled=>Device>=4;
    internal static bool Chosen {get;private set;}
    internal static string Slot=>Device==5?"Slot B":"Slot A";
    private enum TownPresence { Unknown, Absent, Present }
    internal static void Initialize()
    {
        var a=Inspect(4);var b=Inspect(5);
        Device=a.CanSave?4:b.CanSave?5:-1;Chosen=false;
    }
    internal static int DefaultChoice(SaveCardInfo a,SaveCardInfo b)
    {
        if(Chosen&&!Enabled)return 2;
        if(Device==4&&a.CanSave)return 0;
        if(Device==5&&b.CanSave)return 1;
        return a.CanSave?0:b.CanSave?1:2;
    }
    internal static bool Select(SaveCardInfo info)
    {
        if(!info.CanSave)return false;
        Device=info.Device;Chosen=true;return true;
    }
    internal static bool TryAutoSelect(SaveCardInfo a,SaveCardInfo b)
    {
        // A non-card accessory leaves the other slot available for the
        // usual direct startup, but retains its own status in the chooser.
        if(!a.Present||a.OtherDevice)return Select(b);
        if(!b.Present||b.OtherDevice)return Select(a);
        var townA=InspectTown(a);var townB=InspectTown(b);
        if(townA==TownPresence.Present&&townB==TownPresence.Absent)return Select(a);
        if(townB==TownPresence.Present&&townA==TownPresence.Absent)return Select(b);
        return false;
    }
    private static TownPresence InspectTown(SaveCardInfo info)
    {
        if(!info.Readable)return TownPresence.Unknown;
        if(!info.HasArchive)return info.HasLooseTown?TownPresence.Present:TownPresence.Absent;
        // A consolidated archive may contain console preferences alone.
        try{
            using var card=MemoryCard.Mount((StorageDevice)info.Device,new MemoryCardIdentity("AMTE","01"));
            var storage=new CardSaveStorage(card,new byte[0],new byte[0],info.Device,initializeArchive:false);
            foreach(string name in storage.Names())if(IsTownRecord(name))return TownPresence.Present;
            return TownPresence.Absent;
        }catch(Exception){return TownPresence.Unknown;}
    }
    private static bool IsTownRecord(string name)=>SplitSaveCodec.IsFile(name)||name==TownDataDeletion.Marker;
    internal enum TitleTown { None, Unlinked, Linked }
    private static bool HasLink(MemoryCard card)
    {
        foreach(var entry in card.GetEntries())if(TownDataDeletion.IsCredentialFile(entry.Name))return true;
        return false;
    }
    // Read only the directory at the title. Leave full save validation to startup.
    internal static TitleTown InspectTitleTown(int device)
    {
        var info=Inspect(device);
        if(!info.CanSave||(!info.HasArchive&&!info.HasLooseTown))return TitleTown.None;
        try{
            using var card=MemoryCard.Mount((StorageDevice)device,new MemoryCardIdentity("AMTE","01"));
            var archive=new CardArchive(card,new byte[0],new byte[0],device,initializeArchive:false,directoryOnly:true);
            var names=archive.SharedNames();
            if(TownDataDeletion.Pending(names))return TitleTown.None;
            foreach(string name in names)
                if(name==SplitSaveCodec.FileName(SplitSaveCodec.Commit,0)||name==SplitSaveCodec.FileName(SplitSaveCodec.Commit,1)||
                    name=="AnimalTown0"||name=="AnimalTown1")
                    return HasLink(card)?TitleTown.Linked:TitleTown.Unlinked;
        }catch(Exception){/* Removed or unreadable card. */}
        return TitleTown.None;
    }
    internal static StartupTown? ReadStartupTown(SaveCardInfo info,bool unlinkedOnly=false)
    {
        if(!info.CanSave||(!info.HasArchive&&!info.HasLooseTown))return null;
        try{
            using var card=MemoryCard.Mount((StorageDevice)info.Device,new MemoryCardIdentity("AMTE","01"));
            var storage=new CardSaveStorage(card,new byte[0],new byte[0],info.Device,initializeArchive:false);
            if(unlinkedOnly&&HasLink(card))return null;
            if(TownDataDeletion.Pending(storage.Names()))return null;
            var state=new SaveRepository(storage).Load();
            return state==null?null:new StartupTown(info.Device,card.ReadContainerSerial(),state);
        }catch(Exception){return null;}
    }
    internal static void SelectVerifiedDevice(int device){if(device!=4&&device!=5)throw new ArgumentOutOfRangeException(nameof(device));Device=device;Chosen=true;}
    internal static void WithoutSaving(){Device=-1;Chosen=true;}
    private static Task? maintenance;
    internal static void QueueMaintenance(ulong serial,byte[] commit,int deferred,byte[]? snapshot,byte[] banner,byte[] icon)
    {
        int selected=Device;
        try{
            maintenance=Task.Run(()=>CompleteMenuSave(selected,serial,commit,deferred,snapshot,banner,icon));
        }catch(Exception e){DebugOverlay.WriteLine("ANIMALTOWN CARD MAINTENANCE SKIPPED "+e.Message);}
    }
    private static void CompleteMenuSave(int selected,ulong serial,byte[] commit,int deferred,byte[]? snapshot,byte[] banner,byte[] icon)
    {
        try{
            using(var card=MemoryCard.Mount((StorageDevice)selected,new MemoryCardIdentity("AMTE","01"))){
                if(card.ReadContainerSerial()!=serial)return;
                var archive=new CardArchive(card,banner,icon,selected,initializeArchive:false,cacheBlocks:true);
                archive.CompleteMenuSave(commit,deferred,snapshot);
            }
            DebugOverlay.WriteLine("ANIMALTOWN CARD MAINTENANCE COMPLETE footsteps "+(snapshot?.Length??0));
        }catch(Exception e){DebugOverlay.WriteLine("ANIMALTOWN CARD MAINTENANCE SKIPPED "+e.Message);}
    }
    // Card consumers and shutdown must serialize with the one optional
    // worker. Ordinary gameplay and rendering never wait for it.
    internal static void WaitForMaintenance()
    {
        var task=maintenance;
        if(task==null)return;
        task.GetAwaiter().GetResult();
        maintenance=null;
    }
    internal static MemoryCard Mount()
    {
        WaitForMaintenance();
        if(!Enabled)throw new InvalidOperationException("Saving is disabled for this session.");
        // Never fall back to the other slot after the town has been loaded.
        return MemoryCard.Mount((StorageDevice)Device,new MemoryCardIdentity("AMTE","01"));
    }
    internal static SaveCardInfo Inspect(int device)
    {
        if(device==Device)WaitForMaintenance();
        if(device!=4&&device!=5)throw new ArgumentOutOfRangeException(nameof(device));
        try{
            using var manager=MemoryCardManager.Open((StorageDevice)device);
            if(!manager.IsReady){
                int result=manager.MountResult;
                bool missing=result==-3;
                bool other=result==-2;
                return new SaveCardInfo(device,missing?"No memory card":result==-6?"Card needs checking":other?"Not a memory card":"Card unavailable",present:!missing,otherDevice:other);
            }
            int free=manager.FreeBlocks,entries=manager.FreeEntries;bool reserved=false,archive=false,looseTown=false;
            // A current archive already owns its copy-on-write/recovery space.
            // A legacy/smaller archive needs room for a verified replacement.
            for(int start=0;start<manager.Count;start+=16){
                foreach(var save in manager.ReadPage(start,16)){
                    if(save.GameCode!="AMTE"||save.CompanyCode!="01")continue;
                    if(save.Filename=="AnimalTown"||save.Filename=="AnimalTown2"){
                        archive=true;
                        if(save.Blocks>=RequiredBlocks)reserved=true;
                    }else if(IsTownRecord(save.Filename)||VillagerCardFiles.IsFile(save.Filename))looseTown=true;
                }
            }
            // An existing archive can still be opened on a full card for reads
            // and deletion. A blank card needs the first villager and journal.
            int required=archive||looseTown?RequiredBlocks:RequiredBlocks+VillagerCardFiles.Blocks+VillagerCardFiles.JournalBlocks;
            int requiredEntries=archive||looseTown?1:3;
            bool canSave=reserved||free>=required&&entries>=requiredEntries;
            string status=canSave?"Ready / "+free+" blocks free":free<required?"Needs "+required+" free blocks":"No free save entries";
            return new SaveCardInfo(device,status,canSave,free,present:true,readable:true,archive:archive,looseTown:looseTown);
        }catch(Exception error){
            string detail=error.Message??"";
            bool missing=detail.StartsWith("No memory card")||detail.Contains("(-3)");
            bool other=detail.Contains("(-2)");
            return new SaveCardInfo(device,missing?"No memory card":other?"Not a memory card":"Card unavailable",present:!missing,otherDevice:other);
        }
    }
}

internal sealed class StartupTown
{
    internal readonly int Device;
    internal readonly string Name;
    private readonly int seed,sequence;
    private readonly ulong container,townId;

    internal StartupTown(int device,ulong container,GameState state)
    {
        Device=device;this.container=container;
        seed=state.Town.Seed;sequence=state.Sequence;townId=state.Town.Jobs.TownId;Name=state.Town.Name;
    }
    internal bool Matches(StartupTown? other)
        =>other!=null&&other.Device==Device&&other.container==container&&other.seed==seed&&other.sequence==sequence&&other.townId==townId;
    internal bool Matches(int device,ulong serial,GameState state)
        =>device==Device&&serial==container&&state.Town.Seed==seed&&state.Sequence==sequence&&state.Town.Jobs.TownId==townId;
}

internal sealed class SaveCardInfo
{
    internal readonly int Device,FreeBlocks;
    internal readonly string Status;
    internal readonly bool CanSave,Present,Readable,HasArchive,HasLooseTown,OtherDevice;
    internal SaveCardInfo(int device,string status,bool canSave=false,int freeBlocks=0,bool present=false,bool readable=false,bool archive=false,bool looseTown=false,bool otherDevice=false)
    {Device=device;Status=status;CanSave=canSave;FreeBlocks=freeBlocks;Present=present;Readable=readable;HasArchive=archive;HasLooseTown=looseTown;OtherDevice=otherDevice;}
}
