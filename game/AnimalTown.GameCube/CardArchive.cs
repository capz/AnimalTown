using System;
using System.IO;
using AnimalTown;
using Dolphin.Storage;

// Two alternating backing names permit verified growth without replacing the
// sole authoritative file. Epoch publication precedes deletion of the old file.
// Normal towns still reserve 32 blocks; mail expands only when actually needed.
internal sealed class CardArchive
{
    private const string Container="AnimalTown",Expanded="AnimalTown2",Marker="AT-Archive";
    private readonly MemoryCard card;
    private readonly VillagerCardFiles villagers;
    private readonly bool preserveVillagerLayout;
    private readonly int device;
    private readonly byte[] banner,icon;
    private GameState? textReuse;
    private TownCardRecords? store;
    private string container=Container;
    private bool unverifiedLegacyTarget;
    internal void ReuseTextFrom(GameState state){textReuse=state;}
    private int phase,epoch,growBlocks;
    internal CardArchive(MemoryCard card,byte[] banner,byte[] icon,int device,GameState? textReuse=null,bool preserveVillagerLayout=false,bool initializeArchive=true,bool directoryOnly=false,bool cacheBlocks=false)
    {
        this.card=card;this.banner=banner;this.icon=icon;this.device=device;this.textReuse=textReuse;this.preserveVillagerLayout=preserveVillagerLayout;
        var entries=card.GetEntries();bool legacy=false;foreach(var entry in entries)legacy|=SplitSaveCodec.IsFile(entry.Name);
        villagers=new VillagerCardFiles(card,banner,icon,entries);
        // A source growth intent also permits recovery of a target whose
        // initial zero filling was interrupted before it had a checkpoint.
        bool retry=true;
        for(int pass=0;pass<2&&retry;pass++){
            retry=false;
            for(int i=0;i<entries.Length;i++){
                string name=entries[i].Name;if(name!=Container&&name!=Expanded)continue;
                try{
                    ICardBlockStorage backing=new NativeCardBlocks(device,false,banner,icon,name);
                    if(cacheBlocks)backing=new SaveBlockCache(backing);
                    var candidate=new TownCardRecords(backing,initializeArchive&&!legacy,directoryOnly);
                    ReadMarker(candidate,out int p,out int e,out int growth);
                    if(p>0&&(store==null||phase==0||e>epoch||e==0&&epoch==0&&name==Expanded)){store=candidate;container=name;phase=p;epoch=e;growBlocks=growth;}
                    else if(store==null&&name==Container){store=candidate;container=name;}
                }catch(IOException){
                    retry=true;
                    // Creation can stop midway through zero filling, before either
                    // root exists. The legacy files remain the read authority; a
                    // later write must validate that complete town before replacing
                    // this temporary target. Opening the card makes no writes.
                    if(legacy&&name==Container&&store==null){unverifiedLegacyTarget=true;continue;}
                    if(pass==1&&(store==null||phase!=3||name==container))throw;
                }
            }
        }
        if(store==null)foreach(var entry in entries)if(entry.Name==Expanded)throw new IOException("Unpublished expanded archive has no source; data kept");
    }
    private static int Number(byte[] bytes,int at)
    {int n=0;for(int i=0;i<4;i++)n|=bytes[at+i]<<(i*8);return n;}
    private static byte[] MarkerBytes(int p,int e,int growth=0)
    {var bytes=new byte[growth>0?9:5];bytes[0]=(byte)p;for(int i=0;i<4;i++)bytes[1+i]=(byte)((uint)e>>(i*8));if(growth>0)for(int i=0;i<4;i++)bytes[5+i]=(byte)((uint)growth>>(i*8));return bytes;}
    private static void ReadMarker(TownCardRecords records,out int p,out int e,out int growth)
    {
        if(records.ArchiveMarker(out p,out e,out growth)){if(p<1||p>3||e<0||p==3&&(growth<32||growth>2048))throw new IOException("Invalid archive root publication");return;}
        p=e=growth=0;foreach(string name in records.Names())if(name==Marker){var b=records.Read(name);if(b.Length!=1&&b.Length!=5&&b.Length!=9||b[0]<1||b[0]>3)throw new IOException("Invalid archive publication marker");p=b[0];e=b.Length>=5?Number(b,1):0;growth=b.Length==9?Number(b,5):0;if(e<0||p==3&&(growth<32||growth>2048))throw new IOException("Invalid archive growth intent");return;}
    }
    private void PublishMarker(int value,int generation,int growth=0)
    {store!.SetArchiveMarker(value,generation,growth);ReadMarker(store,out int readPhase,out int readEpoch,out int readGrowth);if(readPhase!=value||readEpoch!=generation||readGrowth!=growth)throw new IOException("Archive root publication differs");phase=value;epoch=generation;growBlocks=growth;}
    private static bool Known(string name)=>SplitSaveCodec.IsFile(name)||name==TownDataDeletion.Marker||name=="options"||name=="dev_config";
    private bool Published=>phase>0;
    internal string PublishedName=>Published?container:"";
    internal bool HasArchivedSettings=>Published&&(Archived("options")||Archived("dev_config"));
    internal void EraseTownKeepingSettings()
    {
        if(!HasArchivedSettings)throw new InvalidOperationException();
        store!.KeepSettingsOnly(epoch);
    }
    internal string[] SharedNames()
    {
        string[] shared;
        if(Published)shared=store!.Names();
        else{
            var entries=card.GetEntries();
            shared=new string[entries.Length];
            for(int i=0;i<entries.Length;i++)shared[i]=entries[i].Name;
        }
        return shared;
    }
    internal string[] Names()
    {
        var shared=SharedNames();
        var names=new string[shared.Length+2*GameState.ProfileCount];
        Array.Copy(shared,0,names,0,shared.Length);
        int count=shared.Length;
        for(int slot=0;slot<GameState.ProfileCount;slot++){
            if(!villagers.Exists(slot))continue;
            byte[][]? banks=null;
            try{banks=villagers.Read(slot);}catch(Exception){}
            for(int bank=0;bank<2;bank++){
                // An unreadable file still counts as town data and can be
                // removed by confirmed deletion. A missing bank is normal
                // during the first save, and must not block onboarding retry.
                if(banks!=null&&banks[bank].Length==0)continue;
                string name=VillagerCardFiles.BankName(slot,bank);
                bool listed=false;
                for(int i=0;i<shared.Length;i++)if(shared[i]==name){listed=true;break;}
                if(!listed)names[count++]=name;
            }
        }
        var result=new string[count];
        Array.Copy(names,0,result,0,count);
        return result;
    }

