using System.Buffers.Binary;
using System.Text;
using AnimalTown;
using AnimalTown.Jobs;
using AnimalTown.Online;
using Dolphin.Storage;

static void Require(bool ok,string reason){if(!ok)throw new Exception(reason);}
static string Body(int profile,int slot)
{
    string prefix="Letter "+profile+":"+slot+" ";
    return prefix+string.Concat(Enumerable.Repeat("\U0001F332",200-prefix.Length));
}
static SaveRepository Mount(Blocks raw)=>new(new SaveReadCache(new MailStore(raw)));

static void CheckMenuSaves(bool named)
{
    // Exercise the real record store, including the first conversion from an
    // embedded town. Publication and the optional overlay have separate cut points.
    var pocketCard=new Blocks(32);
    var oldStore=new MailStore(pocketCard,true);
    var pocketState=new GameState(7319);
    if(named)pocketState.Town.RestoreName("Brookside");
    pocketState.ResidentJobs.Enable(23495,JobCalendar.At(2027,7,15,12));
    pocketState.Town.SetCardBinding(42,"0123456789ABCDEF0123456789ABCDEF");
    pocketState.Town.Traffic.Visits[33]=61;
    if(named){
        // The first Koban preview wrote the full named layout as v13.
        var preview=SplitSaveCodec.Encode(pocketState);
        var town=preview[0];
        town[4]=13;
        BinaryPrimitives.WriteUInt32LittleEndian(town.AsSpan(town.Length-4),SaveCodec.Crc(town,0,town.Length-4));
        var loadedPreview=SplitSaveCodec.Decode(preview);
        Require(loadedPreview.Town.Name=="Brookside"&&loadedPreview.Town.Traffic.Visits[33]==61,"named preview save");
    }
    new SaveRepository(oldStore).Save(pocketState);
    var original=pocketCard.Clone();
    var oldTown=oldStore.Read("AT-Town0");
    Require(SplitSaveCodec.ReadVersion(oldTown)==(named?14:12)&&Mount(original.Clone()).Load()!.Town.Name==pocketState.Town.Name,"full town name");
    pocketState.Pockets[0]=Catalog.Pear;
    pocketCard.Writes.Clear();
    Mount(pocketCard).SaveFromMenu(pocketState);
    int conversionWrites=pocketCard.Writes.Count;
    var converted=new MailStore(pocketCard);
    var leanTown=converted.Read("AT-Town0");
    Require(SplitSaveCodec.ReadVersion(leanTown)==(named?15:13)&&oldTown.Length-leanTown.Length>=TileTraffic.Bytes+TownPaths.PackedBytes,"traffic still embedded");
    Require(!converted.Contains(FootstepCheckpoint.Name)&&Mount(pocketCard).Load()!.Pockets[0]==Catalog.Pear,"missing footsteps invalidated pockets");
    for(int cut=0;cut<conversionWrites;cut++)foreach(bool torn in new[]{false,true}){
        var disk=original.Clone();
        var state=Mount(disk).Load()!;
        state.Pockets[0]=Catalog.Pear;
        disk.CutAt=cut;disk.Torn=torn;
        try{Mount(disk).SaveFromMenu(state);throw new Exception("cut went unnoticed");}catch(IOException){}
        var loaded=Mount(disk).Load()!;
        Require(loaded.Sequence==1&&loaded.Pockets[0]==Catalog.WorkShirt||loaded.Sequence==2&&loaded.Pockets[0]==Catalog.Pear,"mixed pocket publication");
        Mount(disk).SaveFromMenu(state);
        Require(Mount(disk).Load()!.Pockets[0]==Catalog.Pear,"publication retry lost pockets");
    }
    pocketState.Town.Traffic.SetWinter(true);
    int snowy=Enumerable.Range(34,Town.Cells-34).First(cell=>SnowWear.Covers(pocketState.Town,cell%Town.Width,cell/Town.Width)
        &&pocketState.Town.Walkable(cell%Town.Width,cell/Town.Width));
    pocketState.Town.Traffic.Enter(pocketState.Town,snowy%Town.Width,snowy/Town.Width);
    pocketState.Town.Paths.Set(33,0,1);
    var overlay=FootstepCheckpoint.Capture(pocketState);
    converted.Write(FootstepCheckpoint.Name,overlay);
    var restored=Mount(pocketCard).Load()!;
    Require(restored.Town.Name==pocketState.Town.Name,"menu save lost town name");
    Require(restored.Town.Traffic.Visits[33]==61&&restored.Town.Paths.At(33,0)==1&&restored.Town.Traffic.Winter&&
        restored.Town.Traffic.Snow!.VisitCount(snowy%Town.Width,snowy/Town.Width)==1,"checkpoint failed to restore");
    restored.Town.Traffic.Visits[33]=70;
    pocketCard.Writes.Clear();
    Mount(pocketCard).SaveFromMenu(restored);
    Require(pocketCard.Writes.Count==0&&restored.Sequence==2,"steps advanced the player save");
    restored.Pockets[0]=Catalog.WorkShirt;
    Mount(pocketCard).SaveFromMenu(restored);
    Require(pocketCard.Writes.Count==3&&new MailStore(pocketCard).Read("AT-Town0").SequenceEqual(leanTown),"pocket edit rewrote static town");
    Require(Mount(pocketCard).Load()!.Town.Traffic.Visits[33]==61,"player transaction published live traffic");
    var latestSteps=FootstepCheckpoint.Capture(restored);
    for(int cut=0;cut<2;cut++){
        var disk=pocketCard.Clone();disk.CutAt=cut;disk.Torn=true;
        try{new MailStore(disk).Write(FootstepCheckpoint.Name,latestSteps);throw new Exception("footstep cut went unnoticed");}catch(IOException){}
        var loaded=Mount(disk).Load()!;
        Require(loaded.Sequence==3&&loaded.Pockets[0]==Catalog.WorkShirt,"footstep cut rolled back pockets");
    }
    var damaged=pocketCard.Clone();
    damaged.Corrupt(FootstepCheckpoint.Name);
    var recovered=Mount(damaged).Load()!;
    Require(recovered.Sequence==3&&recovered.Pockets[0]==Catalog.WorkShirt&&recovered.Town.Traffic.Visits[33]==0,"damaged overlay affected save");
    var foreign=new GameState(restored.Town.Seed);
    foreign.Town.SetCardBinding(42,"ABCDEF0123456789ABCDEF0123456789");
    foreign.Town.Traffic.Visits[33]=99;
    new MailStore(pocketCard).Write(FootstepCheckpoint.Name,FootstepCheckpoint.Capture(foreign));
    Require(Mount(pocketCard).Load()!.Town.Traffic.Visits[33]==0,"another town supplied footsteps");
    // A torn directory during handoff still selects one complete source
    // of personal banks. The browser entry has both copies before retirement.
    foreach(bool torn in new[]{false,true}){
        var disk=pocketCard.Clone();
        var directory=new TownCardRecords(disk);
        byte[] first=directory.Read("AT-Player0"),second=directory.Read("AT-Player1");
        disk.CutAt=0;disk.Torn=torn;
        try{directory.DeletePair("AT-Player0","AT-Player1");throw new Exception("retirement cut unnoticed");}catch(IOException){}
        directory=new TownCardRecords(disk);
        Require(directory.Contains("AT-Player0")==directory.Contains("AT-Player1"),"half-retired villager");
        if(directory.Contains("AT-Player0"))
            Require(directory.Read("AT-Player0").SequenceEqual(first)&&directory.Read("AT-Player1").SequenceEqual(second),"retirement changed bank");
    }
    var cachedDisk=new Blocks(8);
    var sectors=new SaveBlockCache(cachedDisk);
    var sector=new byte[8192];
    sectors.Read(2,sector);sectors.Read(2,sector);
    Require(cachedDisk.Reads.Count==1,"repeated sector read");
    sector[1]=7;
    sectors.Write(2,sector);sector[1]=0;sectors.Read(2,sector);
    Require(cachedDisk.Reads.Count==2&&sector[1]==7,"verification did not reach card");
    Console.WriteLine($"Menu save checks passed with {conversionWrites} conversion writes, three pocket writes, independent winter paths and interrupted publications.");
}
NeighbourFavorChecks.Run();
TownWorkChecks.Run();
CheckMenuSaves(false);
CheckMenuSaves(true);

