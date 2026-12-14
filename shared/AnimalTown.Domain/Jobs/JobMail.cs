namespace AnimalTown.Jobs;

public enum JobMailState { Empty,Queued,Inbox }
public struct JobMailRecord
{
    public JobIdentity Id,Owner,Sender,Recipient,Reservation;
    public JobMailState State;
    public int Gift,ReplyText;
    internal int BodyOffset,BodyWords;
    // One-based source inbox slot, independent of the current UI position.
    internal int CardBodySlot;
    public bool Read,Reply;
    public long SentAt,DueAt;
    internal int[]? Body;
}
public sealed partial class OfflineJobLedger
{
    public const int MailboxCapacity=128,InboxCount=GameState.ProfileCount*MailboxCapacity,OutboxCapacity=64;
    private static readonly JobMailSlots emptyMail=new JobMailSlots(0);
    internal JobMailSlots Mail=emptyMail;
    // Short messages share 2 KB slabs. Larger bodies own their exact packed
    // array (at most 532 bytes after lossless scalar compaction). Even adversarial discards
    // cannot leave one tiny letter pinning a 16 KB or megabyte-sized arena.
    private const int BodySlabWords=512;
    private int[]? mailBodyArena;private int mailBodyUsed;
    internal void EnsureMail(){if(Mail.Length==0)Mail=new JobMailSlots(InboxCount+OutboxCapacity);}
    public JobMailRecord Letter(int profile,int slot)
    {if((uint)profile>=GameState.ProfileCount||(uint)slot>=MailboxCapacity||Mail.Length==0)return default;return Mail[profile*MailboxCapacity+slot];}
    internal void StoreBody(ref JobMailRecord mail,int[] words)
    {
        if(words.Length>JobTextBody.MaximumWireWords)throw new InvalidOperationException("Packed letter exceeds its bound");
        if(words.Length>BodySlabWords){JobMemory.Reclaim();mail.Body=words;mail.BodyOffset=0;mail.BodyWords=words.Length;return;}
        if(mailBodyArena==null||words.Length>mailBodyArena.Length-mailBodyUsed){JobMemory.Reclaim();mailBodyArena=new int[BodySlabWords];mailBodyUsed=0;}
        Array.Copy(words,0,mailBodyArena,mailBodyUsed,words.Length);mail.Body=mailBodyArena;mail.BodyOffset=mailBodyUsed;mail.BodyWords=words.Length;mailBodyUsed+=words.Length;
    }
    internal MailboxPages.Reference[]? CardMail {get;private set;}
    internal Func<string,byte[]>? CardMailReader {get;set;}
    private MailboxPages.Reader? inboxPage;
    private int openInboxPage=-1;
    public void CloseInboxPage(){inboxPage=null;openInboxPage=-1;}
    public void OpenInboxPage(int profile,int slot)
    {
        if((uint)profile>=GameState.ProfileCount||(uint)slot>=MailboxCapacity)throw new ArgumentOutOfRangeException();
        int page=MailboxPages.Page(profile*MailboxCapacity+slot);
        if(openInboxPage==page)return;
        CloseInboxPage();
        if(CardMail==null||CardMail[page].Mask==0)return;
        var reader=new MailboxPages.Reader(CardMailReader??throw new IOException("Inbox card is not mounted"));
        reader.Read(page,TownId,CardMail[page]);
        openInboxPage=page;inboxPage=reader;
    }
    internal int[]? ResolveBody(JobMailRecord m,MailboxPages.Reader? reader,out int offset)
    {
        offset=m.BodyOffset;
        if(m.CardBodySlot==0)return m.Body;
        int slot=m.CardBodySlot-1,page=MailboxPages.Page(slot);
        reader??=(page==openInboxPage?inboxPage:null)??new MailboxPages.Reader(CardMailReader??throw new IOException("Inbox card is not mounted"));
        offset=0;
        return reader.Read(page,TownId,CardMail![page]).Body(slot-MailboxPages.First(page),m.Id,m.BodyWords);
    }
    internal void AdoptMailbox(MailboxPages.Reference[] pages,Func<string,byte[]> reader)
    {
        CloseInboxPage();CardMail=pages;CardMailReader=reader;
        for(int i=0;i<InboxCount&&i<Mail.Length;i++)
        {
            var m=Mail[i];if(m.BodyWords==0)continue;
            if(m.CardBodySlot==i+1&&m.Body==null)continue;
            m.CardBodySlot=i+1;m.Body=null;m.BodyOffset=0;Mail.Set(i,m);
        }
        // Outgoing or newly staged letters still own any slabs they reference.
        mailBodyArena=null;mailBodyUsed=0;
    }
    private void WriteMail(JobWireWriter w,bool externalInbox,Func<string,byte[]>? readMailbox)
    {
        int count=0;for(int i=0;i<Mail.Length;i++)if(Mail[i].State!=JobMailState.Empty)count++;w.Int(count);
        var source=readMailbox??CardMailReader;
        var reader=source==null||w.Sizing||externalInbox?null:new MailboxPages.Reader(source);
        for(int i=0;i<Mail.Length;i++)if(Mail[i].State!=JobMailState.Empty)
        {
            var m=Mail[i];w.Int(i);w.Key(m.Id);w.Key(m.Owner);w.Key(m.Sender);w.Key(m.Recipient);w.Key(m.Reservation);w.Int((int)m.State);w.Int(m.Gift);w.Int(m.ReplyText);w.Int(m.Read?1:0);w.Int(m.Reply?1:0);w.Long(m.SentAt);w.Long(m.DueAt);
            if(externalInbox&&i<InboxCount&&m.BodyWords!=0){w.Int(1);w.Int(int.MinValue+m.BodyWords);}
            else if(w.Sizing){w.Count+=1+m.BodyWords;}
            else {var body=ResolveBody(m,reader,out int offset);w.Block(body,offset,m.BodyWords);}
        }
    }
    private JobMailRecord ReadbackBody(int slot,JobIdentity id)
    {if(readbackMemo==null)return default;if(slot<readbackMemo.Mail.Length&&readbackMemo.Mail[slot].Id==id)return readbackMemo.Mail[slot];for(int i=0;i<readbackMemo.Mail.Length;i++)if(readbackMemo.Mail[i].Id==id)return readbackMemo.Mail[i];return default;}
    private static bool SameEnvelope(in JobMailRecord a,in JobMailRecord b)=>a.Id==b.Id&&a.Owner==b.Owner&&a.Sender==b.Sender&&a.Recipient==b.Recipient&&a.Reservation==b.Reservation&&a.State==b.State&&a.Gift==b.Gift&&a.ReplyText==b.ReplyText&&a.Read==b.Read&&a.Reply==b.Reply&&a.SentAt==b.SentAt&&a.DueAt==b.DueAt&&a.CardBodySlot==b.CardBodySlot&&a.Body==b.Body&&a.BodyOffset==b.BodyOffset&&a.BodyWords==b.BodyWords;
    private void ReadMail(JobWireReader r)
    {
        int count=r.Range(0,InboxCount+OutboxCapacity);if(count>0)EnsureMail();
        var masks=CardMail==null?null:new int[MailboxPages.Count];
        // Validate every envelope/body, but share identical metadata pages with
        // the source snapshot. Either owner copies a page before changing it.
        bool[]? seen=null;
        if(count>0&&readbackMemo!=null&&readbackMemo.TownId==TownId&&readbackMemo.Mail.Length==Mail.Length){Mail=readbackMemo.Mail.Share();seen=new bool[Mail.Length];}
        for(int n=0;n<count;n++){
            int at=r.Range(0,Mail.Length-1);if(seen!=null?seen[at]:Mail[at].State!=JobMailState.Empty)throw new InvalidOperationException("Duplicate saved letter slot");if(seen!=null)seen[at]=true;
            var m=new JobMailRecord{Id=r.Key(false),Owner=r.Key(false),Sender=r.Key(false),Recipient=r.Key(false),Reservation=r.Key(),State=(JobMailState)r.Range(1,2),Gift=r.Range(0,Catalog.Items.Length-1),ReplyText=r.Range(0,255),Read=r.Range(0,1)==1,Reply=r.Range(0,1)==1,SentAt=r.Long(),DueAt=r.Long(),Body=null};
            var prior=masks!=null&&at<InboxCount?default:ReadbackBody(at,m.Id);m.Body=r.Block(JobTextBody.MaximumWireWords,prior.Body,prior.BodyOffset,prior.BodyWords,out m.BodyOffset,out m.BodyWords);
            if(masks!=null&&at<InboxCount&&m.Body!=null)
            {
                if(m.BodyWords!=1||m.Body[m.BodyOffset]<=int.MinValue||m.Body[m.BodyOffset]>int.MinValue+JobTextBody.MaximumWireWords)throw new InvalidOperationException("Invalid inbox body marker");
                m.BodyWords=m.Body[m.BodyOffset]-int.MinValue;m.Body=null;m.BodyOffset=0;m.CardBodySlot=at+1;
                int page=MailboxPages.Page(at);masks[page]|=1<<(at-MailboxPages.First(page));
            }
            if((m.State==JobMailState.Inbox)!=(at<InboxCount)||m.DueAt<m.SentAt||!m.Reply&&m.BodyWords==0)throw new InvalidOperationException("Invalid saved letter envelope");
            if(m.Body!=null){
                JobTextBody.Validate(m.Body,m.BodyOffset,m.BodyWords);
                if(m.Body!=prior.Body){
                    var compact=JobTextBody.Compact(m.Body);bool same=prior.Body!=null&&prior.BodyWords==compact.Length;
                    for(int i=0;same&&i<compact.Length;i++)if(compact[i]!=prior.Body![prior.BodyOffset+i])same=false;
                    if(same){m.Body=prior.Body;m.BodyOffset=prior.BodyOffset;m.BodyWords=prior.BodyWords;}
                    else StoreBody(ref m,compact);
                }
            }if(seen==null||!SameEnvelope(m,Mail[at]))Mail.Set(at,m);
        }
        if(masks!=null)for(int i=0;i<masks.Length;i++)if(masks[i]!=CardMail![i].Mask)throw new InvalidOperationException("Inbox index differs from its mail envelopes");
        if(seen!=null)for(int i=0;i<Mail.Length;i++)if(!seen[i]&&Mail[i].State!=JobMailState.Empty)Mail.Set(i,default);
    }
}
