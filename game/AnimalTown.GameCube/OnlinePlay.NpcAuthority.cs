#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using AnimalTown;

internal sealed partial class OnlinePlay
{
    const string NpcAuthorityPath="/v1/online/npc-authority";

    OnlineJson NpcAuthorityRequest(string method,string suffix)
    {
        return Request(method,NpcAuthorityPath+suffix,method=="POST"?"{}":null,"Sync town","Checking this card’s acknowledged save…",saving:method=="POST");
    }

    bool RecoverNpcAuthorityMarker(OnlineJson authority,bool allowHostedVisits)
    {
        string marker=home.Town.Jobs.HostedNpcAuthorityId;
        if(marker.Length==0)return false;
        var current=authority.Field("id");
        var exact=!current.Null&&current.Text==marker?authority:NpcAuthorityRequest("GET","/"+marker);
        if(exact.Field("id").Text!=marker)throw new IOException("card-lineage-changed");
        string status=exact.Field("status").Text;
        if(!allowHostedVisits&&(status=="active"||status=="prepared"))
        {
            var released=NpcAuthorityRequest("POST","/"+marker+"/recall");
            if(released.Field("id").Text!=marker||released.Field("status").Text!="released")
                throw new IOException("card-lineage-changed");
            status="released";
        }
        if(status=="released")
        {
            if(!SaveNpcAuthorityMarker(marker,false))throw new IOException("card-lineage-changed");
            return true;
        }
        if(status!="prepared"&&status!="active")throw new FormatException("Unknown resident travel state.");
        return false;
    }

    OnlineJson SynchronizeNpcAuthority(OnlineJson authority,OnlineJson head)
    {
        string marker=home.Town.Jobs.HostedNpcAuthorityId;
        if(marker.Length==0)
        {
            var ledger=home.Town.Jobs;
            if(ledger.OutboundVisit!=null||ledger.NpcMove.Pending)return head;
            // Reserve authority before writing the card. The server may only
            // activate from a later accepted raw checkpoint with that marker.
            authority=NpcAuthorityRequest("POST","/prepare");
            marker=authority.Field("id").Text;
            if(authority.Field("status").Text!="prepared"||!OnlineCardCredential.Identifier(marker))
                throw new IOException("card-lineage-changed");
            if(!SaveNpcAuthorityMarker(marker,true))return head;
            long parent=head.Field("revision").Number;
            var uploaded=Await(api.Upload(home,parent,onlineCardContainer,stopping.Token),"Sync town","Uploading and verifying this card’s offline progress…",saving:true);
            head=Request("GET","/v1/online/card",title:"Sync town",detail:"Verifying the acknowledged checkpoint…");
            if(head.Field("revision").Number!=uploaded.Field("revision").Number||!head.Field("residentReview").Null)
                throw new IOException("card-lineage-changed");
        }
        else if(authority.Field("id").Null||authority.Field("id").Text!=marker)
            authority=NpcAuthorityRequest("GET","/"+marker);

        if(authority.Field("status").Text=="prepared")
            authority=NpcAuthorityRequest("POST","/"+marker+"/activate");
        if(authority.Field("id").Text!=marker||authority.Field("status").Text!="active")
            throw new IOException("card-lineage-changed");
        return head;
    }

    bool SaveNpcAuthorityMarker(string id,bool stage)
    {
        bool saved=false;
        Ui.Save(()=>saved=WriteNpcAuthorityMarker(id,stage));
        return saved;
    }

    bool WriteNpcAuthorityMarker(string id,bool stage)
    {
        try
        {
            using var card=SaveCards.Mount();
            var storage=new CardSaveStorage(card,File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3")),
                File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3")),SaveCards.Device,home);
            var repository=new SaveRepository(storage);
            repository.VerifyRevision(home);
            var candidate=repository.Load(home)??throw new IOException("The home card could not be read.");
            if(candidate.Sequence!=home.Sequence||candidate.Town.Jobs.TownId!=home.Town.Jobs.TownId||
                candidate.ActiveProfile!=home.ActiveProfile)throw new IOException("card-lineage-changed");
            if(stage?!candidate.Town.Jobs.StageHostedNpcAuthority(id):!candidate.Town.Jobs.ClearHostedNpcAuthority(id))
                return false;
            repository.Save(candidate);
            using var readback=repository.OpenCheckpointExport(candidate);
            home=candidate;home.HostedCommerceLocked=true;session.RestoreOnlineHome(home);
            return true;
        }
        catch(Exception)
        {
            // A write can finish before the error reaches the caller. Reload
            // the selected card at the title before accessing local travel.
            toTitle=true;
            throw;
        }
    }
}
#endif