var raw=new Blocks(192);
var store=new MailStore(raw,initialize:true);
var repository=new SaveRepository(store);
var town=new GameState(314159);
long now=JobCalendar.At(2026,12,13,13,0,0);
// A background save must never switch the visible player to the host. Loading
// that profile, even momentarily, would also collect their shop proceeds.
SaveRepository TravelCard(int seed)
{
    var state=new GameState(seed){Tutorial=7};
    state.ResidentJobs.Enable((ulong)(100000+seed),now);
    var card=new SaveRepository(new MailStore(new Blocks(96),initialize:true));
    card.Save(state);
    return card;
}
var home=TravelCard(61);
var destination=TravelCard(62);
var visitor=new OfflineTownTravel(home,destination).Depart(0,now);
int anchor=visitor.Town.Jobs.Trip.ResidentAnchor;
visitor.Town.Shop.Proceeds[anchor]=10;
visitor.Pockets[0]=Catalog.Pear;
SplitSaveCodec.Encode(visitor);
Require(visitor.Visiting&&visitor.Town.Shop.Proceeds[anchor]==10,"split encoding activated the host");
destination.Save(visitor);
Require(visitor.Visiting&&visitor.Town.Shop.Proceeds[anchor]==10,"card save activated the host");
var resumed=destination.Load()!;
Require(resumed.Visiting&&resumed.Pockets[0]==Catalog.Pear&&resumed.Profiles[anchor].Pockets[0]==Catalog.WorkShirt,"visitor pockets crossed profiles");

