namespace AnimalTown;

// v5 is a reference manifest over independently alternating v4 data records.
// The normal seven-record snapshot remains unchanged for server/export callers.
internal static class IncrementalSaveCodec
{
    internal const int Count=8,Residents=8,RuntimeFields=67,JobClockMarker=0x43424f4a;
    internal sealed class Manifest
    {
        internal int Sequence,Seed,Bank;
        internal readonly int[] Banks=new int[Count],Sequences=new int[Count],Lengths=new int[Count];
        internal readonly uint[] Checksums=new uint[Count];
        internal MailboxPages.Reference[]? Inbox;
    }
    internal static Manifest Read(byte[] bytes,int bank)
    {
        var r=new SplitSaveCodec.Reader(bytes,SplitSaveCodec.Commit);
        if(r.Version!=5)throw new InvalidOperationException("Not an incremental save manifest");
        var m=new Manifest{Sequence=r.Sequence,Seed=r.Seed,Bank=bank};
        for(int i=0;i<Count;i++){
            if(r.Int()!=SplitSaveCodec.RecordKind(i))throw new InvalidOperationException("Invalid save reference kind/order");
            m.Banks[i]=r.Range(0,1);m.Sequences[i]=r.Range(0,m.Sequence);m.Lengths[i]=r.Range(32,SaveCodec.MaximumBytes);m.Checksums[i]=(uint)r.Int();
        }
        if(r.HasMore)
        {
            if(r.Int()!=0x3142584d)throw new InvalidOperationException("Unknown inbox index");
            m.Inbox=new MailboxPages.Reference[MailboxPages.Count];
            for(int i=0;i<m.Inbox.Length;i++)
            {
                int mask=r.Range(0,(1<<MailboxPages.Slots(i))-1);
                if(mask!=0)m.Inbox[i]=new MailboxPages.Reference{Mask=mask,Bank=r.Range(0,1),Length=r.Range(44,MailboxPages.MaximumBytes),Checksum=(uint)r.Int()};
            }
        }
        r.End();return m;
    }
    internal static byte[] Commit(GameState s,Manifest m)
    {
        var w=new SplitSaveCodec.Writer(s,SplitSaveCodec.Commit,256+(m.Inbox==null?0:4+16*MailboxPages.Count),5);
        for(int i=0;i<Count;i++){w.Int(SplitSaveCodec.RecordKind(i));w.Int(m.Banks[i]);w.Int(m.Sequences[i]);w.Int(m.Lengths[i]);w.Int((int)m.Checksums[i]);}
        if(m.Inbox!=null)
        {
            w.Int(0x3142584d);
            foreach(var page in m.Inbox)
            {
                w.Int(page.Mask);if(page.Mask!=0){w.Int(page.Bank);w.Int(page.Length);w.Int((int)page.Checksum);}
            }
        }
        return w.Finish();
    }
    internal static void Reference(Manifest m,int part,int bank,byte[] bytes)
    {
        var r=new SplitSaveCodec.Reader(bytes,SplitSaveCodec.RecordKind(part));
        if(!PartVersion(part,r.Version)||r.Seed!=m.Seed||r.Sequence>m.Sequence)throw new InvalidOperationException("Invalid reusable save record");
        m.Banks[part]=bank;m.Sequences[part]=r.Sequence;m.Lengths[part]=bytes.Length;m.Checksums[part]=SaveCodec.Crc(bytes,0,bytes.Length-4);
    }
    internal static void Verify(Manifest m,int part,byte[] bytes)
    {
        var r=new SplitSaveCodec.Reader(bytes,SplitSaveCodec.RecordKind(part));
        if(!PartVersion(part,r.Version)||r.Seed!=m.Seed||r.Sequence!=m.Sequences[part]||bytes.Length!=m.Lengths[part]||SaveCodec.Crc(bytes,0,bytes.Length-4)!=m.Checksums[part])throw new InvalidOperationException("Save reference mismatch");
    }
    internal static bool PartVersion(int part,int version)
    {
        if(part==0)return SplitSaveCodec.IsProfileTownVersion(version);
        return version==4||version==5&&(part==1||SplitSaveCodec.IsSlotKind(SplitSaveCodec.RecordKind(part)));
    }
    internal static bool SamePayload(byte[] a,byte[] b)
    {
        if(a.Length!=b.Length)return false;
        // Sequence and its derived CRC change on publication, not content.
        for(int i=0;i<a.Length-4;i++)if((i<16||i>=20)&&a[i]!=b[i])return false;
        return true;
    }
    internal static byte[] Encode(GameState s,int part,bool externalInbox=false,Func<string,byte[]>? mailboxReader=null)
    {int guest=s.SuspendVisitor();try{return EncodeResidentPart(s,part,externalInbox,mailboxReader);}finally{s.ResumeVisitor(guest);}}
    private static byte[] EncodeResidentPart(GameState s,int part,bool externalInbox,Func<string,byte[]>? mailboxReader)
    {
        if(part==Count-1){
            var w=new SplitSaveCodec.Writer(s,Residents,320+4*(Jobs.TownJobState.EncodedWordCount+1));
            for(int i=0;i<6;i++){var v=s.Town.Residents[i];w.Int(v.X);w.Int(v.Z);w.Int((int)(v.PosX*1024));w.Int((int)(v.PosZ*1024));}
            w.Int(s.ActiveProfile);
            for(int i=0;i<6;i++){var v=s.Town.Residents[i];w.Int(v.Space);w.Int(v.JourneyBuilding);w.Int(v.JourneyPhase);w.Int(v.Dwell);w.Int((int)(v.Yaw*1024));w.Int(v.JourneyNextX);w.Int(v.JourneyNextZ);}
            {var jobs=s.Town.JobState.Encode();w.Int(jobs.Length);for(int i=0;i<jobs.Length;i++)w.Int(jobs[i]);}
            if(s.Town.Jobs.Initialized){long clock=s.Town.Jobs.Watermark;w.Int(JobClockMarker);w.Int((int)clock);w.Int((int)(clock>>32));}
            return w.Finish();
        }
        var bytes=SplitSaveCodec.EncodePart(s,part,runtimeProjection:part==2,externalInbox:externalInbox,mailboxReader:mailboxReader);
        if(part==0){var offsets=RuntimeOffsets(bytes);for(int i=0;i<offsets.Length;i++)Put(bytes,offsets[i],0);Checksum(bytes);}
        return bytes;
    }
    // Locate only the fixed runtime fields in the bounded v4 town layout.
    // Static terrain, identity, placements and building types remain byte-exact.
    private static int[] RuntimeOffsets(byte[] bytes)
    {
        var r=new SplitSaveCodec.Reader(bytes,SplitSaveCodec.TownData);
        if(!SplitSaveCodec.IsProfileTownVersion(r.Version))throw new InvalidOperationException("Invalid incremental town projection");
        var positions=new int[RuntimeFields+(r.Version>=9?Jobs.TownJobState.EncodedWordCount+1:0)];int at=0;
        r.Range(Town.Width,Town.Width);r.Range(Town.Height,Town.Height);r.Range(1,TownGenerator.Version);r.Int();r.Int();r.SkipTerrain();r.SkipTerrain();
        for(int i=0;i<6;i++){
            positions[at++]=r.Offset;r.Int();positions[at++]=r.Offset;r.Int();r.SkipText(24);
            positions[at++]=r.Offset;r.Int();positions[at++]=r.Offset;r.Int();
        }
        int n=r.Range(0,512);for(int i=0;i<n*6;i++)r.Int();
        n=r.Range(0,256);for(int i=0;i<n*6;i++)r.Int();
        positions[at++]=r.Offset;r.Int();for(int i=0;i<(r.Version>=11?BuildingWorld.Count:BuildingSave.ProfileBuildingCount);i++)r.Int();
        for(int i=0;i<42;i++){positions[at++]=r.Offset;r.Int();}
        if(r.Version>=6)r.Paths(new TownPaths());
        if(r.Version>=7)r.Traffic(null);
        if(r.Version>=10)r.SnowCheckpoint(null,r.Version>=11);
        if(r.Version>=8)r.Range(r.Version>=9?0:1,DaylightLocations.Count);
        // Like NPC positions, the entire job extension belongs to AT-Residents.
        // Its static projection is zero; full semantic validation runs after
        // restoring all words from the same committed reference manifest.
        if(r.Version>=9)for(int i=0;i<=Jobs.TownJobState.EncodedWordCount;i++){positions[at++]=r.Offset;r.Int();}
        if(r.Version>=11){r.Int();r.Int();r.SkipWords(r.Range(4,TownLostAndFound.MaximumEncodedWords));}
        if(r.Version>=12)
        {
            r.SkipWords(2);
            r.SkipText(32);
            if(r.Range(0,1)==1)r.SkipWords(2);
        }
        r.End();return positions;
    }
    internal static byte[][] Restore(Manifest m,byte[][] wire,out bool hasRuntimeClock,out long runtimeClock)
    {
        if(wire.Length!=Count)throw new InvalidOperationException("Incomplete referenced save");
        var parts=new byte[SplitSaveCodec.PartCount][];
        for(int i=0;i<Count;i++)Verify(m,i,wire[i]);
        // The economy record can contain four full mailboxes. Its referenced
        // sequence is checked separately by the private decoder; retain that
        // immutable buffer rather than cloning it to change four header bytes.
        for(int i=0;i<parts.Length;i++)parts[i]=i==2?wire[i]:(byte[])wire[i].Clone();
        var offsets=RuntimeOffsets(parts[0]);var runtime=new SplitSaveCodec.Reader(wire[Count-1],Residents);
        for(int i=0;i<offsets.Length;i++){
            int p=offsets[i];if(parts[0][p]!=0||parts[0][p+1]!=0||parts[0][p+2]!=0||parts[0][p+3]!=0)throw new InvalidOperationException("Noncanonical town projection");
            Put(parts[0],p,runtime.Int());
        }
        hasRuntimeClock=runtime.HasMore;runtimeClock=long.MinValue;
        if(hasRuntimeClock){
            if(runtime.Int()!=JobClockMarker)throw new InvalidOperationException("Invalid job runtime clock marker");
            uint lo=unchecked((uint)runtime.Int()),hi=unchecked((uint)runtime.Int());runtimeClock=unchecked((long)(lo|((ulong)hi<<32)));
            if(runtimeClock!=long.MinValue&&(runtimeClock<Jobs.JobCalendar.At(1600,1,1)||runtimeClock>Jobs.JobCalendar.At(2399,12,31,23,59,59)))throw new InvalidOperationException("Invalid job runtime clock");
        }
        runtime.End();
        for(int i=0;i<parts.Length;i++)if(i!=2){Put(parts[i],16,m.Sequence);Checksum(parts[i]);}
        return parts;
    }
    private static void Put(byte[] bytes,int at,int value){for(int i=0;i<4;i++)bytes[at+i]=(byte)((uint)value>>(8*i));}
    private static void Checksum(byte[] bytes)=>Put(bytes,bytes.Length-4,(int)SaveCodec.Crc(bytes,0,bytes.Length-4));
}
