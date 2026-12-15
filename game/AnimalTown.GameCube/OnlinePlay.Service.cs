#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using AnimalTown.Online;
using Dolphin.Diagnostics;
using Dolphin.Timing;

internal sealed partial class OnlinePlay
{
    bool HasPendingReturn=>journal!=null&&journal.Record.Phase!=OnlineTravelPhase.Ready;

    bool ConnectService(out bool open)
    {
        open=false;
        while(true)
        {
            string origin="";
            try
            {
                origin=OnlinePairing.ReadOrigin();
                if(auditRequired&&journal!=null&&journal.Record.Origin!=origin)
                    throw new IOException("original-service-required");
                if(HasPendingReturn&&journal!.Record.Origin!=origin)
                {
                    Ui.Set("Recover online progress","The service address changed.","Relink the same account. The hosted service must prove it holds this town’s pending return.",
                        new[]{"Link this service","Choose another address"},"A: choose   B: return to title");
                    int choice=Ui.Choose();
                    if(choice<0){toTitle=true;return false;}
                    if(choice==1){ChangeService(origin);continue;}
                }
                if(session.OnlineCredentials?.Origin!=origin)session.OnlineCredentials=null;
                if(session.OnlineCredentials==null||session.OnlineCredentials.AccessExpiresAt<Clock.Timestamp+30000000)
                {
                    ReleaseUi();
                    bool unavailable=OnlinePairing.Run(session);
                    if(session.OnlineCredentials==null)
                    {
                        if(!unavailable&&!auditRequired)return false;
                        throw new IOException("service-connection-unavailable");
                    }
                }
                api=new OnlineApi(session.OnlineCredentials);
                Await(api.Initialize(stopping.Token),"Online","Checking the adapter and secure connection…");
                VerifyReplacementService();
                open=ServiceGateOpen();
                return true;
            }
            catch(OperationCanceledException error)
            {
                if(!auditRequired)return false;
                DropService();RetryAudit(error);
            }
            catch(Exception error)
            {
                if(!IsServiceFailure(error))throw;
                DebugOverlay.WriteLine("ANIMALTOWN ONLINE SERVICE FAILED "+FailureKind(error));
                DropService();
                if(auditRequired){RetryAudit(error);continue;}
                if(!RecoverService(origin))return false;
            }
        }
    }

    bool ReadServiceGate(out bool open)
    {
        open=false;
        try{open=ServiceGateOpen();return true;}
        catch(OperationCanceledException){return false;}
        catch(Exception error)
        {
            if(!IsServiceFailure(error))throw;
            string origin=api?.Origin??"";
            DropService();
            return RecoverService(origin)&&ConnectService(out open);
        }
    }

    bool ServiceGateOpen()=>Request("GET","/v1/online/gate",title:"Online",detail:"Checking your gate…").Field("open").Flag;

    static bool IsServiceFailure(Exception error)=>error is IOException||error is TimeoutException||error is FormatException||error is Dolphin.Network.SocketException;

    bool RecoverService(string origin)
    {
        while(true)
        {
            string detail=HasPendingReturn?"The replacement service must verify your pending return.":"A replacement address requires linking again.";
            Ui.Set("Couldn’t reach the service","Keep your home card in "+SaveCards.Slot,"The saved address is unavailable.\n"+detail,
                new[]{"Retry connection","Change service","Return to title"},"A: choose   B: back",unreachable:true);
            int choice=Ui.Choose();
            if(choice<0||choice==2){toTitle=true;return false;}
            if(choice==0)return true;
            if(ChangeService(origin))return true;
        }
    }

    bool ChangeService(string origin)
    {
        string? address=Ui.EditService(origin);
        if(address==null)return false;
        Ui.Save(()=>OnlineServiceOrigin.Save(address));
        session.OnlineCredentials=null;
        return true;
    }

    void DropService(){ReleaseUi();api?.Dispose();api=null!;}

    void VerifyReplacementService()
    {
        if(!HasPendingReturn||journal!.Record.Origin==api.Origin)return;
        var previous=journal.Record;
        var recovery=Request("GET","/v1/online/reservations/"+previous.Reservation,title:"Recover online progress",detail:"Verifying the existing reservation on this service…");
        bool publishing=previous.Phase>=OnlineTravelPhase.Publishing;
        if(api.Account!=previous.Account||session.OnlineCredentials!.Town!=previous.Town||recovery.Field("profile").Int32!=previous.Profile||
            recovery.Field("parentRevision").Number!=(publishing?previous.Revision-1:previous.Revision)||
            (publishing?recovery.Field("revision").Number!=previous.Revision||recovery.Field("sha256").Text!=previous.Fingerprint:recovery.Field("parentFingerprint").Text!=previous.Fingerprint))
            throw new IOException("original-service-required");
        Ui.Save(()=>journal=OnlineTravelCard.Rebind(home,journal,api.Origin));
    }
}
#endif
