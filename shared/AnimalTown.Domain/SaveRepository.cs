using AnimalTown.Jobs;

namespace AnimalTown;

public enum OnlinePublicationStage
{
    None=0,SelectedHome=1,CommittedRecords=2,Decode=3,Ownership=4,CurrentManifest=5,
    ExistingPublication=6,ParentRevision=7,Write=8,Readback=9,Completed=10
}

// Capture the selected save on the application thread before assigning the
// publication to a worker. None of these fields depends on live town state.
public readonly struct OnlineCheckpointHome
{
    public readonly int Sequence,Seed,Profile;
    public readonly ulong TownId,ContainerId;
    public readonly string LinkCode;
    public OnlineCheckpointHome(GameState state)
    {
        if(state.IsOnlineProjection||state.Visiting)throw new InvalidOperationException("Select your home card before returning");
        Sequence=state.Sequence;Seed=state.Town.Seed;Profile=state.ActiveProfile;TownId=state.Town.Jobs.TownId;
        ContainerId=state.Town.CardContainerId;LinkCode=state.Town.TownLinkCode;
    }
}

// Copy a verified primary directly through the storage owner's page path.
public interface ISaveMirrorStorage
{
    bool TryCopyMirror(string source,string mirror,int length);
}

public interface ISaveStorage
{
    byte[] Read(string name);
    void Write(string name,byte[] bytes);
}

// Read-only card-picker metadata. A preview never owns another town, mailbox
// or economic ledger; the transfer still loads and validates private snapshots.
public sealed class SavedTownPreview
{
    public int Seed {get;}
    public int Sequence {get;}
    public ulong TownId {get;}
    private readonly string[] names;
    internal SavedTownPreview(int seed,int sequence,ulong townId,string[] names){Seed=seed;Sequence=sequence;TownId=townId;this.names=names;}
    public string NpcName(int slot){if((uint)slot>=names.Length)throw new ArgumentOutOfRangeException(nameof(slot));return names[slot];}
}

public readonly struct SavedVisitor
{
    public ulong TownId {get;}
    public int Slot {get;}
    public JobIdentity Identity {get;}
    public string Name {get;}
    public string Catchphrase {get;}
    public int Species {get;}
    public int Outfit {get;}
    public SavedVisitor(ulong townId,int slot,JobIdentity identity,string name,string catchphrase,int species,int outfit)
    {TownId=townId;Slot=slot;Identity=identity;Name=name;Catchphrase=catchphrase;Species=species;Outfit=outfit;}
}