    private bool Archived(string name)
    {
        return store!.Contains(name);
    }

    internal byte[] Read(string name)
    {
        if(!Published)return card.ReadAllBytes(name);
        int slot=VillagerCardFiles.SlotForBank(name);
        if(slot<0||Archived(name))return store!.Read(name);
        int bank=name[name.Length-1]-'0';
        if(!villagers.Exists(slot))throw new FileNotFoundException(name);
        var bytes=villagers.Read(slot)[bank];
        if(bytes.Length==0)throw new FileNotFoundException(name);
        return bytes;
    }

    internal void PrepareWrite()
    {
        bool migration=!Published||phase!=2;
        EnsureWritable();
        // EnsureWritable's legacy validation/copy frames have returned before
        // the repository encodes another maximum-size economic record.
        if(migration)AnimalTown.Jobs.JobMemory.ReclaimTemporaryText?.Invoke();
    }
    internal byte[] ReadVerifiedPrefix(string name,int count,int sequence,int length,uint checksum)
    {
        if(Published&&(VillagerCardFiles.SlotForBank(name)<0||Archived(name)))return store!.ReadVerifiedPrefix(name,count,sequence,length,checksum);
        var bytes=Read(name);if(count<0||count>8192||count>length||length<32||bytes.Length!=length||Number(bytes,16)!=sequence||(uint)Number(bytes,length-4)!=checksum||SaveCodec.Crc(bytes,0,length-4)!=checksum)throw new IOException("Legacy prefix reference differs");
        var prefix=new byte[count];Array.Copy(bytes,prefix,count);return prefix;
    }
    private sealed class LooseRecordWords : ISaveWordReader
    {
        private readonly byte[] bytes;
        internal LooseRecordWords(byte[] bytes){this.bytes=bytes;}
        public int ReadWord(int byteOffset)=>Number(bytes,byteOffset);
    }
    internal ISaveWordReader OpenVerifiedRecord(string name,int sequence,int length,uint checksum)
    {
        if(Published)return store!.OpenVerifiedRecord(name,sequence,length,checksum);
        var bytes=Read(name);
        if(length<32||bytes.Length!=length||Number(bytes,16)!=sequence||(uint)Number(bytes,length-4)!=checksum||SaveCodec.Crc(bytes,0,length-4)!=checksum)throw new IOException("Legacy record reference differs");
        return new LooseRecordWords(bytes);
    }
    internal bool TryCopyMirror(string source,string mirror,int length)
    {
        if(!Published||VillagerCardFiles.SlotForBank(source)>=0||VillagerCardFiles.SlotForBank(mirror)>=0)return false;
        EnsureWritable();
        try{store!.CopyPages(store,source,mirror,length);}
        catch(IOException e){
            if(e.Message!="Card container has insufficient reserved space")throw;
            Grow(GrowthSize(length));EnsureWritable();store!.CopyPages(store,source,mirror,length);
        }
        return true;
    }
    private void WriteShared(string name,byte[] bytes)
    {
        try{store!.Write(name,bytes);}
        catch(IOException e){if(e.Message!="Card container has insufficient reserved space")throw;Grow(GrowthSize(bytes.Length));EnsureWritable();store!.Write(name,bytes);}
    }
    internal void Write(string name,byte[] bytes)
    {
        EnsureWritable();
        int slot=VillagerCardFiles.SlotForBank(name);
        // Travel can retain an existing archived villager until the next
        // explicit migration. A vacancy never authorizes a new shared profile.
        if(slot<0||!SplitSaveCodec.IsCreatedProfileRecord(slot,bytes)||
            preserveVillagerLayout&&!villagers.Exists(slot)&&Archived(name)&&
            SplitSaveCodec.IsCreatedProfileRecord(slot,store!.Read(name))){
            WriteShared(name,bytes);
            return;
        }
        // Finish moving the old committed bytes before replacing either bank.
        MoveArchivedBanks(slot);
        var banks=villagers.Exists(slot)?villagers.Read(slot):new[]{new byte[0],new byte[0]};
        banks[name[name.Length-1]-'0']=bytes;
        villagers.Write(slot,banks);
    }

