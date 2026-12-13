using AnimalTown.Jobs;

namespace AnimalTown;

public sealed partial class SaveRepository
{
    private Func<string,byte[]> MailboxReader()
        =>storage is IPagedMailboxStorage paged&&paged.SupportsMailboxPages?paged.ReopenMailboxReader():storage.Read;

    private static int BodyMask(OfflineJobLedger ledger,int page)
    {
        if(ledger.Mail.Length==0)return 0;
        int first=MailboxPages.First(page),mask=0;
        for(int i=0;i<MailboxPages.Slots(page);i++)if(ledger.Mail[first+i].BodyWords!=0)mask|=1<<i;
        return mask;
    }

    private static bool ReuseMailboxPage(OfflineJobLedger ledger,int page,MailboxPages.Reference reference,int mask)
    {
        if(mask!=reference.Mask)return false;
        if(mask==0)return true;
        if(ledger.CardMail==null||!ledger.CardMail[page].Same(reference))return false;
        int first=MailboxPages.First(page);
        for(int i=0;i<MailboxPages.Slots(page);i++)
            if((mask&(1<<i))!=0&&ledger.Mail[first+i].CardBodySlot!=first+i+1)return false;
        return true;
    }

    private bool PrepareMailbox(GameState state,IncrementalSaveCodec.Manifest? current,IncrementalSaveCodec.Manifest next,bool[] modified,bool exhausted)
    {
        if(current?.Inbox==null)
        {
            if(storage is not IPagedMailboxStorage paged||!paged.SupportsMailboxPages)return false;
            bool any=false;for(int page=0;page<MailboxPages.Count&&!any;page++)any=BodyMask(state.Town.Jobs,page)!=0;
            if(!any)return false;
        }
        next.Inbox=new MailboxPages.Reference[MailboxPages.Count];
        var ledger=state.Town.Jobs;
        var source=new MailboxPages.Reader(storage.Read);
        bool changed=current?.Inbox==null;
        for(int page=0;page<MailboxPages.Count;page++)
        {
            var prior=current?.Inbox?[page]??default;
            int mask=BodyMask(ledger,page);
            if(ReuseMailboxPage(ledger,page,prior,mask)){next.Inbox[page]=prior;continue;}
            if(mask==0){changed=true;continue;}
            byte[] data=MailboxPages.Encode(ledger,page,mask,source);
            uint checksum=SaveCodec.Crc(data,0,data.Length);
            if(mask==prior.Mask&&data.Length==prior.Length&&checksum==prior.Checksum){next.Inbox[page]=prior;continue;}
            if(exhausted)throw new InvalidOperationException("Save sequence exhausted");
            changed=true;
            int bank=prior.Mask==0?next.Bank:1-ValidMailboxBank(ledger.TownId,page,prior);
            next.Inbox[page]=new MailboxPages.Reference{Bank=bank,Mask=mask,Length=data.Length,Checksum=checksum};
            Publish(MailboxPages.Name(page,bank),data);
            modified[page]=true;
        }
        return changed;
    }

    private int ValidMailboxBank(ulong town,int page,MailboxPages.Reference previous)
    {
        for(int i=0;i<2;i++)try
        {
            int bank=previous.Bank^i;
            _=new MailboxPages.PageData(storage.Read(MailboxPages.Name(page,bank)),page,town,previous);
            return bank;
        }catch(IOException){}catch(InvalidOperationException){}
        throw new IOException("The saved inbox page could not be verified. No letter changes were published.");
    }

    private bool MailboxMatches(GameState state,MailboxPages.Reference[]? pages)
    {
        if(pages==null)return true;
        var ledger=state.Town.Jobs;var reader=new MailboxPages.Reader(storage.Read);
        for(int page=0;page<pages.Length;page++)
        {
            int mask=BodyMask(ledger,page);var expected=pages[page];
            if(ReuseMailboxPage(ledger,page,expected,mask))continue;
            if(mask!=expected.Mask)return false;
            var bytes=MailboxPages.Encode(ledger,page,mask,reader);
            if(bytes.Length!=expected.Length||SaveCodec.Crc(bytes,0,bytes.Length)!=expected.Checksum)return false;
        }
        return true;
    }

    private void MirrorMailbox(GameState state,MailboxPages.Reference[] pages,bool[] modified)
    {
        for(int page=0;page<pages.Length;page++)if(modified[page])
        {
            var expected=pages[page];var bytes=storage.Read(MailboxPages.Name(page,expected.Bank));
            _=new MailboxPages.PageData(bytes,page,state.Town.Jobs.TownId,expected);
            Publish(MailboxPages.Name(page,1-expected.Bank),bytes);
        }
    }
}