for(int p=0;p<GameState.ProfileCount;p++)town.SelectProfile(p);
town.SelectProfile(0);
town.ResidentJobs.Enable(123456789,now);
for(int p=0;p<GameState.ProfileCount;p++)for(int row=0;row<OfflineJobLedger.MailboxCapacity;row++)
    Require(town.ResidentJobs.DeliverOnlineText(town.Town.Jobs.Npc(0),town.Town.Jobs.Player(p),Body(p,row),now),"populate mailbox");
var ledger=town.Town.Jobs;
var gifted=ledger.Mail[0];gifted.Gift=1;ledger.Mail.Set(0,gifted);
repository.Save(town);
Require(store.PageRecords==MailboxPages.Count*2,"all mailbox pages mirrored at full capacity");
Require(town.Town.Jobs.Letter(0,0).Body==null,"saved inbox bodies still in gameplay memory");
var bodySectors=raw.BodySectors();
var baseline=raw.Clone();
raw.Reads.Clear();
var loaded=Mount(raw).Load()??throw new Exception("town load");
Require(raw.Reads.All(block=>!bodySectors.Contains(block)),"boot read inbox body sectors");
for(int p=0;p<GameState.ProfileCount;p++)for(int row=0;row<OfflineJobLedger.MailboxCapacity;row++)
{
    var message=loaded.Town.Jobs.Letter(p,row);
    Require(message.Body==null&&message.CardBodySlot==p*OfflineJobLedger.MailboxCapacity+row+1,"boot materialized a letter or lost its locator");
}
loaded.X+=.125f;
raw.Reads.Clear();raw.Writes.Clear();
Mount(raw).Save(loaded);
Require(raw.Reads.All(block=>!bodySectors.Contains(block)),"healthy position-only save read inbox body sectors");
Require(raw.Writes.All(block=>!bodySectors.Contains(block)),"position-only save rewrote an inbox sector");

loaded.SelectProfile(2);
raw.Reads.Clear();
loaded.Town.Jobs.OpenInboxPage(2,0);
for(int row=0;row<10;row++)Require(loaded.ResidentJobs.ReadLetter(row)==Body(2,row),"first page body or wrong profile");
Require(raw.Reads.Count(bodySectors.Contains)==1,"first page did not fit one body sector");
raw.Reads.Clear();
loaded.Town.Jobs.OpenInboxPage(2,10);
Require(loaded.ResidentJobs.ReadLetter(13)==Body(2,13),"second page body");
Require(raw.Reads.Count(bodySectors.Contains)==1,"second page did not fit one body sector");
loaded.Town.Jobs.CloseInboxPage();
raw.Reads.Clear();
loaded.Town.Jobs.OpenInboxPage(2,10);
Require(raw.Reads.Count(bodySectors.Contains)==1,"closed mailbox retained the page");
loaded.Town.Jobs.CloseInboxPage();