    // The verified archive owns both banks until the existing migration
    // code has replaced and verified the dedicated villager entry once.
    internal int StagedVillagers {get;private set;}
    internal bool TryWriteBatch(string[] names,byte[][] values,int count)
    {
        if(phase!=2||preserveVillagerLayout||!store!.TryWriteBatch(names,values,count))return false;
        // Only defer refresh of existing browser entries. Creation, vacancy
        // and migration of legacy layouts keep their original error handling.
        for(int i=0;i<count;i++){
            int slot=VillagerCardFiles.SlotForBank(names[i]);
            if(slot>=0&&villagers.Exists(slot)&&SplitSaveCodec.IsCreatedProfileRecord(slot,values[i])&&
                Archived(VillagerCardFiles.BankName(slot,0))&&Archived(VillagerCardFiles.BankName(slot,1)))
                StagedVillagers|=1<<slot;
        }
        return true;
    }

    private bool MoveArchivedBanks(int slot)
    {
        var first=VillagerCardFiles.BankName(slot,0);
        var second=VillagerCardFiles.BankName(slot,1);
        bool hasFirst=Archived(first),hasSecond=Archived(second);
        if(!hasFirst&&!hasSecond)return false;
        var banks=villagers.Exists(slot)?villagers.Read(slot):new[]{new byte[0],new byte[0]};
        bool needsWrite=false;
        for(int bank=0;bank<2;bank++){
            if(!(bank==0?hasFirst:hasSecond))continue;
            var bytes=store!.Read(bank==0?first:second);
            needsWrite=!SameBytes(bytes,banks[bank])||needsWrite;
            banks[bank]=bytes;
        }
        if(needsWrite)villagers.Write(slot,banks);
        // A bank stays authoritative in the archive until its external copy
        // has been verified. Either location yields the same committed bytes.
        store!.DeletePair(first,second);
        return true;
    }

