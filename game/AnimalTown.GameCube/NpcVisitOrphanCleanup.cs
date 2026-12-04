using System;
using System.IO;
using AnimalTown;
using Dolphin.Storage;

// Finish only the destination half of an already accepted NPC return. This
// operation never settles money, advances clocks or schedules another visit.
internal static class NpcVisitOrphanCleanup
{
    private static bool Owned(MemoryCard card)
    {
        bool owned=false;
        foreach(var entry in card.GetEntries())
        {
            if(entry.Name==TownDataDeletion.Marker)throw new IOException("Finish town deletion before NPC visit cleanup.");
            if(TownDataDeletion.IsOnlineFile(entry.Name))owned=true;
        }
        return owned;
    }
    private static void RequireOrdinary(GameState playing)
    {
        if(!SaveCards.Enabled||playing.HostedCommerceLocked||playing.IsOnlineProjection||playing.Visiting||
            playing.Town.Jobs.Trip.Pending||playing.Town.Jobs.NpcMove.Pending)
            throw new IOException("Keep online-owned town cards for online reconciliation.");
    }
    private static bool Candidate(GameState playing,SavedNpcVisitGrant source,long now)
    {
        var receipt=playing.Town.Jobs.IncomingVisit(source.TownId);
        return source.TownId!=0&&source.TownId!=playing.Town.Jobs.TownId&&receipt!=null&&
            receipt.Destination==playing.Town.Jobs.TownId&&now>=receipt.ReturnAt&&source.OutboundId!=receipt.Id;
    }
    private sealed class Cards:IDisposable
    {
        internal readonly MemoryCard Selected,Source;
        internal readonly CardSaveStorage SelectedStorage;
        private readonly CardSaveStorage sourceStorage;
        internal readonly SaveRepository Home,Other;
        internal readonly SavedNpcVisitGrant Grant;
        internal Cards(GameState playing,byte[] banner,byte[] icon)
        {
            RequireOrdinary(playing);
            Selected=SaveCards.Mount();
            try
            {
                Source=MemoryCard.Mount((StorageDevice)(SaveCards.Device==4?5:4),new MemoryCardIdentity("AMTE","01"));
                RequireOwnership();
                SelectedStorage=new CardSaveStorage(Selected,banner,icon,SaveCards.Device,playing,preserveVillagerLayout:true,initializeArchive:false);
                sourceStorage=new CardSaveStorage(Source,new byte[0],new byte[0],SaveCards.Device==4?5:4,preserveVillagerLayout:true,initializeArchive:false);
                RequireNoDeletion();
                Home=new SaveRepository(SelectedStorage);Other=new SaveRepository(new ReadOnlyStorage(sourceStorage));
                Home.VerifyRevision(playing);Grant=Other.ReadNpcVisitGrant();
            }
            catch{Source?.Dispose();Selected.Dispose();throw;}
        }
        internal void RequireOwnership()
        {if(Owned(Selected)||!Owned(Source))throw new IOException("NPC return cleanup requires one ordinary selected town and its online-owned source.");}
        internal void RequireNoDeletion()
        {if(TownDataDeletion.Pending(SelectedStorage.Names())||TownDataDeletion.Pending(sourceStorage.Names()))throw new IOException("Finish town deletion before NPC visit cleanup.");}
        public void Dispose(){Source.Dispose();Selected.Dispose();}
    }
    internal static bool CanQueue(GameState playing,long now)
    {
        if(!playing.Town.Jobs.HasExpiredIncomingNpcVisit(now))return false;
        using var cards=new Cards(playing,new byte[0],new byte[0]);
        return Candidate(playing,cards.Grant,now);
    }
    internal static GameState Commit(GameState playing,byte[] banner,byte[] icon,long now)
    {
        using var cards=new Cards(playing,banner,icon);
        if(!Candidate(playing,cards.Grant,now))return playing;
        var candidate=cards.Home.Load(playing)??throw new IOException("The selected NPC visit card changed.");
        if(candidate.Sequence!=playing.Sequence||candidate.Town.Seed!=playing.Town.Seed||
            candidate.Town.Jobs.TownId!=playing.Town.Jobs.TownId||!Candidate(candidate,cards.Grant,now))
            throw new IOException("The selected NPC visit card changed.");
        var fresh=cards.Other.ReadNpcVisitGrant();
        if(fresh.TownId!=cards.Grant.TownId||fresh.Seed!=cards.Grant.Seed||fresh.Sequence!=cards.Grant.Sequence||
            fresh.OutboundId!=cards.Grant.OutboundId||fresh.OutboundDestination!=cards.Grant.OutboundDestination)
            throw new IOException("The NPC visit source card changed.");
        cards.RequireOwnership();
        cards.RequireNoDeletion();
        cards.Home.VerifyRevision(playing);
        if(!candidate.Town.Jobs.ClearExpiredOrphanNpcVisit(fresh,now))return playing;
        cards.Home.Save(candidate);cards.Home.VerifyRevision(candidate);return candidate;
    }
    // Keep the normal verified streaming readers while physically withholding
    // every write/migration capability from the linked peer repository.
    internal sealed class ReadOnlyStorage:ISaveStorage,ISaveSnapshotStorage,ISaveVerifiedPrefixStorage,ISaveVerifiedRecordStorage
    {
        private readonly CardSaveStorage source;
        internal ReadOnlyStorage(CardSaveStorage source){this.source=source;}
        public byte[] Read(string name)
        {
            if(name!=SplitSaveCodec.FileName(SplitSaveCodec.Commit,0)&&name!=SplitSaveCodec.FileName(SplitSaveCodec.Commit,1))
                throw new IOException("NPC cleanup requires a bounded verified peer read.");
            return source.Read(name);
        }
        public void Write(string name,byte[] bytes)=>throw new IOException("The NPC visit source is read-only.");
        public bool Matches(string name,byte[]? expected,int sequence,int length,uint checksum,bool ignoreSequence)=>source.Matches(name,expected,sequence,length,checksum,ignoreSequence);
        public byte[] ReadVerifiedPrefix(string name,int count,int sequence,int length,uint checksum)=>source.ReadVerifiedPrefix(name,count,sequence,length,checksum);
        public ISaveWordReader OpenVerifiedRecord(string name,int sequence,int length,uint checksum)=>source.OpenVerifiedRecord(name,sequence,length,checksum);
    }
}
