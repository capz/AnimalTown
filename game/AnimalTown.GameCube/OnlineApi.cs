#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Network;
using Dolphin.Diagnostics;
using Dolphin.Security;
using Dolphin.Timing;
using Http=Dolphin.Network.Http;

internal sealed class OnlineApi:IDisposable
{
    internal const string ExpiredAuthorization="Online device authorization expired.";
    readonly OnlineDeviceLink? link;
    readonly string origin;
    internal string RestoreSecret="";
    readonly Http.HttpClient client=new Http.HttpClient{MaximumResponseBytes=16384,MaximumStreamBytes=16384,MaximumRedirects=0};
    internal string Account=>link!.AccountId;
    internal string Origin=>origin;
    internal OnlineApi(OnlineDeviceLink link){this.link=link;origin=link.Origin;}
    internal OnlineApi(string restoreOrigin){origin=restoreOrigin;}
    internal async Task Initialize(CancellationToken cancellation)
    {
        if(OnlinePairing.ReadOrigin()!=origin)throw new IOException("The service address changed. Finish recovery using the original service.");
        if(!NetworkRuntime.IsReady)await NetworkRuntime.StartAsync(new NetworkOptions{OperationTimeoutMilliseconds=20000},cancellation);
        byte[] roots=OnlinePairing.ReadBounded(ContentPaths.Asset("online-roots.pem"),16384);
        var clock=new TownClock();clock.Update(NativeCalendar.ReadClock());
        long unix=(10957L+clock.CivilDay)*86400+clock.MinuteOfDay*60;
        byte[] entropy=await PlatformEntropy.GetBytesAsync(48,cancellation);
        try{cancellation.ThrowIfCancellationRequested();TlsConfiguration.InitializeFromLocalClock(roots,entropy,unix);}
        finally{Array.Clear(entropy,0,entropy.Length);Array.Clear(roots,0,roots.Length);}
        await OnlinePairing.ResolveOrigin(origin,cancellation);
    }
    internal async Task<OnlineJson> Json(string method,string path,string? body,CancellationToken cancellation)
    {
        byte[]? bytes=body==null?null:new Dolphin.Text.UTF8Encoding(false,true).GetBytes(body);
        try{return OnlineJson.Read(new Dolphin.Text.UTF8Encoding(false,true).GetString(await Send(method,path,bytes,body==null?null:"application/json",cancellation)));}
        finally{if(bytes!=null)Array.Clear(bytes,0,bytes.Length);}
    }
    internal async Task<byte[]> Send(string method,string path,byte[]? bytes,string? type,CancellationToken cancellation)
    {
        if(path.Length==0||path[0]!='/'||path.IndexOf('\r')>=0||path.IndexOf('\n')>=0)throw new FormatException("Invalid online request path.");
        var retry=new OnlineHttpRetry();
        while(true)
        {
            int wait;
            using(var response=await SendOnce(method,path,bytes,type,cancellation))
            {
                if(!retry.TryWait((int)response.StatusCode,response.Headers.Get("retry-after"),out wait))
                {
                    if(!response.IsSuccessStatusCode)
                    {
                        string reason="Online service unavailable. Your card and progress are safe.";
                        try{reason=OnlineJson.Read(await response.Content.ReadAsStringAsync()).Field("error").Text;}catch(FormatException){}
                        if((int)response.StatusCode==401&&reason=="device-authorization-expired")
                            reason=ExpiredAuthorization;
                        throw new IOException(reason);
                    }
                    return await response.Content.ReadAsByteArrayAsync();
                }
            }
            // Release the response before waiting; keep the operation ID and
            // page bytes unchanged. The outer flow continues drawing/cancels.
            await Task.Delay(wait,cancellation);
        }
    }
    async Task<Http.HttpResponseMessage> SendOnce(string method,string path,byte[]? bytes,string? type,CancellationToken cancellation)
    {
        using var request=new Http.HttpRequestMessage(new Http.HttpMethod(method),origin+path);
        if(link!=null)request.Headers.Add("authorization","Bearer "+link.AccessToken);
        else if(path.StartsWith("/v1/auth/restore/checkpoint?"))request.Headers.Add("authorization","Bearer "+RestoreSecret);
        if(bytes!=null){request.Content=new Http.ByteArrayContent(bytes);request.Content.Headers.Add("content-type",type!);}
        cancellation.ThrowIfCancellationRequested();using var deadline=new CancellationTokenSource();
        long started=Clock.Timestamp,expires=started+20000000;bool timedOut=false;
        DebugOverlay.WriteLine("ANIMALTOWN ONLINE HTTP BEGIN "+method);
        var sending=client.SendAsync(request,deadline.Token);
        while(!sending.IsCompleted)
        {
            if(cancellation.IsCancellationRequested||Clock.Timestamp>=expires){timedOut=!cancellation.IsCancellationRequested;deadline.Cancel();}
            await Task.Delay(1);
        }
        if(timedOut){try{using var late=sending.GetAwaiter().GetResult();}catch(OperationCanceledException){}throw new TimeoutException("The online request timed out.");}
        var response=await sending;
        DebugOverlay.WriteLine("ANIMALTOWN ONLINE HTTP "+(int)response.StatusCode+" elapsed ms "+((Clock.Timestamp-started)/1000));
        if(cancellation.IsCancellationRequested){response.Dispose();cancellation.ThrowIfCancellationRequested();}
        return response;
    }
    internal static string Quote(string text)
    {
        // Control requests use validated ASCII IDs, hashes and origins only.
        for(int i=0;i<text.Length;i++)if(text[i]<32||text[i]>126||text[i]=='"'||text[i]=='\\')throw new FormatException("Invalid online control value.");
        return "\""+text+"\"";
    }
    internal static async Task<string> NewId(CancellationToken cancellation)
    {
        byte[] bytes=await PlatformEntropy.GetBytesAsync(48,cancellation);
        try{bytes[7]=(byte)((bytes[7]&15)|64);bytes[8]=(byte)((bytes[8]&63)|128);return OnlineIdentifiers.Format(new OnlinePacketReader(bytes,0,16).Id());}
        finally{Array.Clear(bytes,0,bytes.Length);}
    }
    internal static string CardBinding(GameState home,ulong current,bool replace=false) =>
        "{\"currentContainer\":"+Quote(Town.FormatCardBindingId(current))+
        ",\"savedContainer\":"+Quote(Town.FormatCardBindingId(home.Town.CardContainerId))+
        ",\"linkCode\":"+Quote(home.Town.TownLinkCode)+",\"replace\":"+(replace?"true":"false")+"}";