// Reference manifests publish exact component revisions after readback.
// Changed records use the other copy; existing references remain intact until
// publication. Mirror repair follows publication, never overwriting its primary.
public sealed partial class SaveRepository
{
    private readonly ISaveStorage storage;
    public OnlinePublicationStage PublicationStage {get;private set;}
    public SaveRepository(ISaveStorage storage){this.storage=storage;}
    private static void Match(byte[] actual,byte[] expected)
    {if(actual.Length!=expected.Length)throw new InvalidOperationException("Save readback length differs");for(int i=0;i<actual.Length;i++)if(actual[i]!=expected[i])throw new InvalidOperationException("Save readback differs from snapshot");}
    private static void MatchSnapshot(GameState actual,GameState expected)
    {Match(SaveCodec.Encode(actual),SaveCodec.Encode(expected));}
    private byte[][] ReadParts(int bank)
    {var town=storage.Read(SplitSaveCodec.FileName(0,bank));var parts=new byte[SplitSaveCodec.ReadVersion(town)>=4?SplitSaveCodec.PartCount:4][];parts[0]=town;for(int i=1;i<parts.Length;i++)parts[i]=storage.Read(SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(i),bank));return parts;}
    private sealed class Current
    {
        internal required byte[] Commit;
        internal int Bank,Sequence,Seed;
        internal IncrementalSaveCodec.Manifest? References;
    }
    private Current? ReadHead(int bank)
    {
        try{
            var bytes=storage.Read(SplitSaveCodec.FileName(SplitSaveCodec.Commit,bank));
            var r=new SplitSaveCodec.Reader(bytes,SplitSaveCodec.Commit);
            var head=new Current{Commit=bytes,Bank=bank,Sequence=r.Sequence,Seed=r.Seed};
            if(r.Version>=5)head.References=IncrementalSaveCodec.Read(bytes,bank);
            return head;
        }catch(Exception){return null;}
    }
    private Current? NewestManifest()
    {
        var first=ReadHead(0);var second=ReadHead(1);
        return first==null||second!=null&&second.Sequence>first.Sequence?second:first;
    }
    private byte[] ReadReference(IncrementalSaveCodec.Manifest m,int part,bool remember=false)
    {
        for(int copy=0;copy<2;copy++)try{
            int bank=m.Banks[part]^copy;
            var bytes=storage.Read(SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(part),bank));
            IncrementalSaveCodec.Verify(m,part,bytes);if(remember)m.Banks[part]=bank;return bytes;
        }catch(Exception){}
        throw new InvalidOperationException("No valid copy of a referenced save record");
    }
    private byte[][] ReadReferenced(IncrementalSaveCodec.Manifest m)
    {var parts=new byte[m.Parts][];for(int i=0;i<parts.Length;i++)parts[i]=ReadReference(m,i);return parts;}
    private GameState DecodeReference(IncrementalSaveCodec.Manifest m,Town? snapshot=null,Jobs.OfflineJobLedger? textMemo=null)
    {
        var wire=ReadReferenced(m);
        var parts=IncrementalSaveCodec.Restore(m,wire,out bool hasClock,out long clock,verified:true);
        var decoded=SplitSaveCodec.DecodeProfiles(parts,snapshot,textMemo,m.Sequences[2],hasClock,clock,
            m.Parts==IncrementalSaveCodec.Count?wire:null,m.Inbox,m.Inbox==null?null:MailboxReader());
        if(snapshot==null&&(wire[0][4]==17||wire[0][4]==15||wire[0][4]==13&&decoded.Town.ChosenName.Length==0))
            FootstepCheckpoint.Restore(storage,decoded);
        return decoded;
    }
    public GameState? Load()=>Load(null);
    // Read the foreign town's committed resident roster without constructing
    // that town or decoding its mail, jobs, and inventory.
    public SavedVisitor[] ReadVisitors(ulong localTownId,int limit=Town.VisitorCount)
    {
        if((uint)limit>Town.LocalResidentCount)throw new ArgumentOutOfRangeException(nameof(limit));
        var visitors=new SavedVisitor[0];
        if(limit==0)return visitors;
        int sequence=-1;
        for(int bank=0;bank<2;bank++)try{
            var commit=storage.Read(SplitSaveCodec.FileName(SplitSaveCodec.Commit,bank));
            var header=new SplitSaveCodec.Reader(commit,SplitSaveCodec.Commit);
            if(header.Sequence<=sequence)continue;
            if(header.Version>=5){
                var manifest=IncrementalSaveCodec.Read(commit,bank);
                var names=SplitSaveCodec.PreviewNpcNames(ReadReference(manifest,0));
                for(int part=1;part<manifest.Parts;part++)if(part!=manifest.LedgerPart)VerifyPreviewReference(manifest,part);
                visitors=ReadVisitorReference(manifest,names,localTownId,limit);
            }else if(header.Version==4){
                var parts=ReadParts(bank);
                SplitSaveCodec.VerifyCommitted(commit,parts);
                var names=SplitSaveCodec.PreviewNpcNames(parts[0]);
                visitors=ReadVisitorEconomy(parts[2],names,localTownId,limit,header.Sequence,header.Seed);
            }else continue;
            sequence=header.Sequence;
        }catch(Exception){}
        return visitors;
    }
    private SavedVisitor[] ReadVisitorReference(IncrementalSaveCodec.Manifest manifest,string[] names,ulong localTownId,int limit)
    {
        int part=manifest.LedgerPart,kind=SplitSaveCodec.RecordKind(part);
        int sequence=manifest.Sequences[part],length=manifest.Lengths[part];
        if(storage is not ISaveVerifiedRecordStorage verified)
            return ReadVisitorEconomy(ReadReference(manifest,part),names,localTownId,limit,sequence,manifest.Seed,kind);
        for(int copy=0;copy<2;copy++)try{
            var source=verified.OpenVerifiedRecord(SplitSaveCodec.FileName(kind,manifest.Banks[part]^copy),sequence,length,manifest.Checksums[part]);
            return ReadVisitorEconomy(new VisitorRosterReader(source,length),length,names,localTownId,limit,sequence,manifest.Seed,kind);
        }catch(Exception){}
        throw new InvalidOperationException("No valid copy of the saved resident roster");
    }
    private static SavedVisitor[] ReadVisitorEconomy(byte[] bytes,string[] names,ulong localTownId,int limit,int sequence,int seed,int kind=SplitSaveCodec.ShopStates)
        =>ReadVisitorEconomy(new VisitorRosterReader(bytes),bytes.Length,names,localTownId,limit,sequence,seed,kind);
    private static SavedVisitor[] ReadVisitorEconomy(VisitorRosterReader reader,int length,string[] names,ulong localTownId,int limit,int sequence,int seed,int kind=SplitSaveCodec.ShopStates)
    {
        if(reader.Int()!=SplitSaveCodec.Magic||reader.Int()!=4||!Catalog.SupportsVersion(reader.Int())||
            reader.Int()!=kind||reader.Int()!=sequence||reader.Int()!=seed||reader.Int()!=length)
            throw new InvalidOperationException("Mixed economic reference");
        if(kind==SplitSaveCodec.JobData)reader.Skip(IncrementalSaveCodec.JobHeaderWords);
        else {reader.Range(0,int.MaxValue);reader.Range(6,12);reader.Skip(12);reader.Skip(reader.Range(154,154));}
        if(reader.Position==(length-4)/4)return new SavedVisitor[0];
        int words=reader.Range(7,OfflineJobLedger.MaximumWords);
        if(reader.Position+words!=(length-4)/4)throw new InvalidOperationException("Truncated economic job ledger");
        return OfflineJobLedger.ReadVisitorRoster(reader,names,localTownId,limit);
    }
    public SavedTownPreview ReadTravelPreview()
    {
        SavedTownPreview? best=null;
        for(int bank=0;bank<2;bank++)try{
            var manifest=IncrementalSaveCodec.Read(storage.Read(SplitSaveCodec.FileName(SplitSaveCodec.Commit,bank)),bank);
            if(best!=null&&manifest.Sequence<=best.Sequence)continue;
            best=PreviewReference(manifest);
        }catch(Exception){}
        return best??throw new InvalidOperationException("Open and save both towns in this version before travelling");
    }
    private SavedTownPreview PreviewReference(IncrementalSaveCodec.Manifest manifest)
    {
        var names=SplitSaveCodec.PreviewNpcNames(ReadReference(manifest,0));
        ulong identity=ReferencedTownIdentity(manifest);if(identity==0)throw new InvalidOperationException("Missing saved town identity");
        for(int part=1;part<manifest.Parts;part++)if(part!=manifest.LedgerPart)VerifyPreviewReference(manifest,part);
        return new SavedTownPreview(manifest.Seed,manifest.Sequence,identity,names);
    }
    private void VerifyPreviewReference(IncrementalSaveCodec.Manifest manifest,int part)
    {
        if(manifest.Lengths[part]>8192&&storage is ISaveSnapshotStorage)LargeReference(manifest,part,null,out _);
        else ReadReference(manifest,part);
    }
    private ulong ReferencedTownIdentity(IncrementalSaveCodec.Manifest manifest)
    {
        int part=manifest.LedgerPart,kind=SplitSaveCodec.RecordKind(part);
        if(storage is not ISaveVerifiedPrefixStorage verified)return SplitSaveCodec.EconomicTownIdentity(ReadReference(manifest,part),kind);
        int size=kind==SplitSaveCodec.JobData?SplitSaveCodec.JobPrefixBytes:SplitSaveCodec.EconomicIdentityPrefixBytes;
        for(int copy=0;copy<2;copy++)try{
            var prefix=verified.ReadVerifiedPrefix(SplitSaveCodec.FileName(kind,manifest.Banks[part]^copy),size,manifest.Sequences[part],manifest.Lengths[part],manifest.Checksums[part]);
            return SplitSaveCodec.EconomicTownIdentityPrefix(prefix,manifest.Sequences[part],manifest.Seed,manifest.Lengths[part],kind);
        }catch(Exception){}
        throw new InvalidOperationException("No valid copy of the referenced town identity");
    }
    public void VerifyRevision(GameState expected)
        =>VerifyRevision(expected.Sequence,expected.Town.Seed,expected.Town.Jobs.TownId,expected);

    public void VerifyRevision(OnlineCheckpointHome expected)
        =>VerifyRevision(expected.Sequence,expected.Seed,expected.TownId,null);

    void VerifyRevision(int sequence,int seed,ulong townId,GameState? textReuse)
    {
        var current=NewestManifest();
        if(current?.References!=null){
            if(current.Sequence!=sequence||current.Seed!=seed)throw new InvalidOperationException("Travel card changed. Recheck both towns");
            // CRC/reference validation still covers the complete economic
            // record. Read only its fixed header/nonce; decoding every mailbox
            // and another private town is unnecessary for this identity check.
            if(ReferencedTownIdentity(current.References)!=townId)throw new InvalidOperationException("Travel town identity changed");
            return;
        }
        var saved=Load(textReuse)??throw new InvalidOperationException("Travel card was removed or changed");
        if(saved.Sequence!=sequence||saved.Town.Jobs.TownId!=townId)throw new InvalidOperationException("Travel card changed. Recheck both towns");
    }
    // Open a read-only upload cursor for the selected committed town. The
    // caller keeps the state and card exclusive until it has consumed the
    // cursor. Save first if the in-memory state has uncommitted changes.
    public TownCheckpointExport OpenCheckpointExport(GameState expected)
    {
        if(expected.IsOnlineProjection||expected.Visiting||!expected.Town.Jobs.Initialized||!expected.Profiles[expected.ActiveProfile].Created||expected.ProfileLocked(expected.ActiveProfile))
            throw new InvalidOperationException("Select your saved home town before uploading");
        var current=NewestManifest()??throw new InvalidOperationException("Save your town before uploading");
        if(current.Sequence!=expected.Sequence||current.Seed!=expected.Town.Seed)
            throw new InvalidOperationException("The town on this card has changed. Reload before uploading.");

        expected.CaptureProfile();
        if(current.References!=null)
        {
            // The existing exact record comparison understands independently
            // banked references and separates the resident runtime projection
            // from the canonical upload bytes.
            if(!MatchesCurrent(expected,current.References,streaming:true))
                throw new InvalidOperationException("Save your latest town changes before uploading");
            return new TownCheckpointExport(expected,mailboxReader:storage.Read);
        }

        var header=new SplitSaveCodec.Reader(current.Commit,SplitSaveCodec.Commit);
        if(header.Version!=4)throw new InvalidOperationException("Save your town in this version before uploading");
        var export=new TownCheckpointExport(expected,new ExportVerifier(storage,current.Bank));
        try{Match(current.Commit,export.CommitBytes);return export;}
        catch{export.Dispose();throw;}
    }

    sealed class ExportVerifier:ICheckpointRecordVerifier
    {
        readonly ISaveStorage storage;readonly int bank;
        internal ExportVerifier(ISaveStorage storage,int bank){this.storage=storage;this.bank=bank;}
        public void Verify(int part,byte[] record)
        {
            string name=SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(part),bank);
            if(storage is ISaveSnapshotStorage verified)
            {if(!verified.Matches(name,record,-1,record.Length,0,false))throw new InvalidOperationException("Committed save differs from the selected checkpoint");}
            else Match(storage.Read(name),record);
        }
    }

    public GameState? Load(GameState? textReuse)
    {
        // A cut after publication can leave bank 1 newer than bank 0.
        // Decode the newest complete snapshot once, even with large inboxes.
        var first=ReadHead(0);var second=ReadHead(1);
        if(first==null||second!=null&&second.Sequence>first.Sequence){
            var older=first;first=second;second=older;
        }
        GameState? best=null;
        for(int attempt=0;attempt<2;attempt++)try{
            var head=attempt==0?first:second;
            if(head==null)continue;
            best=head.References!=null?DecodeReference(head.References,null,textReuse?.Town.Jobs)
                :SplitSaveCodec.DecodeCommitted(head.Commit,ReadParts(head.Bank));
            break;
        }catch(Exception){}
        // Legacy data is read-only migration input and is never overwritten.
        for(int bank=0;bank<2;bank++)try{var s=SaveCodec.Decode(storage.Read("AnimalTown"+bank));if(best==null||s.Sequence>best.Sequence)best=s;}catch(Exception){}
        return best;
    }
    public bool DidWrite {get;private set;}
    // Only a verified owner checkpoint may cross the online/card boundary.
    // Retrying after commit-before-readback repairs the same publication.
    public GameState PublishOnlineCheckpoint(GameState expected,byte[] commit,byte[][] records)
    {
        PublicationStage=OnlinePublicationStage.SelectedHome;
        return PublishOnlineCheckpoint(new OnlineCheckpointHome(expected),commit,records,expected);
    }
    public GameState PublishOnlineCheckpoint(OnlineCheckpointHome expected,byte[] commit,byte[][] records)
    {
        PublicationStage=OnlinePublicationStage.SelectedHome;
        return PublishOnlineCheckpoint(expected,commit,records,null);
    }
    GameState PublishOnlineCheckpoint(OnlineCheckpointHome expected,byte[] commit,byte[][] records,GameState? textReuse)
    {
        PublicationStage=OnlinePublicationStage.CommittedRecords;
        SplitSaveCodec.VerifyCommitted(commit,records);
        PublicationStage=OnlinePublicationStage.Decode;
        var candidate=SplitSaveCodec.Decode(records,null,textReuse?.Town.Jobs);
        PublicationStage=OnlinePublicationStage.Ownership;
        if(candidate.IsOnlineProjection||candidate.Visiting||candidate.Town.Jobs.TownId!=expected.TownId||
            candidate.Town.Seed!=expected.Seed||candidate.ActiveProfile!=expected.Profile||
            textReuse==null&&(candidate.Town.CardContainerId!=expected.ContainerId||candidate.Town.TownLinkCode!=expected.LinkCode)||
            expected.Sequence==int.MaxValue||candidate.Sequence!=expected.Sequence+1)
            throw new InvalidOperationException("This online publication does not belong to the selected home card");
        PublicationStage=OnlinePublicationStage.CurrentManifest;
        var current=NewestManifest()??throw new InvalidOperationException("The home card was removed");
        PublicationStage=OnlinePublicationStage.ExistingPublication;
        if(current.Sequence==candidate.Sequence&&current.References!=null&&MatchesCurrent(candidate,current.References,streaming:true))
        {
            // The complete new bank already won. Preserve its sequence while
            // the regular saver finishes missing mirrors/readback checks.
            PublicationStage=OnlinePublicationStage.Write;
            Save(candidate,false,bindTown:false);PublicationStage=OnlinePublicationStage.Completed;return candidate;
        }
        PublicationStage=OnlinePublicationStage.ParentRevision;
        VerifyRevision(expected.Sequence,expected.Seed,expected.TownId,textReuse);
        candidate.Sequence=expected.Sequence;
        PublicationStage=OnlinePublicationStage.Write;
        Save(candidate,true,bindTown:false);
        PublicationStage=OnlinePublicationStage.Readback;
        VerifyRevision(candidate);
        PublicationStage=OnlinePublicationStage.Completed;
        return candidate;
    }
    public void Save(GameState state)=>Save(state,false);
    public void SaveFromMenu(GameState state)=>Save(state,false,separateTraffic:true);
    private void Save(GameState state,bool forcePublication,bool bindTown=true,bool separateTraffic=false)
    {
        if(state.IsOnlineProjection)throw new InvalidOperationException("An online destination cannot replace your home save");
        DidWrite=false;
        int previous=state.Sequence;var current=NewestManifest();
        if(current!=null&&current.Seed!=state.Town.Seed)throw new InvalidOperationException("The town on this card has changed. Reload before saving.");
        state.CaptureProfile();
        if(current!=null&&current.Sequence>previous){
            // An I/O exception may follow a durable publication. Only the exact
            // same snapshot may adopt that sequence and finish mirror repair.
            if(current.References==null||!MatchesCurrent(state,current.References))throw new InvalidOperationException("The town on this card has changed. Reload before saving.");
            state.Sequence=current.Sequence;
            if(current.References.Inbox!=null)state.Town.Jobs.AdoptMailbox(current.References.Inbox,MailboxReader());
            Save(state,false,bindTown,separateTraffic);return;
        }
        if(current!=null&&current.References==null)SplitSaveCodec.VerifyCommitted(current.Commit,ReadParts(current.Bank));
        if(bindTown&&storage is ITownCardBindingStorage binding)binding.PrepareTownBinding(state.Town);
        if(storage is ISaveWritePreparationStorage preparation)preparation.PrepareWrite();
        state.Sequence=previous==int.MaxValue?previous:previous+1;
        try{
            var m=new IncrementalSaveCodec.Manifest{Sequence=state.Sequence,Seed=state.Town.Seed,Bank=current==null?state.Sequence%2:1-current.Bank};
            bool changed=forcePublication||current?.References==null;
            var modified=new bool[MailboxPages.Count];
            bool mailChanged=PrepareMailbox(state,current?.References,m,modified,previous==int.MaxValue);
            changed|=mailChanged;
            // New inbox pages keep their ordered publication protocol.
            // Healthy, unchanged pages can be referenced by either root.
            var batch=separateTraffic&&!mailChanged?storage as SaveReadCache:null;
            batch?.BeginBatch();
            for(int i=0;i<IncrementalSaveCodec.Count;i++)changed=SavePart(state,i,current?.References,m,previous==int.MaxValue,separateTraffic)||changed;
            if(!changed){state.Sequence=previous;m.Sequence=previous;}
            else if(previous==int.MaxValue)throw new InvalidOperationException("Save sequence exhausted");
            var commit=IncrementalSaveCodec.Commit(state,m);
            // Validate the complete logical snapshot, but keep record-encoding
            // temporaries in SavePart's separate native GC frame.
            if(changed)DecodeReference(IncrementalSaveCodec.Read(commit,m.Bank),state.Town);
            Publish(SplitSaveCodec.FileName(SplitSaveCodec.Commit,m.Bank),commit);
            if(m.Inbox!=null&&batch==null)
            {
                state.Town.Jobs.AdoptMailbox(m.Inbox,MailboxReader());
                MirrorMailbox(state,m.Inbox,modified);
            }
            // The new manifest is complete before repairing any old primary.
            // A cut during mirror repair always leaves its new references intact.
            for(int i=0;i<IncrementalSaveCodec.Count;i++)RepairCopy(m,i);
            Publish(SplitSaveCodec.FileName(SplitSaveCodec.Commit,1-m.Bank),commit);
            batch?.Flush();
            VerifyReferences(m);
        }catch{
            if(storage is SaveReadCache cache)cache.DiscardBatch();
            state.Sequence=previous;throw;
        }
    }
    private void MatchStored(string name,byte[] expected)
    {if(expected.Length>8192&&storage is ISaveSnapshotStorage verified){if(!verified.Matches(name,expected,-1,expected.Length,0,false))throw new InvalidOperationException("Save readback differs from snapshot");}else Match(storage.Read(name),expected);}
    private int LargeReference(IncrementalSaveCodec.Manifest m,int part,byte[]? expected,out bool same)
    {
        var verified=(ISaveSnapshotStorage)storage;
        for(int copy=0;copy<2;copy++)try{
            int bank=m.Banks[part]^copy;string name=SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(part),bank);
            if(verified.Matches(name,expected,m.Sequences[part],m.Lengths[part],m.Checksums[part],expected!=null)){same=true;m.Banks[part]=bank;return bank;}
            if(expected!=null&&verified.Matches(name,null,m.Sequences[part],m.Lengths[part],m.Checksums[part],false)){same=false;m.Banks[part]=bank;return bank;}
        }catch(Exception){}
        throw new InvalidOperationException("No valid copy of a referenced save record");
    }
    private static void ReuseReference(IncrementalSaveCodec.Manifest current,IncrementalSaveCodec.Manifest next,int part)
    {next.Banks[part]=current.Banks[part];next.Sequences[part]=current.Sequences[part];next.Lengths[part]=current.Lengths[part];next.Checksums[part]=current.Checksums[part];}
    private bool MatchesCurrent(GameState state,IncrementalSaveCodec.Manifest current,bool streaming=false)
    {if(!MailboxMatches(state,current.Inbox))return false;for(int i=0;i<current.Parts;i++)if(!MatchesCurrentPart(state,current,i,streaming))return false;return true;}
    private bool MatchesCurrentPart(GameState state,IncrementalSaveCodec.Manifest current,int part,bool streaming)
    {
        var encoded=IncrementalSaveCodec.Encode(state,part,current.Parts==IncrementalSaveCodec.LegacyCount,current.Inbox!=null,storage.Read);
        // A bound menu projection is always shorter by at least the two
        // overlay arrays. Still compare all encoded bytes and the reference.
        if(part==0&&current.Lengths[part]<encoded.Length&&state.Town.TownLinkCode.Length!=0)
            encoded=IncrementalSaveCodec.Encode(state,0,separateTraffic:true);
        if((streaming||current.Lengths[part]>8192)&&storage is ISaveSnapshotStorage){
            LargeReference(current,part,encoded,out bool same);
            return same;
        }
        return IncrementalSaveCodec.SamePayload(ReadReference(current,part),encoded);
    }
    private bool SavePart(GameState state,int part,IncrementalSaveCodec.Manifest? current,IncrementalSaveCodec.Manifest next,bool exhausted,bool separateTraffic)
    {
        var encoded=IncrementalSaveCodec.Encode(state,part,false,next.Inbox!=null,storage.Read,separateTraffic);
        if(current!=null&&part>=current.Parts)current=null;
        if(current!=null){
            if(current.Lengths[part]>8192&&storage is ISaveSnapshotStorage){LargeReference(current,part,encoded,out bool same);if(same){ReuseReference(current,next,part);return false;}}
            else{var existing=ReadReference(current,part,true);if(IncrementalSaveCodec.SamePayload(existing,encoded)){ReuseReference(current,next,part);return false;}}
        }
        if(exhausted)throw new InvalidOperationException("Save sequence exhausted");
        int bank=current==null?next.Bank:1-current.Banks[part];
        IncrementalSaveCodec.Reference(next,part,bank,encoded);
        string name=SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(part),bank);
        storage.Write(name,encoded);DidWrite=true;
        MatchStored(name,encoded);return true;
    }
    private void Publish(string name,byte[] bytes)
    {
        bool identical=false;try{if(bytes.Length>8192&&storage is ISaveSnapshotStorage verified)identical=verified.Matches(name,bytes,-1,bytes.Length,0,false);else{var actual=storage.Read(name);Match(actual,bytes);identical=true;}}catch(Exception){}
        if(identical)return;
        storage.Write(name,bytes);DidWrite=true;MatchStored(name,bytes);
    }
    private void RepairCopy(IncrementalSaveCodec.Manifest m,int part)
    {
        // Only a missing/mismatched mirror is written. Healthy no-op saves
        // inspect both copies without changing any file or publication number.
        if(m.Lengths[part]>8192&&storage is ISaveSnapshotStorage verified){
            int bank=LargeReference(m,part,null,out _),kind=SplitSaveCodec.RecordKind(part);
            string mirror=SplitSaveCodec.FileName(kind,1-bank);
            try{if(verified.Matches(mirror,null,m.Sequences[part],m.Lengths[part],m.Checksums[part],false))return;}catch(Exception){}
            if(m.Lengths[part]>=256*1024&&storage is ISaveMirrorStorage pages&&
               pages.TryCopyMirror(SplitSaveCodec.FileName(kind,bank),mirror,m.Lengths[part])){
                DidWrite=true;
                if(!verified.Matches(mirror,null,m.Sequences[part],m.Lengths[part],m.Checksums[part],false))
                    throw new InvalidOperationException("Repaired save reference differs");
                return;
            }
        }
        var primary=ReadReference(m,part,true);
        string name=SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(part),1-m.Banks[part]);
        Publish(name,primary);
    }
    private void VerifyReferences(IncrementalSaveCodec.Manifest m)
    {for(int i=0;i<IncrementalSaveCodec.Count;i++){if(m.Lengths[i]>8192&&storage is ISaveSnapshotStorage verified){for(int copy=0;copy<2;copy++)if(!verified.Matches(SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(i),copy),null,m.Sequences[i],m.Lengths[i],m.Checksums[i],false))throw new InvalidOperationException("Save reference mismatch");continue;}var a=storage.Read(SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(i),m.Banks[i]));var b=storage.Read(SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(i),1-m.Banks[i]));IncrementalSaveCodec.Verify(m,i,a);Match(a,b);}}
    internal bool MatchesAttemptedFiles(GameState attempted,string[] names)
    {
        int bank=attempted.Sequence%2;attempted.CaptureProfile();
        var parts=new byte[IncrementalSaveCodec.Count][];
        var manifest=new IncrementalSaveCodec.Manifest{Sequence=attempted.Sequence,Seed=attempted.Town.Seed,Bank=bank};
        for(int i=0;i<parts.Length;i++){parts[i]=IncrementalSaveCodec.Encode(attempted,i);IncrementalSaveCodec.Reference(manifest,i,bank,parts[i]);}
        bool found=false;
        foreach(string name in names){
            if(!SplitSaveCodec.IsFile(name))continue;
            byte[]? expected=null;
            for(int i=0;i<parts.Length;i++)if(name==SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(i),bank)){expected=parts[i];break;}
            if(name==SplitSaveCodec.FileName(SplitSaveCodec.Commit,bank))expected=IncrementalSaveCodec.Commit(attempted,manifest);
            // Includes legacy records and either record/manifest in the other
            // bank. No file outside this exact attempted generation is ours.
            if(expected==null)return false;
            try{Match(storage.Read(name),expected);}catch(Exception){return false;}
            found=true;
        }
        return found;
    }
    public GameState DeleteProfile(GameState expected,int profile,bool reconcileOnline=false)
    {
        if((uint)profile>=GameState.ProfileCount||!expected.Profiles[profile].Created)throw new InvalidOperationException("Villager does not exist");
        if(expected.Sequence==int.MaxValue)throw new InvalidOperationException("Save sequence exhausted");
        var candidate=Load(expected)??throw new InvalidOperationException("No complete saved town");
        // Refuse a removed/swapped card or a newer/different town. The displayed
        // snapshot remains untouched until both verified banks are committed.
        // Keep serialized comparisons in their own native GC frame, so their
        // buffers can retire before the save/readback operation allocates.
        var current=NewestManifest();
        if(current?.References?.Inbox!=null)
        {
            expected.CaptureProfile();
            if(current.Sequence!=expected.Sequence||current.Seed!=expected.Town.Seed||candidate.Town.Jobs.TownId!=expected.Town.Jobs.TownId||
                !MatchesCurrent(expected,current.References))
                throw new InvalidOperationException("The selected town has changed. Reload before deleting a villager.");
        }
        else MatchSnapshot(candidate,expected);
        candidate.DeleteProfile(profile,reconcileOnline);
        Save(candidate);
        // Save verifies both reference heads and mirrors before reporting success;
        // fallback cannot resurrect the deleted resident.
        return candidate;
    }
}
