#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Timing;

internal sealed class CloudRestore
{
    const string Path="/v1/auth/restore/";
    readonly OnlineMenuUi ui;
    readonly CancellationTokenSource stop;
    CloudRestore(OnlineMenuUi ui,CancellationTokenSource stop){this.ui=ui;this.stop=stop;}

    internal static void Run()
    {
        LoadingScreen.Finish();
        using var ui=new OnlineMenuUi(null);
        using var stop=new CancellationTokenSource();
        var restore=new CloudRestore(ui,stop);
        try{restore.Restore();}
        catch(OperationCanceledException){}
        catch(Exception error)
        {
            string detail=error.Message=="restore-pending"?"Finish pending visits or town reviews before restoring.":
                error.Message=="link-expired"?"The code expired. Request a new code.":
                error.Message=="card-lineage-changed"?"The online save changed. Try again.":
                "Check your connection, linked account and memory card. Keep any saved town on the card.";
            ui.Set("Restore interrupted",SaveCards.Slot,detail,new[]{"Return to title"},"A: continue");ui.Choose();
        }
    }

    void Wait(Task task,bool cancel=true)
    {
        while(!task.IsCompleted)
            if(ui.Present().B.WasPressed&&cancel)stop.Cancel();
        task.GetAwaiter().GetResult();
    }

    OnlineJson Post(OnlineApi api,string route,string body,bool cancel=true)
    {
        var request=api.Json("POST",Path+route,body,stop.Token);
        Wait(request,cancel);return request.GetAwaiter().GetResult();
    }

    static bool Empty(SaveCardInfo info)
    {
        if(!info.CanSave||info.HasLooseTown)return false;
        try{
            using var card=Dolphin.Storage.MemoryCard.Mount((Dolphin.Storage.StorageDevice)info.Device,new Dolphin.Storage.MemoryCardIdentity("AMTE","01"));
            return EmptyMounted(card,info.Device);
        }catch(Exception){return false;}
    }

    static bool EmptyMounted(Dolphin.Storage.MemoryCard card,int device)
    {
        foreach(var file in card.GetEntries())
            if(TownDataDeletion.IsOnlineFile(file.Name)||file.Name==TownDataDeletion.AuditMarker||
                VillagerCardFiles.IsFile(file.Name)||SplitSaveCodec.IsFile(file.Name)||file.Name==TownDataDeletion.Marker)return false;
        var archive=new CardArchive(card,new byte[0],new byte[0],device,initializeArchive:false,directoryOnly:true);
        foreach(string name in archive.SharedNames())
            if(SplitSaveCodec.IsFile(name)||name==TownDataDeletion.Marker)return false;
        return true;
    }

    void Restore()
    {
        var a=SaveCards.Inspect(4);var b=SaveCards.Inspect(5);
        bool slotA=Empty(a),slotB=Empty(b);
        if(!slotA&&!slotB){
            ui.Set("Restore save","No available memory card","Insert a writable card without a town and try again.",new[]{"Return to title"});
            ui.Choose();return;
        }
        ui.Set("Restore save","Choose a memory card","Restore the last synced town. The old card will stop syncing. Your settings stay on this console.",
            slotA&&slotB?new[]{"Slot A","Slot B"}:new[]{slotA?"Slot A":"Slot B"},"A: continue   B: cancel");
        int choice=ui.Choose();
        if(choice<0||!SaveCards.Select(slotA&&choice==0?a:b))return;
        ulong serial;
        using(var card=SaveCards.Mount())serial=card.ReadContainerSerial();
        string origin=OnlinePairing.ReadOrigin();
        using var api=new OnlineApi(origin);
        ui.Set("Restore save",SaveCards.Slot,"Connecting to AnimalTown…",null,"B: cancel");
        Wait(api.Initialize(stop.Token));
        var start=Post(api,"start","{\"container\":"+OnlineApi.Quote(Town.FormatCardBindingId(serial))+"}");
        api.RestoreSecret=start.Field("secret").Text;
        string body="{\"secret\":"+OnlineApi.Quote(api.RestoreSecret);
        string code=start.Field("code").Text;
        ui.Set("Restore save","Link code  "+code.Substring(0,4)+" "+code.Substring(4),
            "Open "+origin+"/link and enter this code. Sign in with the account linked to your town. The code expires in five minutes.",null,"B: cancel");
        OnlineJson info;
        do{
            Wait(Task.Delay(start.Field("interval").Int32*1000,stop.Token));
            info=Post(api,"poll",body+"}");
        }while(info.Field("status").Text=="pending");
        ui.Set("Restore save",SaveCards.Slot,"Downloading the last synced save…",null,"B: cancel");
        var transfer=api.DownloadCheckpoint(Path+"checkpoint",info,stop.Token);
        Wait(transfer);
        string town=info.Field("town").Text,sha=info.Field("sha256").Text;
        long revision=info.Field("revision").Number;
        GameState state;
        using(var download=transfer.GetAwaiter().GetResult())state=download.DecodeRestore(serial,town);
        ui.Set("Restore "+state.Town.Name+"?",SaveCards.Slot,"Only this card will be able to sync the restored town.",
            new[]{"Cancel","Restore save"},"A: select   B: cancel");
        if(ui.Choose()!=1)return;
        ui.Set("Restore save","Keep the card inserted.","Writing and verifying your town…",null,"");
        ui.Save(()=>WriteTown(state,serial));
        var verify=OnlineAuditCard.FingerprintAsync(state,serial);
        Wait(verify,false);
        if(verify.GetAwaiter().GetResult()!=sha)throw new IOException("restore-readback");
        ui.Set("Restore save","Keep the card inserted.","Transferring sync to this card…",null,"");
        var intent=OnlineApi.NewId(stop.Token);Wait(intent,false);
        OnlineAuditCard.EnsureSelected(serial);
        var grant=Post(api,"finish",body+",\"sha256\":"+OnlineApi.Quote(sha)+",\"revision\":"+revision+"}",false);
        if(grant.Field("town").Text!=town)throw new IOException("restore-town-changed");
        string account=grant.Field("id").Text;
        var credential=new OnlineCardCredential(origin,town,account,grant.Field("deviceId").Text,
            grant.Field("refreshToken").Text,grant.Field("generation").Int32);
        var ready=new OnlineTravelRecord(origin,town,account,intent.GetAwaiter().GetResult(),revision,state.ActiveProfile,OnlineTravelPhase.Ready,sha);
        ui.Save(()=>{
            OnlineAuditCard.EnsureSelected(serial);
            OnlineTravelCard.Save(state,null,ready);
            OnlineCredentialCard.Save(state,null,credential);
        });
        TownDataStorage.Status="Town restored to "+SaveCards.Slot+".";
    }

    static void WriteTown(GameState state,ulong serial)
    {
        using var card=SaveCards.Mount();
        if(card.ReadContainerSerial()!=serial||!EmptyMounted(card,SaveCards.Device))throw new IOException("restore-card-changed");
        var storage=new CardSaveStorage(card,File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3")),
            File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3")),SaveCards.Device);
        var repository=new SaveRepository(storage);
        // The first local publication increments the sequence once.
        state.Sequence--;
        repository.Save(state);
        repository.VerifyRevision(state);
    }
}
#endif
