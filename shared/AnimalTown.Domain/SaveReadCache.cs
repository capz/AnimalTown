namespace AnimalTown;

// Success means every byte was physically read back before the new directory
// became authoritative. False is permitted only before making any change.
public interface ISaveBatchStorage
{
    bool TryWriteBatch(string[] names,byte[][] values,int count);
}

// One exclusive card transaction only. Never reuse across saves or mounts.
// A write invalidates BEFORE touching storage, including when it throws: its
// first verification read must always go to the physical card.
public sealed class SaveReadCache : ISaveStorage,ISaveMirrorStorage,ISaveSnapshotStorage,ISaveVerifiedPrefixStorage,ISaveWritePreparationStorage,ITownCardBindingStorage,IPagedMailboxStorage
{
    private readonly ISaveStorage storage;
    private readonly string?[] names=new string?[24];
    private readonly byte[]?[] data=new byte[]?[24];
    private int bytes,next;
    private const int BatchLimit=32768;
    private string[]? pendingNames;
    private byte[][]? pendingData;
    private int pendingCount,pendingBytes;

    internal void BeginBatch()
    {
        if(storage is not ISaveBatchStorage)return;
        const int slots=2*(IncrementalSaveCodec.Count+1);
        pendingNames=new string[slots];
        pendingData=new byte[slots][];
    }
    internal void DiscardBatch()
    {
        pendingNames=null;pendingData=null;pendingCount=pendingBytes=0;
    }
    private byte[]? Pending(string name)
    {
        for(int i=0;i<pendingCount;i++)if(pendingNames![i]==name)return pendingData![i];
        return null;
    }
    internal void Flush()
    {
        var keys=pendingNames;
        var values=pendingData;
        int count=pendingCount;
        DiscardBatch();
        if(keys==null||values==null||count==0)return;
        if(((ISaveBatchStorage)storage).TryWriteBatch(keys,values,count))return;
        // Fragmented/full cards retain the original checked publication order.
        for(int i=0;i<count;i++){
            storage.Write(keys[i],values[i]);
            var actual=storage.Read(keys[i]);
            if(actual.Length!=values[i].Length)throw new IOException("Save readback length differs");
            for(int j=0;j<actual.Length;j++)if(actual[j]!=values[i][j])throw new IOException("Save readback differs");
        }
    }
    public SaveReadCache(ISaveStorage storage){this.storage=storage;}
    public bool SupportsMailboxPages=>storage is IPagedMailboxStorage paged&&paged.SupportsMailboxPages;
    public Func<string,byte[]> ReopenMailboxReader()=>storage is IPagedMailboxStorage paged?paged.ReopenMailboxReader():storage.Read;
    public void PrepareTownBinding(Town town)
    {
        if(storage is ITownCardBindingStorage binding)binding.PrepareTownBinding(town);
    }
    public bool TryCopyMirror(string source,string mirror,int length)
    {
        if(storage is not ISaveMirrorStorage pages)return false;
        Flush();
        for(int i=0;i<names.Length;i++)if(names[i]==mirror){bytes-=data[i]!.Length;data[i]=null;names[i]=null;}
        return pages.TryCopyMirror(source,mirror,length);
    }
    public void PrepareWrite(){if(storage is ISaveWritePreparationStorage preparation)preparation.PrepareWrite();}
    public byte[] Read(string name)
    {
        var staged=Pending(name);
        if(staged!=null)return staged;
        if(MailboxPages.IsPageFile(name))return storage.Read(name);
        for(int i=0;i<names.Length;i++)if(names[i]==name)return data[i]!;
        var value=storage.Read(name);
        if(value.Length<=8192){
            while(bytes+value.Length>65536||data[next]!=null){
                bytes-=data[next]?.Length??0;data[next]=null;names[next]=null;
                next=(next+1)%names.Length;
            }
            names[next]=name;data[next]=value;bytes+=value.Length;next=(next+1)%names.Length;
        }
        return value;
    }
    public bool Matches(string name,byte[]? expected,int sequence,int length,uint checksum,bool ignoreSequence)
    {if(Pending(name)==null&&storage is ISaveSnapshotStorage verified){return verified.Matches(name,expected,sequence,length,checksum,ignoreSequence);}var actual=Read(name);if(actual.Length!=length)return false;if(sequence>=0){int seq=0;for(int i=0;i<4;i++)seq|=actual[16+i]<<(i*8);if(seq!=sequence||SaveCodec.Crc(actual,0,actual.Length-4)!=checksum)return false;}if(expected!=null)for(int i=0;i<actual.Length;i++)if(!(ignoreSequence&&(i>=16&&i<20||i>=actual.Length-4))&&actual[i]!=expected[i])return false;return true;}
    public byte[] ReadVerifiedPrefix(string name,int count,int sequence,int length,uint checksum)
    {
        if(storage is ISaveVerifiedPrefixStorage verified){return verified.ReadVerifiedPrefix(name,count,sequence,length,checksum);}
        var bytes=Read(name);if(count<0||count>length||bytes.Length!=length||length<32)throw new InvalidOperationException("Invalid save prefix length");
        int seq=0,crc=0;for(int i=0;i<4;i++){seq|=bytes[16+i]<<(i*8);crc|=bytes[length-4+i]<<(i*8);}
        if(seq!=sequence||(uint)crc!=checksum||SaveCodec.Crc(bytes,0,length-4)!=checksum)throw new InvalidOperationException("Invalid save prefix reference");
        var prefix=new byte[count];Array.Copy(bytes,prefix,count);return prefix;
    }
    public void Write(string name,byte[] value)
    {
        for(int i=0;i<names.Length;i++)if(names[i]==name){bytes-=data[i]!.Length;data[i]=null;names[i]=null;}
        if(pendingNames!=null){
            if(pendingCount==pendingNames.Length||pendingBytes+value.Length>BatchLimit||Pending(name)!=null)Flush();
            else{
                pendingNames[pendingCount]=name;
                pendingData![pendingCount++]=value;
                pendingBytes+=value.Length;
                return;
            }
        }
        storage.Write(name,value);
    }
}
