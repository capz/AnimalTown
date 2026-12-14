using AnimalTown.Jobs;

namespace AnimalTown;

// Inbox bodies are different from queued outgoing mail: gameplay needs the
// envelope, but never needs the inbox text to deliver mail or move a gift.
public interface IPagedMailboxStorage
{
    bool SupportsMailboxPages { get; }
    Func<string,byte[]> ReopenMailboxReader();
}

public static class MailboxPages
{
    public const int PageSize=10;
    internal const int PerProfile=(OfflineJobLedger.MailboxCapacity+PageSize-1)/PageSize;
    internal const int Count=GameState.ProfileCount*PerProfile, MaximumBytes=8192;
    private const int Magic=0x314c4d41;
    internal static int Page(int slot)=>slot/OfflineJobLedger.MailboxCapacity*PerProfile+slot%OfflineJobLedger.MailboxCapacity/PageSize;
    internal static int First(int page)=>page/PerProfile*OfflineJobLedger.MailboxCapacity+page%PerProfile*PageSize;
    internal static int Slots(int page)=>Math.Min(PageSize,OfflineJobLedger.MailboxCapacity-(page%PerProfile)*PageSize);
    internal static string Name(int page,int bank)=>new string(new[]{
        'A','T','-','M','a','i','l',(char)('0'+page/10),(char)('0'+page%10),(char)('0'+bank)});
    public static bool IsPageFile(string name)
    {
        if(name.Length!=10||!name.StartsWith("AT-Mail")||name[9]!='0'&&name[9]!='1')return false;
        int a=name[7]-'0',b=name[8]-'0';return (uint)a<=9&&(uint)b<=9&&a*10+b<Count;
    }

    internal struct Reference
    {
        internal int Bank,Mask,Length;
        internal uint Checksum;
        internal bool Same(Reference other)=>Mask==other.Mask&&Length==other.Length&&Checksum==other.Checksum;
    }

    internal sealed class PageData
    {
        private readonly byte[] bytes;
        private readonly int[] offsets=new int[PageSize],lengths=new int[PageSize];
        private readonly JobIdentity[] ids=new JobIdentity[PageSize];
        internal PageData(byte[] bytes,int index,ulong town,Reference reference)
        {
            this.bytes=bytes;
            if(bytes.Length!=reference.Length||bytes.Length<24||bytes.Length>MaximumBytes||(bytes.Length&3)!=0||SaveCodec.Crc(bytes,0,bytes.Length)!=reference.Checksum)
                throw new IOException("Inbox page failed verification");
            var r=new JobWireReader(bytes,0,bytes.Length/4);
            if(r.Int()!=Magic||r.Int()!=index||r.ULong()!=town||r.Int()!=reference.Mask)throw new IOException("Inbox page belongs to a different snapshot");
            for(int i=0;i<Slots(index);i++)if((reference.Mask&(1<<i))!=0)
            {
                ids[i]=r.Key(false);lengths[i]=r.Range(1,JobTextBody.MaximumWireWords);
                offsets[i]=r.Position*4;r.Skip(lengths[i]);
            }
            r.End();
        }
        internal int[] Body(int cell,JobIdentity id,int words)
        {
            if(ids[cell]!=id||lengths[cell]!=words||words==0)throw new IOException("Inbox page does not match the letter envelope");
            var body=new int[words];var r=new JobWireReader(bytes,offsets[cell],words);
            for(int i=0;i<words;i++)body[i]=r.Int();
            JobTextBody.Validate(body);
            return body;
        }
    }

    internal sealed class Reader
    {
        private readonly Func<string,byte[]> read;
        private int index=-1;
        private ulong cachedTown;
        private Reference reference;
        private PageData? data;
        internal Reader(Func<string,byte[]> read){this.read=read;}
        internal PageData Read(int page,ulong town,Reference expected)
        {
            if(index==page&&town==cachedTown&&expected.Same(reference))return data!;
            for(int copy=0;copy<2;copy++)try
            {
                var result=new PageData(read(Name(page,expected.Bank^copy)),page,town,expected);
                index=page;cachedTown=town;reference=expected;data=result;return result;
            }catch(IOException){}catch(InvalidOperationException){}
            throw new IOException("Neither copy of this inbox page is readable. Check the original memory card.");
        }
    }

    internal static byte[] Encode(OfflineJobLedger ledger,int page,int mask,Reader reader)
    {
        int first=First(page),words=5;
        for(int i=0;i<Slots(page);i++)if((mask&(1<<i))!=0)words+=5+ledger.Mail[first+i].BodyWords;
        if(words*4>MaximumBytes)throw new InvalidOperationException("Inbox page exceeds one card sector");
        var bytes=new byte[words*4];var w=new JobWireWriter(bytes,0);
        w.Int(Magic);w.Int(page);w.ULong(ledger.TownId);w.Int(mask);
        for(int i=0;i<Slots(page);i++)if((mask&(1<<i))!=0)
        {
            var m=ledger.Mail[first+i];w.Key(m.Id);var body=ledger.ResolveBody(m,reader,out int offset);
            w.Block(body,offset,m.BodyWords);
        }
        return bytes;
    }
}