    internal bool UpdateVillagerFiles(GameState state,int deferred=0)
    {
        EnsureWritable();
        bool changed=false;
        for(int slot=0;slot<GameState.ProfileCount;slot++){
            if(state.Profiles[slot].Created||!villagers.Exists(slot))continue;
            // Both banks have been verified by the repository. Keep the
            // empty-slot records for its manifests and release the browser entry.
            byte[][]? banks=null;
            for(int bank=0;bank<2;bank++){
                string name=VillagerCardFiles.BankName(slot,bank);
                if(Archived(name))continue;
                banks??=villagers.Read(slot);
                if(banks[bank].Length==0||SplitSaveCodec.IsCreatedProfileRecord(slot,banks[bank]))
                    throw new IOException("Cannot release a card entry containing a villager");
                WriteShared(name,banks[bank]);
                Match(banks[bank],store!.Read(name));
            }
            villagers.Delete(slot);changed=true;
        }
        for(int slot=0;slot<GameState.ProfileCount;slot++)
            if(state.Profiles[slot].Created&&(deferred&(1<<slot))==0)changed=MoveArchivedBanks(slot)||changed;
        return changed;
    }

    internal void CompleteMenuSave(byte[] commit,int deferred,byte[]? snapshot)
    {
        // Never migrate, expand, or initialize an archive for an optional
        // overlay. A different publication takes precedence over queued work.
        if(phase!=2)return;
        for(int bank=0;bank<2;bank++)
            if(!store!.Matches(SplitSaveCodec.FileName(SplitSaveCodec.Commit,bank),commit,-1,commit.Length,0,false))return;
        // The archive remains authoritative until the SDK journal and
        // physical readback succeed. A cut leaves an ordinary migration.
        for(int slot=0;slot<GameState.ProfileCount;slot++)
            if((deferred&(1<<slot))!=0)MoveArchivedBanks(slot);
        if(snapshot==null)return;
        SaveFootsteps(snapshot);
    }

    private void SaveFootsteps(byte[] snapshot)
    {
        try{
            if(store!.Matches(FootstepCheckpoint.Name,snapshot,-1,snapshot.Length,0,true))return;
        }catch(IOException){/* A damaged optional record can be replaced. */}
        store!.Write(FootstepCheckpoint.Name,snapshot);
    }

    internal void MigrateSettings()
    {
        // Settings migration can retry on a later save if the card is full.
        CardSettingsStorage.TryMigrate(card,this,CardSettingsStorage.VideoFile,UserOptionsStorage.FileName);
        CardSettingsStorage.TryMigrate(card,this,CardSettingsStorage.DebugFile,DevConfigStorage.FileName);
    }

    // Keep archived originals during the older archive-to-archive migration.
    // Its cleanup compares those bytes against the source before retiring it.
    internal byte[]? ReadArchivedSetting(string name)
        =>phase==2&&Archived(name)?store!.Read(name):null;

    internal void RemoveArchivedSetting(string name)
    {
        if(phase==2&&Archived(name))store!.Delete(name);
    }

    internal void Delete(string name)
    {
        EnsureWritable();
        int slot=VillagerCardFiles.SlotForBank(name);
        if(slot>=0)villagers.Delete(slot); // Used only by confirmed whole-town deletion.
        store!.Delete(name);
    }

