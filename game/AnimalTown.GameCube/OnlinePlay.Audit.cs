#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using System.Threading.Tasks;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Timing;

internal sealed partial class OnlinePlay
{
    bool auditRequired, auditIntroductionPending;

    void RequireAudit()
    {
        auditRequired=true;
        Ui.Save(()=>OnlineAuditCard.Begin(home,onlineCardContainer,api.Origin,api.Account));
    }

    void CompleteAudit()
    {
        if(!auditRequired)return;
        while(true)
        {
            try{Ui.Save(()=>OnlineAuditCard.Complete(home,onlineCardContainer,api.Origin,api.Account));break;}
            catch(Exception error)
            {
                if(!IsServiceFailure(error)&&error is not InvalidOperationException)throw;
                RetryAudit(error);
            }
        }
        auditRequired=false;
        auditIntroductionPending=false;
    }

    bool AuditIntroduction()
    {
        if(!auditIntroductionPending)return true;
        if(Ui.ShowReviewIntroduction(serviceTick,session.OnlineCredentials!.AccessExpiresAt-30000000,config.TextureFreeBuildings)<0)return false;
        auditIntroductionPending=false;
        return true;
    }

    int AuditChoice(string dialogue)
    {
        Ui.AuditDecision(dialogue);
        return Ui.Choose(serviceTick,false,session.OnlineCredentials!.AccessExpiresAt-30000000);
    }

    void ConfirmAuditChoice(string path,string body)
    {
        WaitForAudit(OnlineAuditCard.VerifySelectedAsync(onlineCardContainer));
        WaitForAudit(api.Json("POST",path,body,stopping.Token));
        RecoverAuditCheckpoint(ReadAuditStatus());
    }

    OnlineJson ReadAuditStatus()=>WaitForAudit(api.Json("GET","/v1/online/card",null,stopping.Token));

    void RecoverAuditCheckpoint(OnlineJson status)
    {
        var checkpoint=status.Optional("auditCheckpoint");
        if(checkpoint==null||checkpoint.Null)return;
        int sequence=checkpoint.Field("sequence").Int32;
        string fingerprint=checkpoint.Field("sha256").Text;
        if(sequence==home.Sequence)
        {
            if(WaitForAudit(OnlineAuditCard.FingerprintAsync(home,onlineCardContainer))!=fingerprint)
                throw new IOException("publication-fingerprint-mismatch");
        }
        else
        {
            if(sequence!=home.Sequence+1)throw new IOException("audit-checkpoint-sequence-changed");
            using var download=WaitForAudit(api.DownloadAudit(checkpoint,stopping.Token));
            PublishAudit(download);
        }
        WaitForAudit(OnlineAuditCard.VerifySelectedAsync(onlineCardContainer));
        WaitForAudit(api.Json("POST","/v1/online/audit/"+checkpoint.Field("id").Text+"/published",
            "{\"fingerprint\":"+OnlineApi.Quote(fingerprint)+"}",stopping.Token));
    }

    void PublishAudit(OnlineCheckpointDownload download)
    {
        WaitForAudit(OnlineAuditCard.PublishAsync(download,home,onlineCardContainer),saved=>
        {
            home=saved;home.HostedCommerceLocked=true;session.RestoreOnlineHome(home);
        });
    }

    T WaitForAudit<T>(Task<T> request,Action<T>? onCompleted=null)
    {
        Exception? interrupted=null;
        while(!request.IsCompleted)
        {
            try{Ui.PresentAuditSave(interrupted==null?serviceTick:null);}
            catch(Exception error)
            {
                // A failed heartbeat or frame cannot abandon an in-flight card
                // task. Its input and mounted files remain owned until completion.
                interrupted??=error;RuntimeOptions.Wait();
            }
        }
        T result=request.GetAwaiter().GetResult();
        onCompleted?.Invoke(result);
        if(interrupted!=null){if(result is IDisposable resource)resource.Dispose();throw interrupted;}
        return result;
    }

    void RetryAudit(Exception error)
    {
        Ui.Set("Town review","Keep your home card in "+SaveCards.Slot,
            Describe(error)+"\nYour confirmed decisions will be recovered.",new[]{"Try again"},"A: retry");
        Ui.Choose(null,false);
    }

    void ReloadAuditHome()
    {
        while(true)
        {
            try
            {
                OnlineAuditCard.EnsureSelected(onlineCardContainer);
                ReloadHome();
                journal=OnlineTravelCard.Load(home)??throw new IOException("card-reservation-required");
                return;
            }
            catch(Exception error)
            {
                if(!IsServiceFailure(error)&&error is not InvalidOperationException)throw;
                RetryAudit(error);
            }
        }
    }

    int MakeRoomInKoban(string lease)
    {
        string path="/v1/review/"+lease+"/koban";
        int offset=0;
        long revision=0;
        while(true)
        {
            var page=Request("GET",path+"?offset="+offset+(offset==0?"":"&revision="+revision),
                title:"Koban storage",detail:"Checking what you can claim…");
            revision=page.Field("revision").Number;
            var entries=page.Field("entries").Children;
            var next=page.Optional("next");
            bool more=next!=null&&!next.Null;
            if(entries.Count>3)throw new FormatException("Invalid Koban review page.");
            if(!page.Field("pocketAvailable").Flag||entries.Count==0)
            {
                Ui.Set("Koban storage","This decision needs more room.","There is nothing you can claim into your pockets right now.",
                    new[]{"Review choices again"},"A: continue");
                return Ui.Choose(serviceTick,false,session.OnlineCredentials!.AccessExpiresAt-30000000)<0?2:3;
            }
            var rows=new string[entries.Count+1];
            for(int i=0;i<entries.Count;i++)
            {
                int item=entries[i].Field("item").Int32;
                if(!Catalog.Valid(item))throw new FormatException("Invalid Koban item.");
                rows[i]="Claim "+Catalog.Items[item].Name;
            }
            rows[entries.Count]=more?"More items":"Review choices again";
            Ui.Set("Koban storage","Make room for this decision.","Claim an item into your pockets, then review the change again.",rows,"D-pad / A: choose");
            int choice=Ui.Choose(serviceTick,false,session.OnlineCredentials!.AccessExpiresAt-30000000);
            if(choice<0)return 2;
            if(choice==entries.Count)
            {
                if(!more)return 3;
                offset=next!.Int32;
                continue;
            }
            string op=WaitForAudit(OnlineApi.NewId(stopping.Token));
            var chosen=entries[choice];
            ConfirmAuditChoice(path+"/ops","{\"id\":"+OnlineApi.Quote(op)+",\"revision\":"+revision+",\"index\":"+
                chosen.Field("index").Number+",\"item\":"+chosen.Field("item").Number+"}");
            return 3;
        }
    }
}
#endif
