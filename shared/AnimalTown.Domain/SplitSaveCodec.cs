namespace AnimalTown;

// Independently versioned records. The legacy codec remains the import/export
// format and the common semantic validator, never the new storage payload.
public static class SplitSaveCodec
{
    internal const int Magic=0x50535441;
    public const int TownData=0,HousePositions=1,ShopStates=2,PlayerVillager=3,Commit=4,MailData=9,JobData=10;
    public const int PartCount=7;
    internal static bool IsProfileTownVersion(int version)=>version==4||version>=6&&version<=17;
    // Schema 5 is independent for house anchors and vacant profile slots.
    // These records still participate in the v4 split snapshot family.
    internal static bool IsSlotKind(int kind)=>kind==PlayerVillager||kind>=5&&kind<=7;
    public static int RecordKind(int part)=>part<4?part:part+1;
    public static int ReadVersion(byte[] bytes)=>new Reader(bytes,TownData).Version;
    internal static string[] PreviewNpcNames(byte[] bytes)
    {
        var r=new Reader(bytes,TownData);if(!IsProfileTownVersion(r.Version))throw new InvalidOperationException("Unsupported travel town record");
        r.Range(Town.Width,Town.Width);r.Range(Town.Height,Town.Height);r.Range(1,TownGenerator.Version);r.Int();r.Int();r.SkipTerrain();r.SkipTerrain();
        var names=new string[6];for(int i=0;i<names.Length;i++){r.Int();r.Int();names[i]=r.Text(24);r.Int();r.Int();}return names;
    }
    internal static ulong EconomicTownIdentity(byte[] bytes,int kind=ShopStates)
    {return EconomicTownIdentity(new Reader(bytes,kind),kind);}
    internal const int JobPrefixBytes=32+4*(IncrementalSaveCodec.JobHeaderWords+6);
    internal const int EconomicIdentityPrefixBytes=732;
    internal static ulong EconomicTownIdentityPrefix(byte[] prefix,int sequence,int seed,int length,int kind=ShopStates)
    {
        if(prefix.Length!=(kind==JobData?JobPrefixBytes:EconomicIdentityPrefixBytes)||length<prefix.Length)throw new InvalidOperationException("Invalid verified economic prefix");
        var r=new Reader(prefix,kind,length);if(r.Sequence!=sequence||r.Seed!=seed)throw new InvalidOperationException("Mixed economic prefix reference");return EconomicTownIdentity(r,kind);
    }
    private static ulong EconomicTownIdentity(Reader r,int kind)
    {
        if(r.Version!=4)throw new InvalidOperationException("Unsupported travel economic record");
        if(kind==JobData)r.SkipWords(IncrementalSaveCodec.JobHeaderWords);
        else {r.Range(0,int.MaxValue);r.Range(6,12);r.SkipWords(12);r.Range(154,154);r.SkipWords(154);}
        r.Range(7,Jobs.OfflineJobLedger.MaximumWords);if(r.Int()!=Jobs.OfflineJobLedger.Magic)throw new InvalidOperationException("Missing saved job identity");int schema=r.Range(7,Jobs.OfflineJobLedger.Schema);if(schema>=12)r.Range(0,1);
        uint lo=unchecked((uint)r.Int()),hi=unchecked((uint)r.Int());return lo|((ulong)hi<<32);
    }
    public static string FileName(int kind,int bank)
    {string[] names={"AT-Town","AT-Houses","AT-Shops","AT-Player","AT-Commit","AT-Villager2-","AT-Villager3-","AT-Villager4-","AT-Residents","AT-Mail","AT-Jobs"};return names[kind]+bank;}
    public static bool IsFile(string name)
    {for(int bank=0;bank<2;bank++)for(int kind=0;kind<=JobData;kind++)if(name==FileName(kind,bank))return true;return name=="AnimalTown0"||name=="AnimalTown1";}
    public static bool IsCreatedProfileRecord(int slot,byte[] bytes)
    {
        var r=new Reader(bytes,RecordKind(3+slot));
        return r.Version<4||r.Range(0,1)==1;
    }
    internal static ulong ReadCardSerial(Reader reader)
    {
        uint low=unchecked((uint)reader.Int());
        uint high=unchecked((uint)reader.Int());
        return ((ulong)high<<32)|low;
    }

    static void WriteCardSerial(Writer writer,ulong serial)
    {
        writer.Int(unchecked((int)serial));
        writer.Int(unchecked((int)(serial>>32)));
    }