var swap=Mount(baseline).Load()!;
swap.ResidentJobs.Enable(123456789,now);
Require(swap.ResidentJobs.DiscardLetter(1,false,swap.ResidentJobs.NextCommandSequence).Result==JobResult.Ok,"discard letter");
Mount(baseline).Save(swap);
var afterDiscard=Mount(baseline).Load()!;
Require(afterDiscard.MailCount==127&&afterDiscard.ResidentJobs.ReadLetter(1)==Body(0,127),"discard must keep the moved last letter");

var portableState=Mount(raw).Load()!;
using(var export=Mount(raw).OpenCheckpointExport(portableState))
{
    var bytes=new byte[export.Length];int at=0,n;
    while((n=export.Read(bytes,at,Math.Min(4096,bytes.Length-at)))>0)at+=n;
    Require(at==bytes.Length,"portable upload truncated");
    var records=new byte[SplitSaveCodec.PartCount][];at=0;
    byte[] Record(){int length=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at,4));at+=4;var part=bytes.AsSpan(at,length).ToArray();at+=length;return part;}
    byte[] commit=Record();for(int part=0;part<records.Length;part++)records[part]=Record();
    var imported=SplitSaveCodec.DecodeCommitted(commit,records);
    imported.SelectProfile(3);
    Require(imported.ResidentJobs.ReadLetter(127)==Body(3,127)&&imported.Town.Jobs.CardMail==null,"portable checkpoint must carry inline bodies");
}

var smaller=new Blocks(64);
var smallTown=new GameState(271828);
smallTown.ResidentJobs.Enable(271828,now);
Require(smallTown.ResidentJobs.DeliverOnlineText(smallTown.Town.Jobs.Npc(0),smallTown.Town.Jobs.Player(0),"A short letter.",now),"small letter");
new SaveRepository(new MailStore(smaller,initialize:true)).Save(smallTown);
Require(smaller.SectorsFor(MailboxPages.Name(0,0)).Intersect(smaller.SectorsFor(MailboxPages.Name(0,1))).Count()==0,"tiny page mirrors shared a sector");

const string previousRelease="0.165.0",release="0.166.0",nextRelease="0.167.0";
var noticeTown=Mount(smaller).Load()!;
Require(!noticeTown.Town.Jobs.HasSeenReleaseNote(release),"older save starts with an unseen release note");
noticeTown.Town.Jobs.MarkReleaseNoteSeen(previousRelease);
noticeTown.Town.Jobs.MarkReleaseNoteSeen(release);
int revision=noticeTown.Town.Jobs.Revision;
noticeTown.Town.Jobs.MarkReleaseNoteSeen(release);
Require(noticeTown.Town.Jobs.Revision==revision,"viewing the same release note twice changes nothing");
Mount(smaller).Save(noticeTown);
var reloadedNoticeTown=Mount(smaller).Load()!;
reloadedNoticeTown.SelectProfile(1);
Require(reloadedNoticeTown.Town.Jobs.HasSeenReleaseNote(previousRelease)&&reloadedNoticeTown.Town.Jobs.HasSeenReleaseNote(release),"seen notes survive saving and switching profiles");
Require(!reloadedNoticeTown.Town.Jobs.HasSeenReleaseNote(nextRelease),"new release notes are unseen");

var latest=new ReleasePost(nextRelease,"latest","");
var history=new[]{new ReleasePost(release,"second","## Second"),new ReleasePost("0.165.1","skipped",""),new ReleasePost(previousRelease,"first","")};
var noticeLedger=reloadedNoticeTown.Town.Jobs;
var board=ReleasePost.ForTown(noticeLedger,latest,history);
Require(board.Count==3&&board[0].Version==nextRelease&&board[1].Markdown=="## Second"&&board[2].Summary=="first","newest first with saved posts and no skipped releases");
noticeLedger.MarkReleaseNoteSeen(nextRelease);
Require(ReleasePost.ForTown(noticeLedger,latest,history).Count==3,"reopening a read update does not add another post");
Require(ReleasePost.ForTown(noticeLedger,new ReleasePost("dev","",""),history).Count==2,"no empty update slot");
Require(ReleasePost.ForTown(noticeLedger,history[0],history).Count==2,"the current release appears only once");