    internal async Task<OnlineJson> Upload(GameState home,long? parent,ulong container,CancellationToken cancellation,bool replace=false)
    {
        string hash;int length;
        using(var card=SaveCards.Mount())
        {
            if(card.ReadContainerSerial()!=container)throw new IOException("town-card-changed");
            var storage=new CardSaveStorage(card,new byte[0],new byte[0],SaveCards.Device,initializeArchive:false);
            using var cursor=new SaveRepository(storage).OpenCheckpointExport(home);
            using var digest=new OnlineCheckpointHash();var buffer=new byte[16384];int count;
            while((count=cursor.Read(buffer,0,buffer.Length))!=0){digest.Append(buffer,0,count);await Task.Delay(1,cancellation);}
            hash=digest.Complete();length=cursor.Length;Array.Clear(buffer,0,buffer.Length);
        }
        string path="/v1/towns/"+Account+"/checkpoint-uploads";
        var offered=await Json("POST",path,"{\"length\":"+length+",\"sha256\":"+Quote(hash)+(parent.HasValue?",\"parentRevision\":"+parent.Value:"")+",\"card\":"+CardBinding(home,container,replace)+"}",cancellation);
        if(offered.Field("completed").Flag){FrameProfile.QualificationEvent(2,(uint)length,0);return offered;}
        string id=offered.Field("id").Text;int offset=offered.Field("offset").Int32;
        if(offset<0||offset>length)throw new FormatException("Invalid checkpoint resume offset.");
        DebugOverlay.WriteLine("ANIMALTOWN ONLINE UPLOAD offset "+offset+" length "+length);
        using(var card=SaveCards.Mount())
        {
            if(card.ReadContainerSerial()!=container)throw new IOException("town-card-changed");
            var storage=new CardSaveStorage(card,new byte[0],new byte[0],SaveCards.Device,initializeArchive:false);
            using var cursor=new SaveRepository(storage).OpenCheckpointExport(home);var buffer=new byte[16384];
            // The server's committed offset wins after interruption.
            while(cursor.Position<offset){int count=cursor.Read(buffer,0,Math.Min(buffer.Length,offset-cursor.Position));if(count==0)throw new IOException("Checkpoint resume ended early.");}
            while(cursor.Position<length)
            {
                int start=cursor.Position,target=Math.Min(16384,length-start),used=0;
                while(used<target){int count=cursor.Read(buffer,used,target-used);if(count==0)throw new IOException("Checkpoint ended early.");used+=count;}
                byte[] page=buffer;if(used!=page.Length){page=new byte[used];Array.Copy(buffer,page,used);}
                try{offered=OnlineJson.Read(new Dolphin.Text.UTF8Encoding(false,true).GetString(await Send("PUT",path+"/"+id+"/page?offset="+start,page,"application/octet-stream",cancellation)));}
                finally{if(!ReferenceEquals(page,buffer))Array.Clear(page,0,page.Length);}
                if(offered.Field("offset").Number!=cursor.Position)throw new IOException("Checkpoint resume offset changed. Retry synchronization.");
                DebugOverlay.WriteLine("ANIMALTOWN ONLINE UPLOAD offset "+cursor.Position+" length "+length);
                await Task.Delay(1,cancellation);
            }
            Array.Clear(buffer,0,buffer.Length);
        }
        if(!offered.Field("completed").Flag)throw new IOException("Checkpoint publication is incomplete.");
        FrameProfile.QualificationEvent(2,(uint)length,0);
        return offered;
    }
    internal async Task<GameState> ReviewScene(string lease,CancellationToken cancellation)
    {
        string path="/v1/review/"+lease+"/scene";
        var info=await Json("POST",path,"{}",cancellation);int length=info.Field("length").Int32;string expected=info.Field("sha256").Text;
        if(length<1||length>OnlineTownProjection.MaximumBytes)throw new FormatException("Invalid review scene size.");
        var bytes=new byte[length];using var digest=new OnlineCheckpointHash();
        try
        {
            int offset=0;
            while(offset<length)
            {
                var page=await Send("GET",path+"?sha256="+expected+"&offset="+offset+"&count=16384",null,null,cancellation);
                try
                {
                    if(page.Length<1||page.Length>length-offset)throw new FormatException("Invalid review scene page.");
                    Array.Copy(page,0,bytes,offset,page.Length);digest.Append(page,0,page.Length);offset+=page.Length;
                }
                finally{Array.Clear(page,0,page.Length);}
            }
            if(digest.Complete()!=expected)throw new FormatException("Review scene fingerprint changed.");
            return OnlineTownProjection.Read(bytes,length);
        }
        finally{Array.Clear(bytes,0,bytes.Length);}
    }
    internal Task<OnlineCheckpointDownload> Download(string reservation,OnlineJson publication,CancellationToken cancellation)
        =>DownloadCheckpoint("/v1/online/reservations/"+reservation+"/checkpoint",publication,cancellation);

