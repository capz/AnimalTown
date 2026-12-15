#if ANIMALTOWN_ONLINE_PLAY
using System.IO;
using AnimalTown;
using AnimalTown.Online;

internal sealed partial class OnlinePlay
{
    ulong onlineCardContainer;

    bool OfflineOnSelectedCard()
    {
        if(!home.Town.OfflineCardContainerId.HasValue)return false;
        using var card=SaveCards.Mount();
        return home.Town.OfflineCardContainerId==card.ReadContainerSerial();
    }

    bool PrepareOnlineCard()
    {
        using(var card=SaveCards.Mount())
            onlineCardContainer=card.ReadContainerSerial();
        var town=home.Town;
        if(auditRequired)OnlineAuditCard.VerifyService(home,onlineCardContainer,api.Origin,api.Account);
        if(town.OfflineCardContainerId==onlineCardContainer)
        {
            if(!HasPendingReturn)home.HostedCommerceLocked=false;
            return false;
        }
        // Older pending returns need their exact v11 checkpoint through
        // acknowledgement. The next sync upgrades the returned card.
        if(town.TownLinkCode.Length==0)
        {
            if(HasPendingReturn)return true;
            if(journal==null)
            {
                var oldHead=Request("GET","/v1/online/card",title:"Sync town",detail:"Checking the existing town checkpoint…");
                long oldRevision=oldHead.Field("revision").Number;
                if(oldRevision>0)
                {
                    if(!oldHead.Field("pending").Null)throw new IOException("card-lineage-changed");
                    string fingerprint=Fingerprint();
                    if(fingerprint!=oldHead.Field("sha256").Text)throw new IOException("card-lineage-changed");
                    string initialIntent=Await(OnlineApi.NewId(stopping.Token),"Sync town","Recording the existing card checkpoint…");
                    Remember(OnlineTravelPhase.Ready,oldRevision,fingerprint,initialIntent);
                }
            }
            SaveCardBinding();
        }

        string path="/v1/towns/"+api.Account+"/checkpoint-uploads/card-binding";
        var check=Request("POST",path,OnlineApi.CardBinding(home,onlineCardContainer),
            "Sync town","Checking this town’s memory card…");
        if(!check.Field("mismatch").Flag)return true;
        if(auditRequired)throw new IOException("town-card-changed");

        Ui.Set("Different memory card","This town was linked on another memory card.",
            "To use this town online as-is, insert the original memory card.",
            new[]{"Keep playing offline","Delete online town and upload this save"},"A: select   B: back");
        int choice=Ui.Choose();
        if(choice<0)return false;
        if(choice==0)
        {
            if(!HasPendingReturn)
            {
                town.OfflineCardContainerId=onlineCardContainer;
                SaveCardBinding();
                home.HostedCommerceLocked=false;
            }
            return false;
        }

        if(HasPendingReturn)
        {
            Message("Return still pending","Finish the online return on the original card before replacing this town.");
            return false;
        }
        Ui.Set("Replace online town?","The online copy will be deleted.",
            "This save will take its place and this memory card will become the linked card.",
            new[]{"Keep the online town","Delete and upload"},"A: select   B: back");
        if(Ui.Choose()!=1)return false;

        EnsureAccess();
        town.SetCardBinding(onlineCardContainer,town.TownLinkCode);
        town.OfflineCardContainerId=null;
        SaveCardBinding();
        long revision=check.Field("revision").Number;
        var uploaded=Await(api.Upload(home,revision==0?null:revision,onlineCardContainer,stopping.Token,replace:true),
            "Replace online town","Uploading and verifying this card’s save…",saving:true);
        string intent=Await(OnlineApi.NewId(stopping.Token),"Sync town","Recording the new card checkpoint…");
        Remember(OnlineTravelPhase.Ready,uploaded.Field("revision").Number,Fingerprint(),intent);
        return true;
    }

    void SaveCardBinding()=>Ui.Save(WriteCardBinding);

    void WriteCardBinding()
    {
        using var card=SaveCards.Mount();
        if(card.ReadContainerSerial()!=onlineCardContainer)throw new IOException("town-card-changed");
        var storage=new CardSaveStorage(card,new byte[0],new byte[0],SaveCards.Device,home);
        CardSaveStorage.SaveTravelCheckpoint(new SaveRepository(storage),home);
        if(home.Town.TownLinkCode.Length==0)throw new IOException("town-card-binding-not-saved");
    }
}
#endif