    internal sealed class Writer
    {
        private readonly byte[] bytes;private int at;
        internal Writer(GameState s,int kind,int capacity,int version=4)
        {bytes=SaveStaging.Allocate(capacity);Int(Magic);Int(version);Int(Catalog.Version);Int(kind);Int(s.Sequence);Int(s.Town.Seed);Int(0);}
        internal void Int(int n){if(at>bytes.Length-4)throw new InvalidOperationException("Save record exceeds budget");for(int i=0;i<4;i++)bytes[at++]=(byte)((uint)n>>(i*8));}
        internal void Text(string s){Int(s.Length);for(int i=0;i<s.Length;i++)Int(s[i]);}
        internal void Rle(byte[] source){Int(Runs(source));for(int i=0;i<source.Length;){int n=1;while(i+n<source.Length&&source[i+n]==source[i])n++;Int((source[i]<<24)|n);i+=n;}}
        internal void JobLedger(Jobs.OfflineJobLedger ledger,bool runtimeProjection=false,Func<string,byte[]>? mailboxReader=null){int words=ledger.WordCount;Int(words);ledger.WriteTo(bytes,at,runtimeProjection,mailboxReader);at+=words*4;}
        internal void CardSection(Jobs.OfflineJobLedger ledger,bool mail,int words,bool externalInbox,Func<string,byte[]>? mailboxReader)
        {
            Int(words);
            if(words==0)return;
            var section=new Jobs.JobWireWriter(bytes,at);
            ledger.WriteCardSection(section,mail,externalInbox,mailboxReader);
            if(section.Count!=words)throw new InvalidOperationException("Save section size changed");
            at+=words*4;
        }
        internal byte[] Finish(){int length=at+4;for(int i=0;i<4;i++)bytes[24+i]=(byte)(length>>(i*8));Int((int)SaveCodec.Crc(bytes,0,at));if(at==bytes.Length)return bytes;var result=SaveStaging.Allocate(at);Array.Copy(bytes,result,at);return result;}
    }
    internal sealed class Reader
    {
        private readonly byte[] bytes;private int at;
        private readonly int family;
        internal readonly int Sequence,Seed,Version,CatalogVersion;
        // Keep the signed 32-bit representation across native field loads.
        internal readonly int Checksum;
        internal Reader(byte[] source,int kind,int verifiedLength=0)
        {
            bytes=source;if(bytes.Length<32||bytes.Length>SaveCodec.MaximumBytes)throw new InvalidOperationException("Invalid save record size");
            if(Int()!=Magic)throw new InvalidOperationException("Wrong save record magic");Version=Int();
            CatalogVersion=Int();
            if((Version<1||Version>17||Version>=6&&kind!=TownData&&!(kind==Commit&&Version==6))||!Catalog.SupportsVersion(CatalogVersion)||Int()!=kind)throw new InvalidOperationException("Wrong save record type or version");
            family=Version>=6||Version==5&&(kind==HousePositions||IsSlotKind(kind))?4:Version;
            Sequence=Range(0,int.MaxValue);Seed=Int();if(Int()!=(verifiedLength==0?bytes.Length:verifiedLength))throw new InvalidOperationException("Save record length mismatch");
            if(verifiedLength==0){int crc=0;for(int i=0;i<4;i++)crc|=bytes[bytes.Length-4+i]<<(i*8);if((uint)crc!=SaveCodec.Crc(bytes,0,bytes.Length-4))throw new InvalidOperationException("Save record checksum failed");Checksum=crc;}
        }
        internal int Int(){if(at>bytes.Length-8)throw new InvalidOperationException("Truncated save record");int n=0;for(int i=0;i<4;i++)n|=bytes[at++]<<(i*8);return n;}
        internal int Range(int min,int max){int n=Int();if(n<min||n>max)throw new InvalidOperationException("Save record value outside range");return n;}
        internal string Text(int limit){int n=Range(0,limit);var c=new char[n];for(int i=0;i<n;i++)c[i]=(char)Range(0,65535);return new string(c);}
        internal void Rle(byte[] target,int max,bool compare=false)
        {int runs=Range(1,target.Length),cell=0;for(int i=0;i<runs;i++){int packed=Int(),mode=(int)((uint)packed>>24),n=packed&0xffffff;if(mode>max||n==0||n>target.Length-cell)throw new InvalidOperationException("Invalid save terrain run");for(int j=0;j<n;j++){if(compare){if(target[cell]!=mode)throw new InvalidOperationException("Save terrain differs from snapshot");}else target[cell]=(byte)mode;cell++;}}if(cell!=target.Length)throw new InvalidOperationException("Incomplete save terrain");}
        internal void SkipWords(int count){if(count<0||count>(bytes.Length-4-at)/4)throw new InvalidOperationException("Truncated ledger");at+=count*4;}
        internal int Offset=>at;
        internal bool HasMore=>at<bytes.Length-4;
        internal void SkipText(int limit){int n=Range(0,limit);for(int i=0;i<n;i++)Range(0,65535);}
        internal void SkipTerrain(){int n=Range(1,Town.Width*Town.Height);for(int i=0;i<n;i++)Int();}
        internal void Match(Reader other){if(family!=other.family||Seed!=other.Seed||Sequence!=other.Sequence)throw new InvalidOperationException("Mixed save generations");}
        // Two preview builds used v13. Named snapshots start with the paths
        // header here. Menu saves start with daylight location and job size.
        internal int TownLayout()
        {
            if(Version!=13)return Version;
            int start=at;
            int first=Int(),second=Int();
            at=start;
            return first==1&&second==TownPaths.PackedBytes?14:13;
        }
        internal void Paths(TownPaths paths,bool compare=false)
        {
            Range(1,1);Range(TownPaths.PackedBytes,TownPaths.PackedBytes);
            for(int i=0;i<TownPaths.PackedBytes;i+=4){int value=Int();for(int j=0;j<4;j++){byte b=(byte)((uint)value>>(j*8));if(compare){if(paths.Packed[i+j]!=b)throw new InvalidOperationException("Readback paths differ from snapshot");}else paths.Packed[i+j]=b;}}
            paths.Validate();
        }
        internal void Traffic(TileTraffic? traffic,bool compare=false)
        {
            Range(1,1);Range(TileTraffic.Bytes,TileTraffic.Bytes);
            for(int i=0;i<TileTraffic.Bytes;i+=4){int value=Int();if(traffic==null)continue;for(int j=0;j<4;j++){byte b=(byte)((uint)value>>(j*8));if(compare){if(traffic.Visits[i+j]!=b)throw new InvalidOperationException("Readback traffic differs from snapshot");}else traffic.Visits[i+j]=b;}}
        }
        internal void JobState(Jobs.TownJobState jobs)
        {Range(Jobs.TownJobState.EncodedWordCount,Jobs.TownJobState.EncodedWordCount);var data=new int[Jobs.TownJobState.EncodedWordCount];for(int i=0;i<data.Length;i++)data[i]=Int();jobs.Restore(data);}
        internal void SnowCheckpoint(TileTraffic? traffic,bool allowEmpty=false)
        {
            int length=Range(allowEmpty?0:SnowWear.MinCheckpointWords,SnowWear.MaxCheckpointWords);
            if(length==0)return;
            if(length<SnowWear.MinCheckpointWords)throw new InvalidOperationException("Invalid snow checkpoint length");
            if(length>(bytes.Length-at-4)/4)throw new InvalidOperationException("Truncated snow checkpoint");
            if(traffic==null){at+=length*4;return;}
            var words=new int[length];for(int i=0;i<length;i++)words[i]=Int();
            traffic.SetWinter(true);traffic.Snow!.RestoreCheckpoint(words);
        }
        internal void End(){if(at!=bytes.Length-4)throw new InvalidOperationException("Trailing save record data");}
    }
    internal static int Runs(byte[] a){int n=1;for(int i=1;i<a.Length;i++)if(a[i]!=a[i-1])n++;return n;}
    public static byte[][] Encode(GameState s)
    {
        s.CaptureProfile();var records=new byte[PartCount][];
        for(int i=0;i<records.Length;i++)records[i]=EncodePart(s,i);return records;
    }
    // The caller has already captured the live player. Write the town's resident
    // slot directly so the renderer can keep drawing a visitor throughout a save.
    internal static int ResidentSlot(GameState s)=>s.Visiting?s.Town.Jobs.Trip.ResidentAnchor:s.ActiveProfile;
    internal static byte[] EncodePart(GameState s,int part,bool runtimeProjection=false,bool legacyClock=false,Func<string,byte[]>? mailboxReader=null,bool separateTraffic=false)
    {
        var t=s.Town;
        if(part==0){
        bool bound=t.TownLinkCode.Length!=0;
        // Named towns use v14 for full snapshots and v15 for local menu saves.
        // Calendar snapshots always carry the optional name and binding flags.
        bool calendar=t.HasCalendar;
        bool named=calendar||t.ChosenName.Length!=0;
        bool checkpoint=bound&&separateTraffic;
        int version=calendar?(checkpoint?17:16):named?(checkpoint?15:14):checkpoint?13:bound?12:11;
        var snow=checkpoint?null:t.Traffic.Snow?.EncodeCheckpoint();
        var recovery=t.LostAndFound.Encode();
        int names=0;for(int i=0;i<6;i++)names+=t.Residents[i].Name.Length;
        // Exact capacity keeps Finish from retaining a second terrain/snow
        // record beside both maximum towns during card return.
        int capacity=400+(calendar?4*(1+Town.ReceiptCount):0)+(t.DarkRooms==0?0:4)+(bound?152:0)+(named?8+4*t.ChosenName.Length:0)+(checkpoint?0:TownPaths.PackedBytes+TileTraffic.Bytes)+24*(t.GroundCount+t.PlacedCount)+
            4*(s.BuildingTypes.Length+names+Runs(t.Tiles)+Runs(t.Elevation)+(snow?.Length??0)+Jobs.TownJobState.EncodedWordCount+recovery.Length);
        var w=new Writer(s,TownData,capacity,version);
        w.Int(Town.Width);w.Int(Town.Height);w.Int(TownGenerator.Version);w.Int(t.Day);w.Int(t.Month);w.Rle(t.Tiles);w.Rle(t.Elevation);
        for(int i=0;i<6;i++){var v=t.Residents[i];w.Int(v.X);w.Int(v.Z);w.Text(v.Name);w.Int((int)(v.PosX*1024));w.Int((int)(v.PosZ*1024));}
        w.Int(t.GroundCount);for(int i=0;i<t.GroundCount;i++){var g=t.Ground[i];w.Int(g.Item);w.Int(g.X);w.Int(g.Z);w.Int(g.Owner);w.Int(g.Day);w.Int(g.PackedKind);}
        w.Int(t.PlacedCount);for(int i=0;i<t.PlacedCount;i++){var p=t.Placed[i];w.Int(p.Item);w.Int(p.X);w.Int(p.Z);w.Int(p.TransformWord);w.Int(p.Room);w.Int(p.Owner);}
        w.Int(ResidentSlot(s));for(int i=0;i<s.BuildingTypes.Length;i++)w.Int(s.BuildingTypes[i]);
        for(int i=0;i<6;i++){var v=t.Residents[i];w.Int(v.Space);w.Int(v.JourneyBuilding);w.Int(v.JourneyPhase);w.Int(v.Dwell);w.Int((int)(v.Yaw*1024));w.Int(v.JourneyNextX);w.Int(v.JourneyNextZ);}
        if(!checkpoint){
            t.Paths.Validate();w.Int(1);w.Int(TownPaths.PackedBytes);for(int i=0;i<TownPaths.PackedBytes;i+=4)w.Int(t.Paths.Packed[i]|t.Paths.Packed[i+1]<<8|t.Paths.Packed[i+2]<<16|t.Paths.Packed[i+3]<<24);
            w.Int(1);w.Int(TileTraffic.Bytes);for(int i=0;i<TileTraffic.Bytes;i+=4)w.Int(t.Traffic.Visits[i]|t.Traffic.Visits[i+1]<<8|t.Traffic.Visits[i+2]<<16|t.Traffic.Visits[i+3]<<24);
            w.Int(snow?.Length??0);if(snow!=null)for(int i=0;i<snow.Length;i++)w.Int(snow[i]);
        }
        if(version>=8)w.Int(t.DaylightLocation);
        if(version>=9){var jobs=t.JobState.Encode();w.Int(jobs.Length);for(int i=0;i<jobs.Length;i++)w.Int(jobs[i]);}
        w.Int(t.Koban.X);w.Int(t.Koban.Z);w.Int(recovery.Length);for(int i=0;i<recovery.Length;i++)w.Int(recovery[i]);
        // Named towns may be unbound in drafts and portable snapshots.
        if(named){w.Text(t.ChosenName);w.Int(bound?1:0);}
        if(bound)
        {
            WriteCardSerial(w,t.CardContainerId);
            w.Text(t.TownLinkCode);
            w.Int(t.OfflineCardContainerId.HasValue?1:0);
            if(t.OfflineCardContainerId.HasValue)WriteCardSerial(w,t.OfflineCardContainerId.Value);
        }
        if(calendar){
            w.Int(t.CalendarZone);
            for(int i=0;i<Town.ReceiptCount;i++)w.Int(t.EventReceipts[i]);
        }
        if(t.DarkRooms!=0)w.Int(Town.LightTag|t.DarkRooms);
        return w.Finish();
        }
        if(part==1){
        var w=new Writer(s,HousePositions,32+8*6,5);
        for(int i=0;i<6;i++){w.Int(t.Residents[i].HomeX);w.Int(t.Residents[i].HomeZ);}return w.Finish();
        }
        if(part==2){
        int ledgerWords=!runtimeProjection&&t.Jobs.Initialized?t.Jobs.WordCount:0;
        var w=new Writer(s,ShopStates,ledgerWords==0?708:712+ledgerWords*4);w.Int(t.Spending);w.Int(t.StockCount);for(int i=0;i<12;i++)w.Int(t.Stock[i]);var shop=t.Shop.Encode();w.Int(shop.Length);for(int i=0;i<shop.Length;i++)w.Int(shop[i]);
        if(ledgerWords!=0)w.JobLedger(t.Jobs,legacyClock,mailboxReader);return w.Finish();
        }
        if(part<3||part>=PartCount)throw new ArgumentOutOfRangeException(nameof(part));
        if(!s.Profiles[part-3].Created){
            // A checksummed vacancy keeps deletion atomic without storing a
            // default villager (or stale personal fields) in the town archive.
            var vacant=new Writer(s,RecordKind(part),36,5);
            vacant.Int(0);
            return vacant.Finish();
        }
        return ProfileCodec.Encode(s,part-3,runtimeProjection);
    }
    public static byte[][] EncodeLegacy(GameState s)
    {
        SaveCodec.RequireLegacyProfile(s);
        var t=s.Town;var records=new byte[4][];
        var w=new Writer(s,TownData,2048+4*(Runs(t.Tiles)+Runs(t.Elevation))+24*t.GroundCount,3);
        w.Int(Town.Width);w.Int(Town.Height);w.Int(TownGenerator.Version);w.Int(t.Day);w.Int(t.Month);w.Rle(t.Tiles);w.Rle(t.Elevation);
        for(int i=0;i<6;i++){var v=t.Residents[i];w.Int(v.X);w.Int(v.Z);w.Text(v.Name);w.Int((int)(v.PosX*1024));w.Int((int)(v.PosZ*1024));}
        w.Int(t.GroundCount);for(int i=0;i<t.GroundCount;i++){var g=t.Ground[i];w.Int(g.Item);w.Int(g.X);w.Int(g.Z);w.Int(g.Owner);w.Int(g.Day);w.Int(g.PackedKind);}records[0]=w.Finish();
        w=new Writer(s,HousePositions,128,3);w.Int(s.HousePlaced?1:0);w.Int(t.HouseX);w.Int(t.HouseZ);for(int i=0;i<6;i++){w.Int(t.Residents[i].HomeX);w.Int(t.Residents[i].HomeZ);}records[1]=w.Finish();
        w=new Writer(s,ShopStates,128,3);w.Int(t.Spending);w.Int(t.StockCount);for(int i=0;i<12;i++)w.Int(t.Stock[i]);records[2]=w.Finish();
        w=new Writer(s,PlayerVillager,4096+24*t.PlacedCount,3);
        int[] fields={s.Wallet,(int)s.Savings,(int)(s.Savings>>32),(int)s.Debt,(int)(s.Debt>>32),s.Species,s.Palette,s.Tool,s.Shirt,s.HouseTier,s.GardenTier,s.PendingKind,s.PendingTier,s.PendingDay,s.Tutorial,s.MetMask,s.Jobs,s.JobDay,s.MailCount,s.Roof,s.Wall,s.Fence,s.Mailbox,s.Exterior,s.BackpackTier,(int)(s.X*1024),(int)(s.Z*1024)};
        for(int i=0;i<fields.Length;i++)w.Int(fields[i]);w.Text(s.Name);w.Text(s.Catchphrase);
        for(int i=0;i<GameState.MaximumPockets;i++)w.Int(s.Pockets[i]);for(int i=0;i<64;i++)w.Int(s.Owned[i]);for(int i=0;i<s.MailCount;i++)w.Int(s.Mail[i]);
        for(int i=0;i<6;i++){var v=t.Residents[i];w.Int(v.Friendship);w.Int(v.Request);w.Int(v.RequestDay);w.Int(v.Met);}
        w.Int(t.PlacedCount);for(int i=0;i<t.PlacedCount;i++){var p=t.Placed[i];w.Int(p.Item);w.Int(p.X);w.Int(p.Z);w.Int(p.TransformWord);w.Int(p.Room);w.Int(p.Owner);}var buildingFields=BuildingSave.EncodeLegacy(s);for(int i=0;i<buildingFields.Length;i++)w.Int(buildingFields[i]);records[3]=w.Finish();return records;
    }
    public static GameState Decode(byte[][] records)
    {return Decode(records,null);}
    internal static GameState Decode(byte[][] records,Town? snapshot,Jobs.OfflineJobLedger? textMemo=null,int referencedEconomySequence=-1,bool hasRuntimeClock=false,long runtimeClock=0)
    {
        if(records.Length==PartCount)return DecodeProfiles(records,snapshot,textMemo,referencedEconomySequence,hasRuntimeClock,runtimeClock);if(records.Length!=4)throw new InvalidOperationException("Incomplete save set");var r=new Reader(records[0],TownData);var root=r;
        if(snapshot!=null&&(r.Version!=4||r.Seed!=snapshot.Seed))throw new InvalidOperationException("Readback snapshot identity mismatch");
        var s=snapshot==null?new GameState(r.Seed):new GameState(r.Seed,snapshot);s.Sequence=r.Sequence;var t=s.Town;if(snapshot==null)t.Paths.Clear();
        r.Range(Town.Width,Town.Width);r.Range(Town.Height,Town.Height);r.Range(1,TownGenerator.Version);t.Day=r.Int();t.Month=r.Int();r.Rle(t.Tiles,r.Version>=2?(int)Terrain.CoastWest:7,snapshot!=null);r.Rle(t.Elevation,TerrainElevation.MaximumMode,snapshot!=null);
        for(int i=0;i<6;i++){var v=t.Residents[i];v.X=r.Int();v.Z=r.Int();v.Name=r.Text(24);v.PosX=r.Int()/1024f;v.PosZ=r.Int()/1024f;}
        t.GroundCount=r.Range(0,512);for(int i=0;i<t.GroundCount;i++){var g=t.Ground[i];g.Item=r.Int();g.X=r.Int();g.Z=r.Int();g.Owner=r.Int();g.Day=r.Int();g.RestoreKind(r.Range(0,12));}r.End();
        r=new Reader(records[1],HousePositions);r.Match(root);s.HousePlaced=r.Range(0,1)==1;t.HouseX=r.Int();t.HouseZ=r.Int();for(int i=0;i<6;i++){t.Residents[i].HomeX=r.Int();t.Residents[i].HomeZ=r.Int();}r.End();
        r=new Reader(records[2],ShopStates);r.Match(root);t.Spending=r.Int();t.StockCount=r.Int();for(int i=0;i<12;i++)t.Stock[i]=r.Int();r.End();
        r=new Reader(records[3],PlayerVillager);r.Match(root);s.Wallet=r.Int();uint low=(uint)r.Int();int high=r.Int();s.Savings=((long)high<<32)|low;low=(uint)r.Int();high=r.Int();s.Debt=((long)high<<32)|low;
        s.Species=r.Int();s.Palette=r.Int();s.Tool=r.Int();s.Shirt=r.Int();s.HouseTier=r.Int();s.GardenTier=r.Int();s.PendingKind=r.Int();s.PendingTier=r.Int();s.PendingDay=r.Int();s.Tutorial=r.Int();s.MetMask=r.Int();s.Jobs=r.Int();s.JobDay=r.Int();s.MailCount=r.Range(0,128);s.Roof=r.Int();s.Wall=r.Int();s.Fence=r.Int();s.Mailbox=r.Int();s.Exterior=r.Int();s.BackpackTier=r.Int();s.X=r.Int()/1024f;s.Z=r.Int()/1024f;s.Name=r.Text(16);s.Catchphrase=r.Text(32);
        for(int i=0;i<GameState.MaximumPockets;i++)s.Pockets[i]=r.Int();for(int i=0;i<64;i++)s.Owned[i]=r.Int();for(int i=0;i<s.MailCount;i++)s.Mail[i]=r.Int();
        for(int i=0;i<6;i++){var v=t.Residents[i];v.Friendship=r.Int();v.Request=r.Int();v.RequestDay=r.Int();v.Met=r.Int();}
        t.PlacedCount=r.Range(0,256);for(int i=0;i<t.PlacedCount;i++){var p=t.Placed[i];p.Item=r.Int();p.X=r.Range(0,Town.Width-1);p.Z=r.Range(0,Town.Height-1);p.TransformWord=r.Int();p.Room=r.Int();p.Owner=r.Int();}if(root.Version>=3){var fields=new int[BuildingSave.LegacyFieldCount];for(int i=0;i<fields.Length;i++)fields[i]=r.Int();BuildingSave.Decode(s,fields);}r.End();
        // Reuse all legacy range, placement and catalog validation before use.
        if(root.Version<2)WaterTerrain.Migrate(t);
        SaveCodec.UpgradeShop(s);
        s.CaptureProfile();t.Koban.Migrate(s);
        return snapshot==null?SaveCodec.Decode(SaveCodec.Encode(s)):SaveCodec.ValidateSnapshot(SaveCodec.Encode(s),snapshot);
    }
    internal static GameState DecodeProfiles(byte[][] records,Town? snapshot,Jobs.OfflineJobLedger? textMemo,int referencedEconomySequence,bool hasRuntimeClock,long runtimeClock,byte[][]? sections=null,MailboxPages.Reference[]? mailboxPages=null,Func<string,byte[]>? mailboxReader=null)
    {
        var r=new Reader(records[0],TownData);if(!IsProfileTownVersion(r.Version))throw new InvalidOperationException("Invalid shared town schema");var root=r;
        var s=snapshot==null?new GameState(r.Seed):new GameState(r.Seed,snapshot);s.Sequence=r.Sequence;var t=s.Town;if(snapshot==null)t.Paths.Clear();
        r.Range(Town.Width,Town.Width);r.Range(Town.Height,Town.Height);r.Range(1,TownGenerator.Version);t.Day=r.Int();t.Month=r.Int();r.Rle(t.Tiles,(int)Terrain.CoastWest,snapshot!=null);r.Rle(t.Elevation,TerrainElevation.MaximumMode,snapshot!=null);
        for(int i=0;i<6;i++){var v=t.Residents[i];v.X=r.Int();v.Z=r.Int();v.Name=r.Text(24);v.PosX=r.Int()/1024f;v.PosZ=r.Int()/1024f;}
        t.GroundCount=r.Range(0,512);for(int i=0;i<t.GroundCount;i++){var g=t.Ground[i];g.Item=r.Int();g.X=r.Int();g.Z=r.Int();g.Owner=r.Int();g.Day=r.Int();g.RestoreKind(r.Range(0,12));}
        t.PlacedCount=r.Range(0,256);for(int i=0;i<t.PlacedCount;i++){var p=t.Placed[i];p.Item=r.Int();p.X=r.Range(0,Town.Width-1);p.Z=r.Range(0,Town.Height-1);p.TransformWord=r.Int();p.Room=r.Int();p.Owner=r.Int();}
        int active=r.Range(0,3);for(int i=0;i<(r.Version>=11?BuildingWorld.Count:BuildingSave.ProfileBuildingCount);i++)s.BuildingTypes[i]=(byte)r.Range(0,255);
        for(int i=0;i<6;i++){var v=t.Residents[i];v.Space=r.Range(0,43);v.JourneyBuilding=r.Range(-1,BuildingWorld.Count-1);v.JourneyPhase=r.Range(0,5);v.Dwell=r.Range(0,36000);v.Yaw=r.Range(-6434,6434)/1024f;v.JourneyNextX=r.Range(-1,Town.Width-1);v.JourneyNextZ=r.Range(-1,Town.Height-1);if(!BuildingWorld.ValidSpace(v.Space)||(v.JourneyNextX<0)!=(v.JourneyNextZ<0)||v.JourneyPhase==1&&v.JourneyBuilding<0)throw new InvalidOperationException("Invalid shared NPC journey");}
        int layout=r.TownLayout();
        if(layout!=13&&layout!=15&&layout!=17){
            if(r.Version>=6)r.Paths(t.Paths,snapshot!=null);else if(snapshot!=null&&t.Paths.Count!=0)throw new InvalidOperationException("Legacy snapshot contains paths");
            if(r.Version>=7)r.Traffic(t.Traffic,snapshot!=null);
            if(r.Version>=10)r.SnowCheckpoint(t.Traffic,r.Version>=11);
        }
        if(r.Version>=8)t.DaylightLocation=r.Range(r.Version>=9?0:1,DaylightLocations.Count);
        if(r.Version>=9)r.JobState(t.JobState);
        if(r.Version>=11){
            int x=r.Int(),z=r.Int();t.Koban.Restore(x,z);
            int count=r.Range(4,TownLostAndFound.MaximumEncodedWords);if(count>(records[0].Length-r.Offset-4)/4)throw new InvalidOperationException("Truncated lost-property records");
            var recovery=new int[count];for(int i=0;i<count;i++)recovery[i]=r.Int();t.LostAndFound.Decode(recovery);
        }
        if(layout>=16)t.RestoreCalendarName(r.Text(16));
        else if(layout>=14)t.RestoreName(r.Text(16));
        if(layout==12||layout==13||layout>=14&&r.Range(0,1)==1)
        {
            t.SetCardBinding(ReadCardSerial(r),r.Text(32));
            if(r.Range(0,1)==1)t.OfflineCardContainerId=ReadCardSerial(r);
        }
        t.ClearCalendar();
        if(layout>=16){
            t.CalendarZone=r.Int();
            for(int i=0;i<Town.ReceiptCount;i++)t.EventReceipts[i]=r.Range(0,50000);
        }
        t.DarkRooms=0;
        if(r.Version>=11&&r.HasMore)t.ReadLights(r.Int());
        r.End();
        for(int i=0;i<GameState.ProfileCount;i++)s.Profiles[i]=ProfileCodec.Decode(s,i,records[3+i]);
        r=new Reader(records[1],HousePositions);r.Match(root);
        if(r.Version==4)for(int i=0;i<GameState.ProfileCount;i++){
            var p=s.Profiles[i];
            if(r.Range(0,1)!=(p.HousePlaced?1:0)||r.Int()!=p.HouseX||r.Int()!=p.HouseZ)throw new InvalidOperationException("Profile plot differs from shared houses");
        }
        for(int i=0;i<6;i++){t.Residents[i].HomeX=r.Int();t.Residents[i].HomeZ=r.Int();}r.End();
        r=new Reader(records[2],ShopStates);if(referencedEconomySequence<0)r.Match(root);else if(r.Sequence!=referencedEconomySequence||r.Seed!=root.Seed)throw new InvalidOperationException("Mixed economic reference");t.Spending=r.Int();t.StockCount=r.Int();for(int i=0;i<12;i++)t.Stock[i]=r.Int();
        if(r.HasMore){int length=r.Range(154,154);var shop=new int[length];for(int i=0;i<length;i++)shop[i]=r.Int();t.Shop.Decode(shop);}else SaveCodec.UpgradeShop(s);
        if(sections!=null)IncrementalSaveCodec.ReadSections(s,sections,snapshot?.Jobs??textMemo,hasRuntimeClock,runtimeClock,mailboxPages,mailboxReader);
        else if(r.HasMore){int count=r.Range(7,Jobs.OfflineJobLedger.MaximumWords);if(count>(records[2].Length-r.Offset-4)/4)throw new InvalidOperationException("Truncated economic job ledger");t.Jobs.Decode(records[2],r.Offset,count,snapshot?.Jobs??textMemo,hasRuntimeClock,runtimeClock);r.SkipWords(count);}
        if(!t.Jobs.Initialized&&mailboxPages!=null)for(int i=0;i<mailboxPages.Length;i++)if(mailboxPages[i].Mask!=0)throw new InvalidOperationException("Inbox index without a town ledger");
        r.End();s.RestoreProfile(active);s.MigrateJobTutorial(root.CatalogVersion);
        if(root.Version>=11)t.Koban.Validate(s);else t.Koban.Migrate(s);
        return SaveStateValidation.Finish(s);
    }
    public static byte[] EncodeCommit(GameState s,byte[][] records)
    {if(records.Length!=4&&records.Length!=PartCount)throw new InvalidOperationException("Incomplete save commit");var w=new Writer(s,Commit,128,records.Length==4?3:4);for(int i=0;i<records.Length;i++){var r=new Reader(records[i],RecordKind(i));if(r.Sequence!=s.Sequence||r.Seed!=s.Town.Seed)throw new InvalidOperationException("Mixed save commit");w.Int(records[i].Length);w.Int((int)SaveCodec.Crc(records[i],0,records[i].Length-4));}return w.Finish();}
    public static void VerifyCommitted(byte[] commit,byte[][] records)
    {var r=new Reader(commit,Commit);if(records.Length!=(r.Version>=4?PartCount:4))throw new InvalidOperationException("Incomplete save commit");for(int i=0;i<records.Length;i++){var part=new Reader(records[i],RecordKind(i));part.Match(r);if(r.Int()!=records[i].Length||(uint)r.Int()!=SaveCodec.Crc(records[i],0,records[i].Length-4))throw new InvalidOperationException("Save commit mismatch");}r.End();}
    public static GameState DecodeCommitted(byte[] commit,byte[][] records)
    {VerifyCommitted(commit,records);return Decode(records);}
    internal static void ValidateSnapshot(byte[] commit,byte[][] records,Town snapshot)
    {VerifyCommitted(commit,records);Decode(records,snapshot);}
}