var damaged=raw.Clone();
damaged.Corrupt(MailboxPages.Name(MailboxPages.Page(0),0));
var recovered=Mount(damaged).Load()!;
Require(recovered.ResidentJobs.ReadLetter(0)==Body(0,0),"recover a single bad page from mirror");
recovered.Town.Jobs.CloseInboxPage();
damaged.Corrupt(MailboxPages.Name(MailboxPages.Page(0),1));
var damagedLoad=Mount(damaged).Load()!;
Require(!damagedLoad.Town.Jobs.Letter(0,0).Read,"fixture must begin unread");
try{damagedLoad.ResidentJobs.ReadLetter(0);throw new Exception("accepted two damaged page copies");}
catch(IOException){}
Require(!damagedLoad.Town.Jobs.Letter(0,0).Read,"broken page marked a letter read");
Require(damagedLoad.ResidentJobs.ReadLetter(10)==Body(0,10),"broken page blocked an independent page");

var unavailable=raw.Clone();
var disconnected=Mount(unavailable).Load()!;
unavailable.Absent=true;
try{disconnected.Town.Jobs.OpenInboxPage(0,0);throw new Exception("served unavailable card");}
catch(IOException){}
unavailable.Absent=false;
Require(disconnected.ResidentJobs.ReadLetter(0)==Body(0,0),"reinsert original card");

void CollectAndDiscard(GameState state)
{
    state.ResidentJobs.Enable(123456789,now);
    Require(state.ResidentJobs.TakeMailPresent(0,state.ResidentJobs.NextCommandSequence).Result==JobResult.Ok,"claim attached item");
    Require(state.ResidentJobs.DiscardLetter(0,false,state.ResidentJobs.NextCommandSequence).Result==JobResult.Ok,"discard collected letter");
}
var success=raw.Clone();
var winner=Mount(success).Load()!;CollectAndDiscard(winner);
success.Writes.Clear();Mount(success).Save(winner);int writeCount=success.Writes.Count;
int cuts=0;
foreach(bool torn in new[]{true,false})
for(int cut=0;cut<writeCount;cut++)
{
    var interrupted=raw.Clone();var playing=Mount(interrupted).Load()!;CollectAndDiscard(playing);
    interrupted.CutAt=cut;interrupted.Torn=torn;
    try{Mount(interrupted).Save(playing);throw new Exception("cut was not injected");}
    catch(IOException){}
    interrupted.CutAt=-1;
    var reboot=Mount(interrupted).Load()??throw new Exception("interruption lost town at write "+cut);
    bool item=reboot.Pockets.Contains(1);
    Require(reboot.MailCount==(item?127:128),"gift and mailbox committed separately at "+cut);
    Require(reboot.Town.Jobs.Letter(0,0).Gift==(item?0:1),"gift lost or duplicated at "+cut);
    Require(reboot.ResidentJobs.ReadLetter(0)==Body(0,item?127:0),"interrupted publication exposed wrong letter at "+cut);
    Mount(interrupted).Save(playing);
    var retried=Mount(interrupted).Load()!;
    Require(retried.Pockets.Contains(1)&&retried.MailCount==127&&retried.ResidentJobs.ReadLetter(0)==Body(0,127),"same-session retry did not settle the gift and layout at "+cut);
    cuts++;
}
var postcardOwner = loaded.Town.Jobs.Player(0);
var postcardOrigin = loaded.Town.Jobs.Player(1);
var picture = new byte[TravelPostcards.ScreenshotBytes];
picture[0] = 0xff;
picture[^1] = 0x7f;
var postcards = new TravelPostcard[TravelPostcards.Capacity];
for (int i = 0; i < postcards.Length; i++)
    postcards[i] = new TravelPostcard(Guid.NewGuid().ToString("D"), "Willow Bay", "Pip",
        "0000000001020304/0000000000000005", "I saw the water from the shore.", now - i * 86400,
        i == 0 ? now : null, picture);
