using AnimalTown.Jobs;

namespace AnimalTown;

// Committed identity/grant evidence only. No linked town, mailbox or mutable
// job ledger is reconstructed by this bounded card reader.
public readonly struct SavedNpcVisitGrant
{
    public int Seed {get;}
    public int Sequence {get;}
    public ulong TownId {get;}
    public JobIdentity OutboundId {get;}
    public ulong OutboundDestination {get;}
    internal SavedNpcVisitGrant(int seed,int sequence,ulong townId,JobIdentity outboundId,ulong outboundDestination)
    {Seed=seed;Sequence=sequence;TownId=townId;OutboundId=outboundId;OutboundDestination=outboundDestination;}
}

public sealed partial class SaveRepository
{
    public SavedNpcVisitGrant ReadNpcVisitGrant()
    {
        var current=NewestManifest()??throw new InvalidOperationException("The source card has no committed NPC visit evidence");
        var manifest=current.References??throw new InvalidOperationException("Save the source town in this version before checking NPC visits");
        if(storage is not ISaveSnapshotStorage snapshots||storage is not ISaveVerifiedRecordStorage records||
            storage is not ISaveVerifiedPrefixStorage prefixes)
            throw new InvalidOperationException("NPC visit evidence requires bounded verified card reads");
        // Select the newest manifest once. A failed component may use only its
        // exact mirrored reference; never fall back to an older generation.
        int economicBank=-1,ledger=manifest.LedgerPart,kind=SplitSaveCodec.RecordKind(ledger);
        for(int part=0;part<manifest.Parts;part++)
        {
            if((manifest.Lengths[part]&3)!=0)throw new InvalidOperationException("Unaligned NPC visit save reference");
            int matched=-1;
            for(int copy=0;copy<2;copy++)
            {
                int bank=manifest.Banks[part]^copy;
                try
                {
                    if(snapshots.Matches(SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(part),bank),null,
                        manifest.Sequences[part],manifest.Lengths[part],manifest.Checksums[part],false))
                    {
                        var prefix=prefixes.ReadVerifiedPrefix(SplitSaveCodec.FileName(SplitSaveCodec.RecordKind(part),bank),
                            32,manifest.Sequences[part],manifest.Lengths[part],manifest.Checksums[part]);
                        var header=new SplitSaveCodec.Reader(prefix,SplitSaveCodec.RecordKind(part),manifest.Lengths[part]);
                        if(header.Sequence!=manifest.Sequences[part]||header.Seed!=manifest.Seed||
                            (part==0?!SplitSaveCodec.IsProfileTownVersion(header.Version):header.Version!=4))
                            throw new InvalidOperationException("Mixed NPC visit save reference");
                        matched=bank;break;
                    }
                }
                catch(IOException){}
            }
            if(matched<0)throw new InvalidOperationException("The source card's committed NPC visit reference could not be verified");
            if(part==ledger)economicBank=matched;
        }
        int sequence=manifest.Sequences[ledger],length=manifest.Lengths[ledger];
        var source=records.OpenVerifiedRecord(SplitSaveCodec.FileName(kind,economicBank),
            sequence,length,manifest.Checksums[ledger]);
        var reader=new VisitorRosterReader(source,length);
        if(reader.Int()!=SplitSaveCodec.Magic||reader.Int()!=4||!Catalog.SupportsVersion(reader.Int())||
            reader.Int()!=kind||reader.Int()!=sequence||reader.Int()!=manifest.Seed||reader.Int()!=length)
            throw new InvalidOperationException("Mixed NPC visit economic reference");
        if(kind==SplitSaveCodec.JobData)reader.Skip(IncrementalSaveCodec.JobHeaderWords);
        else {reader.Range(0,int.MaxValue);reader.Range(6,12);reader.Skip(12);reader.Skip(reader.Range(154,154));}
        int words=reader.Range(7,OfflineJobLedger.MaximumWords);
        if(reader.Position+words!=(length-4)/4)
            throw new InvalidOperationException("Truncated NPC visit economic ledger");
        OfflineJobLedger.ReadNpcVisitGrant(reader,(length-4)/4,out ulong townId,out var outboundId,out ulong destination);
        return new SavedNpcVisitGrant(manifest.Seed,manifest.Sequence,townId,outboundId,destination);
    }
}