    internal Task<OnlineCheckpointDownload> DownloadAudit(OnlineJson publication,CancellationToken cancellation)
        =>DownloadCheckpoint("/v1/online/audit/"+publication.Field("id").Text+"/checkpoint",publication,cancellation);

    internal async Task<OnlineCheckpointDownload> DownloadCheckpoint(string path,OnlineJson publication,CancellationToken cancellation)
    {
        var download=new OnlineCheckpointDownload(publication.Field("length").Int32,publication.Field("sha256").Text);
        try
        {
            while(download.Position<publication.Field("length").Number)
            {
                byte[] page=await Send("GET",path+"?offset="+download.Position+"&count=16384",null,null,cancellation);
                try{if(page.Length==0)throw new IOException("Return checkpoint ended early.");download.Append(page,0,page.Length);DebugOverlay.WriteLine("ANIMALTOWN ONLINE DOWNLOAD offset "+download.Position+" length "+publication.Field("length").Number);}
                finally{Array.Clear(page,0,page.Length);}
                await Task.Delay(1,cancellation);
            }
            download.Verify();FrameProfile.QualificationEvent(3,(uint)download.Position,(uint)download.Stage);return download;
        }
        catch(Exception error)
        {
            try{DebugOverlay.WriteLine("ANIMALTOWN ONLINE DOWNLOAD FAILED stage "+(int)download.Stage+" reason "+OnlineReturnFailure.InvariantReason(error));}
            catch(Exception){} // Evidence must not replace the original failure.
            download.Dispose();throw;
        }
    }
    public void Dispose(){client.Dispose();TlsConfiguration.Reset();if(NetworkRuntime.IsReady)NetworkRuntime.Stop();}
}
#endif