string postcardRecord = TravelPostcards.RecordName(0);
var postcardBytes = TravelPostcards.Encode(postcardOwner, postcards);
var postcardStore = new MailStore(new Blocks(32), initialize: true);
postcardStore.Write(postcardRecord, postcardBytes);
var readPostcards = TravelPostcards.Decode(postcardOwner, postcardStore.Read(postcardRecord));
Require(readPostcards.Length == 4 && readPostcards[0].ReadAt == now && readPostcards[1].ReadAt == null &&
    readPostcards[3].SentAt == postcards[3].SentAt && readPostcards[3].Screenshot.SequenceEqual(picture) &&
    readPostcards[3].Villager == "Pip" && readPostcards[3].Text == postcards[3].Text, "postcard record round-trip");
Require(TravelPostcards.Decode(postcardOrigin, postcardBytes).Length == 0, "another villager's postcards were loaded");
try { TravelPostcards.Decode(postcardOwner, postcardBytes[..^1]); throw new Exception("accepted a truncated postcard record"); }
catch (InvalidOperationException) {}
Console.WriteLine("Travel postcard record checks passed: four bounded screenshots, separate owner, read timestamps and truncation.");

Console.WriteLine("Mailbox card checks passed: 512 letters, zero body-sector reads at boot/position save, one sector per page, "+cuts+" power-loss/retry cases, canonical export and corruption recovery.");

sealed class MailStore : ISaveStorage,IPagedMailboxStorage,ISaveBatchStorage
{
    private readonly Blocks blocks;
    private readonly TownCardRecords directory;
    internal MailStore(Blocks blocks,bool initialize=false){this.blocks=blocks;directory=new TownCardRecords(blocks,initialize);}
    public bool TryWriteBatch(string[] names,byte[][] values,int count)=>directory.TryWriteBatch(names,values,count);
    internal bool Contains(string name)=>directory.Contains(name);
    internal int PageRecords=>directory.Names().Count(MailboxPages.IsPageFile);
    public bool SupportsMailboxPages=>true;
    public Func<string,byte[]> ReopenMailboxReader()=>name=>new TownCardRecords(blocks,directoryOnly:true).Read(name);
    public byte[] Read(string name)=>directory.Read(name);
    public void Write(string name,byte[] bytes)=>directory.Write(name,bytes);
}

sealed class Blocks : ICardBlockStorage
{
    private readonly byte[][] data;
    internal readonly List<int> Reads=new(),Writes=new();
    internal bool Absent,Torn;
    internal int CutAt=-1;
    private int attempted;
    internal Blocks(int blocks){data=Enumerable.Range(0,blocks).Select(_=>new byte[TownCardRecords.BlockBytes]).ToArray();}
    int ICardBlockStorage.Blocks=>data.Length;
    internal Blocks Clone()
    {
        var copy=new Blocks(data.Length);for(int i=0;i<data.Length;i++)data[i].CopyTo(copy.data[i],0);return copy;
    }
    public void Read(int block,byte[] bytes){if(Absent)throw new IOException("card removed");Reads.Add(block);data[block].CopyTo(bytes,0);}
    public void Write(int block,byte[] bytes)
    {
        Writes.Add(block);
        if(CutAt>=0&&attempted++==CutAt)
        {
            Array.Copy(bytes,data[block],Torn?bytes.Length/2:bytes.Length);
            throw new IOException("simulated power loss");
        }
        bytes.CopyTo(data[block],0);
    }
    private static int Int(byte[] b,int at)=>BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at,4));
    private IEnumerable<(string Name,int Sector,int Offset)> BodyEntries()
    {
        for(int bank=0;bank<2;bank++)for(int i=0;i<TownCardRecords.MaximumRecords;i++)
        {
            var root=data[bank];int at=32+i*48;
            int len=Array.IndexOf(root,(byte)0,at,32)-at;
            if(len<=0)continue;
            string name=Encoding.ASCII.GetString(root,at,len);
            if(name==FootstepCheckpoint.Name||MailboxPages.IsPageFile(name))yield return (name,Int(root,at+32),Int(root,at+36));
        }
    }
    internal IEnumerable<int> SectorsFor(string name)=>BodyEntries().Where(e=>e.Name==name).Select(e=>e.Sector);
    internal HashSet<int> BodySectors()=>BodyEntries().Select(x=>x.Sector).ToHashSet();
    internal void Corrupt(string name)
    {
        foreach(var b in BodyEntries().Where(e=>e.Name==name).Distinct())data[b.Sector][b.Offset+20]^=0x40;
    }
}