    private static bool SameBytes(byte[] a,byte[] b)
    {
        if(a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
        return true;
    }
    internal static void Match(byte[] a,byte[] b)
    {
        if(!SameBytes(a,b))throw new IOException("Card save readback differs");
    }
    internal bool Matches(string name,byte[]? expected,int sequence,int length,uint checksum,bool ignoreSequence)
    {
        // As in Read, an archived bank stays authoritative until its verified
        // external copy replaces it. Shared records retain streaming readback.
        if(Published&&(VillagerCardFiles.SlotForBank(name)<0||Archived(name)))
            return store!.Matches(name,expected,sequence,length,checksum,ignoreSequence);
        var actual=Read(name);
        if(actual.Length!=length||expected!=null&&expected.Length!=length)return false;
        if(sequence>=0&&(length<20||Number(actual,16)!=sequence||
            (uint)Number(actual,length-4)!=checksum||SaveCodec.Crc(actual,0,length-4)!=checksum))return false;
        for(int i=0;i<actual.Length&&expected!=null;i++)
            if(!(ignoreSequence&&(i>=16&&i<20||i>=actual.Length-4))&&actual[i]!=expected[i])return false;
        return true;
    }
    private int RecordLength(string name)=>store!.Length(name);
    private int GrowthSize(int incoming)
    {
        long total=16L*8192+2L*incoming;foreach(string name in store!.Names())total+=RecordLength(name);
        int required=Math.Max(store.CapacityBlocks*2,(int)((total+8191)/8192)),rounded=32;
        while(rounded<required&&rounded<2048)rounded*=2;
        if(required>2048)throw new IOException("The town needs more card space. Existing saves are kept.");return rounded;
    }
    private void Grow(int blocks)
    {
        if(epoch==int.MaxValue)throw new IOException("Archive generation exhausted");
        var source=store!;string targetName=container==Container?Expanded:Container;
        // Written before target creation, this proves which file is temporary.
        if(phase!=3)PublishMarker(3,epoch,blocks);else blocks=growBlocks;
        var artBanner=banner.Length>0?banner:File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3"));
        var artIcon=icon.Length>0?icon:File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3"));
        TownCardRecords target;
        try{
            var backing=new NativeCardBlocks(device,false,artBanner,artIcon,targetName);
            target=new TownCardRecords(backing,true);ReadMarker(target,out int published,out _,out _);
            if(published!=0||backing.Blocks!=blocks)throw new InvalidOperationException("Growth target needs recovery; both archives were kept");
        }catch(FileNotFoundException){target=new TownCardRecords(new NativeCardBlocks(device,true,artBanner,artIcon,targetName,blocks),true);}
        catch(IOException){
            // The durable source intent authorizes recreating only this
            // alternate temporary file; the complete source is still intact.
            bool exists=false;foreach(var entry in card.GetEntries())if(entry.Name==targetName)exists=true;
            if(exists)card.Delete(targetName);
            target=new TownCardRecords(new NativeCardBlocks(device,true,artBanner,artIcon,targetName,blocks),true);
        }
        foreach(string name in source.Names())if(name!=Marker)target.CopyFrom(source,name);
        target.SetArchiveMarker(1,epoch+1,0);ReadMarker(target,out int readPhase,out int readEpoch,out _);if(readPhase!=1||readEpoch!=epoch+1)throw new IOException("Expanded archive publication differs");
        store=target;container=targetName;phase=1;epoch++;growBlocks=0;Cleanup();
    }
    private sealed class Legacy : ISaveStorage,IArchivePages
    {
        private readonly MemoryCard card;
        private readonly int device;
        private readonly MemoryCardEntry[] entries;
        internal Legacy(MemoryCard card,int device,MemoryCardEntry[] entries)
        {this.card=card;this.device=device;this.entries=entries;}
        public int Length(string name)
        {
            foreach(var entry in entries)if(entry.Name==name)return entry.Length;
            throw new FileNotFoundException(name);
        }
        public void ReadPage(string name,int length,int offset,byte[] page)
        {
            LoadingScreen.Pulse();
            if(CardBlockBridge.Io(device,name,5,offset,length,page)!=Math.Min(page.Length,length-offset))
                throw new IOException("Legacy card page read failed");
        }
        // Loose DNDSAVE1 entries have no archive hash. The copy is compared
        // byte-for-byte before publication and again before source deletion.
        public void ValidateHash(string name,uint hash){}
        public byte[] Read(string name)=>card.ReadAllBytes(name);
        public void Write(string name,byte[] bytes)=>throw new InvalidOperationException("Read-only");
    }
    private void EnsureWritable()
    {
        if(phase==3){Grow(growBlocks);return;}
        if(Published&&store!.CapacityBlocks<NativeCardBlocks.ReservedBlocks){Grow(NativeCardBlocks.ReservedBlocks);return;}
        if(Published){if(phase==1)Cleanup();return;}
        var entries=card.GetEntries();bool town=false,pending=false;
        foreach(var entry in entries){town|=SplitSaveCodec.IsFile(entry.Name);pending|=entry.Name==TownDataDeletion.Marker;}
        var legacy=new Legacy(card,device,entries);
        if(town&&!pending&&new SaveRepository(legacy).Load(textReuse)==null)throw new IOException("Existing save is incomplete; original files kept");
        if(unverifiedLegacyTarget){card.Delete(Container);unverifiedLegacyTarget=false;store=null;container=Container;}
        // SDK directory lengths describe logical DNDSAVE1 payloads. Leave
        // two maximum-record copies for copy-on-write without reading bodies.
        long capacityBytes=2L*8192,largest=0;
        foreach(var entry in entries)if(Known(entry.Name)){capacityBytes+=entry.Length;largest=Math.Max(largest,entry.Length);}
        capacityBytes+=largest*2;int blocks=NativeCardBlocks.ReservedBlocks;
        while((long)blocks*8192<capacityBytes&&blocks<2048)blocks*=2;
        if((long)blocks*8192<capacityBytes)throw new IOException("The town needs more card space. Existing saves are kept.");
        if(store!=null&&store.CapacityBlocks<blocks){
            // Nothing from this unpublished copy has authorized source-file
            // deletion. A verified legacy town still owns every source byte.
            card.Delete(container);store=null;container=Container;
        }
        if(store==null){
            var b=banner.Length>0?banner:File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3"));var i=icon.Length>0?icon:File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3"));store=new TownCardRecords(new NativeCardBlocks(device,true,b,i,Container,blocks),true);
        }
        while(true){
            try{foreach(var entry in entries)if(Known(entry.Name))store.CopyFrom(legacy,entry.Name);break;}
            catch(IOException e){
                if(e.Message!="Card container has insufficient reserved space"||store.CapacityBlocks>=2048)throw;
                // Fragmentation can exceed the initial logical-byte estimate.
                // Only the unpublished target is replaced; legacy files are
                // still complete and are verified again before publication.
                int larger=store.CapacityBlocks*2;card.Delete(container);
                store=new TownCardRecords(new NativeCardBlocks(device,true,banner.Length>0?banner:File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3")),icon.Length>0?icon:File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3")),container,larger),true);
            }
        }
        PublishMarker(1,epoch);Cleanup();
    }
    private void Cleanup()
    {
        var entries=card.GetEntries();
        var legacy=new Legacy(card,device,entries);
        foreach(var entry in entries)if(Known(entry.Name)){store!.VerifyFrom(legacy,entry.Name);card.Delete(entry.Name);}
        string other=container==Container?Expanded:Container;
        foreach(var entry in card.GetEntries())if(entry.Name==other){
            var old=new TownCardRecords(new NativeCardBlocks(device,false,banner,icon,other),true);ReadMarker(old,out _,out int oldEpoch,out _);
            if(oldEpoch>=epoch)throw new IOException("Conflicting archive generations kept");
            foreach(string name in old.Names())if(name!=Marker)store!.VerifyFrom(old,name);card.Delete(other);
        }
        PublishMarker(2,epoch);
    }
}
