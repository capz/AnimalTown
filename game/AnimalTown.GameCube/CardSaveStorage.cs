using AnimalTown;
using Dolphin.Storage;
using Dolphin.Timing;

internal sealed class CardSaveStorage : ISaveStorage,ISaveMirrorStorage,ISaveBatchStorage,ISaveSnapshotStorage,ISaveVerifiedPrefixStorage,ISaveVerifiedRecordStorage,ISaveWritePreparationStorage,ITownCardBindingStorage,IPagedMailboxStorage
{
    private readonly CardArchive archive;
    private readonly MemoryCard mountedCard;
    private readonly int device;
    public void PrepareTownBinding(Town town)
    {
        if(town.TownLinkCode.Length==0&&town.Jobs.Initialized)
            town.SetCardBinding(mountedCard.ReadContainerSerial(),
                Town.FormatCardBindingId(town.Jobs.TownId)+Town.FormatCardBindingId(unchecked((ulong)Clock.Timestamp)));
    }
    internal CardSaveStorage(MemoryCard card,byte[] banner,byte[] icon,int device,GameState? textReuse=null,bool preserveVillagerLayout=false,bool initializeArchive=true,bool cacheBlocks=false)
    {mountedCard=card;this.device=device;archive=new CardArchive(card,banner,icon,device,textReuse,preserveVillagerLayout,initializeArchive,cacheBlocks:cacheBlocks);}
    public bool SupportsMailboxPages=>true;
    public System.Func<string,byte[]> ReopenMailboxReader()
    {
        int selected=device;ulong serial=mountedCard.ReadContainerSerial();
        // Capture only card identity, never the mounted handle or archive buffers.
        return name=>ReadMailboxPage(selected,serial,name);
    }
    private static byte[] ReadMailboxPage(int selected,ulong expected,string name)
    {
        if(!MailboxPages.IsPageFile(name))throw new System.IO.IOException("Invalid inbox page request");
        SaveCards.WaitForMaintenance();
        using var card=MemoryCard.Mount((StorageDevice)selected,new MemoryCardIdentity("AMTE","01"));
        if(card.ReadContainerSerial()!=expected)throw new System.IO.IOException("Reinsert the original town card");
        return new CardArchive(card,new byte[0],new byte[0],selected,initializeArchive:false,directoryOnly:true).Read(name);
    }
    internal string[] Names()=>archive.Names();
    internal void Delete(string name)=>archive.Delete(name);
    internal int StagedVillagers=>archive.StagedVillagers;
    internal bool UpdateVillagerFiles(GameState state,int deferred=0)=>archive.UpdateVillagerFiles(state,deferred);
    internal void MigrateSettings()=>archive.MigrateSettings();
    internal void ReuseTextFrom(GameState state)=>archive.ReuseTextFrom(state);
    internal static void SaveTravelCheckpoint(SaveRepository repository,GameState state)
    {
        // The chooser's preview was read on an earlier mount. Verify the
        // selected town again before writing to a card that could have changed.
        var saved=repository.ReadTravelPreview();
        if(saved.TownId!=state.Town.Jobs.TownId)
            throw new System.InvalidOperationException("Town card changed. Return to title and reload.");
        repository.Save(state);
    }
    public bool TryWriteBatch(string[] names,byte[][] values,int count)=>archive.TryWriteBatch(names,values,count);
    public void PrepareWrite()=>archive.PrepareWrite();
    public bool TryCopyMirror(string source,string mirror,int length)=>archive.TryCopyMirror(source,mirror,length);
    public byte[] Read(string name)=>archive.Read(name);
    public byte[] ReadVerifiedPrefix(string name,int count,int sequence,int length,uint checksum)=>archive.ReadVerifiedPrefix(name,count,sequence,length,checksum);
    public ISaveWordReader OpenVerifiedRecord(string name,int sequence,int length,uint checksum)=>archive.OpenVerifiedRecord(name,sequence,length,checksum);
    public bool Matches(string name,byte[]? expected,int sequence,int length,uint checksum,bool ignoreSequence)=>archive.Matches(name,expected,sequence,length,checksum,ignoreSequence);
    public void Write(string name,byte[] bytes)=>archive.Write(name,bytes);
}
