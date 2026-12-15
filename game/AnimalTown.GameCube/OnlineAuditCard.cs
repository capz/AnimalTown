using System;
using System.IO;
using System.Threading.Tasks;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Storage;

// Store the mandatory audit flag outside the online checkpoint. Every
// intermediate checkpoint can replace the town without releasing the lock.
internal static class OnlineAuditCard
{
    private const int Magic=0x31554441;
    private const string Marker=TownDataDeletion.AuditMarker;
    private static readonly byte[] NoArtwork=new byte[0];

    internal static bool Pending(GameState home)
    {
        using var card=SaveCards.Mount();
        var storage=Open(card,SaveCards.Device);
        return Read(storage,home.Town.Jobs.TownId,card.ReadContainerSerial())!=null;
    }

    internal static bool VerifyService(GameState home,ulong container,string origin,string account)
    {
        using var card=MountBound(SaveCards.Device,container);
        var storage=Open(card,SaveCards.Device);
        if(Read(storage,home.Town.Jobs.TownId,container) is not Lock current)return false;
        RequireService(current,origin,account);
        return true;
    }

    internal static void Begin(GameState home,ulong container,string origin,string account)
    {
        int device=SaveCards.Device;
        using var card=MountBound(device,container);
        var storage=Open(card,device);
        var repository=new SaveRepository(storage);
        repository.VerifyRevision(home);
        ulong town=home.Town.Jobs.TownId;
        if(Read(storage,town,container) is Lock current){RequireService(current,origin,account);return;}
        if(town==0||!OnlineCardCredential.ValidOrigin(origin)||!OnlineCardCredential.Identifier(account))
            throw new IOException("invalid-town-audit-binding");
        var buffer=new byte[242];
        var writer=new OnlinePacketWriter(buffer);
        writer.Int(Magic);writer.Long(unchecked((long)town));writer.Long(unchecked((long)container));
        writer.Text(origin,71);writer.Text(account,36);
        var record=new byte[writer.Count];Array.Copy(buffer,record,record.Length);
        storage.Write(Marker,record);
        var saved=Read(storage,town,container)??throw new IOException("town-audit-lock-not-saved");
        RequireService(saved,origin,account);
    }

    internal static void Complete(GameState home,ulong container,string origin,string account)
    {
        int device=SaveCards.Device;
        using var card=MountBound(device,container);
        var storage=Open(card,device);
        var repository=new SaveRepository(storage);
        repository.VerifyRevision(home);
        if(Read(storage,home.Town.Jobs.TownId,container) is not Lock current)return;
        RequireService(current,origin,account);
        storage.Delete(Marker);
        if(Read(storage,home.Town.Jobs.TownId,container)!=null)throw new IOException("town-audit-lock-not-cleared");
    }

    private static CardSaveStorage Open(MemoryCard card,int device)
        =>new CardSaveStorage(card,NoArtwork,NoArtwork,device,initializeArchive:false);

    private static Lock? Read(CardSaveStorage storage,ulong town,ulong container)
    {
        byte[] record;
        try{record=storage.Read(Marker);}
        catch(FileNotFoundException){return null;}
        var reader=new OnlinePacketReader(record,0,record.Length);
        if(reader.Int()!=Magic||reader.Long()!=unchecked((long)town)||reader.Long()!=unchecked((long)container))
            throw new IOException("town-audit-card-changed");
        var result=new Lock(reader.Text(71),reader.Text(36));
        if(reader.Remaining!=0||!OnlineCardCredential.ValidOrigin(result.Origin)||!OnlineCardCredential.Identifier(result.Account))
            throw new IOException("invalid-town-audit-binding");
        return result;
    }

    private sealed class Lock
    {
        internal readonly string Origin,Account;
        internal Lock(string origin,string account){Origin=origin;Account=account;}
    }

    private static void RequireService(Lock current,string origin,string account)
    {if(current.Origin!=origin||current.Account!=account)throw new IOException("original-audit-service-required");}

    internal static void EnsureSelected(ulong container)
    {using var card=MountBound(SaveCards.Device,container);}

    private static MemoryCard MountBound(int device,ulong container)
    {
        if(device!=4&&device!=5)throw new IOException("town-audit-card-missing");
        SaveCards.WaitForMaintenance();
        var card=MemoryCard.Mount((StorageDevice)device,new MemoryCardIdentity("AMTE","01"));
        try
        {
            if(card.ReadContainerSerial()!=container)throw new IOException("town-audit-card-changed");
            return card;
        }
        catch{card.Dispose();throw;}
    }

#if ANIMALTOWN_ONLINE_PLAY
    internal static Task<bool> VerifySelectedAsync(ulong container)
    {
        int device=SaveCards.Device;
        return Task.Run(()=>
        {
            using var card=MountBound(device,container);
            return true;
        });
    }

    internal static Task<GameState> PublishAsync(OnlineCheckpointDownload download,GameState home,ulong container)
    {
        var expected=new OnlineCheckpointHome(home);
        int device=SaveCards.Device;
        return Task.Run(()=>Publish(download,expected,device,container));
    }

    private static GameState Publish(OnlineCheckpointDownload download,OnlineCheckpointHome expected,int device,ulong container)
    {
        using var card=MountBound(device,container);
        var repository=new SaveRepository(Open(card,device));
        var published=download.Publish(repository,expected);
        repository.VerifyRevision(new OnlineCheckpointHome(published));
        if(card.ReadContainerSerial()!=container)throw new IOException("town-audit-card-changed");
        return published;
    }

    internal static Task<string> FingerprintAsync(GameState home,ulong container)
    {
        var expected=new OnlineCheckpointHome(home);
        int device=SaveCards.Device;
        return Task.Run(()=>Fingerprint(expected,device,container));
    }

    private static string Fingerprint(OnlineCheckpointHome expected,int device,ulong container)
    {
        using var card=MountBound(device,container);
        var repository=new SaveRepository(Open(card,device));
        repository.VerifyRevision(expected);
        var snapshot=repository.Load()??throw new IOException("town-audit-card-unreadable");
        if(snapshot.Sequence!=expected.Sequence||snapshot.ActiveProfile!=expected.Profile||snapshot.Town.Jobs.TownId!=expected.TownId||
            snapshot.Town.Seed!=expected.Seed||snapshot.Town.TownLinkCode!=expected.LinkCode||snapshot.Town.CardContainerId!=expected.ContainerId)
            throw new IOException("town-audit-card-changed");
        using var export=repository.OpenCheckpointExport(snapshot);
        using var hash=new OnlineCheckpointHash();
        var buffer=new byte[16384];
        try
        {
            int count;
            while((count=export.Read(buffer,0,buffer.Length))!=0)hash.Append(buffer,0,count);
            if(card.ReadContainerSerial()!=container)throw new IOException("town-audit-card-changed");
            return hash.Complete();
        }
        finally{Array.Clear(buffer,0,buffer.Length);}
    }
#endif
}
