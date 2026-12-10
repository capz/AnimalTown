#if ANIMALTOWN_ONLINE_PAIRING
using System;
using System.Threading;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Network;
using Dolphin.Security;
using Dolphin.Serialization.Json;
using ConsoleHttp = Dolphin.Network.Http;

// One bounded, anonymous health request at a time. The title keeps rendering
// while the SDK services adapter setup, entropy, DNS and HTTPS asynchronously.
internal sealed class OnlineServiceStatus : IDisposable
{
    private const long RetryDelay=30000000,CheckTimeout=60000000;
    private string selected="",checking="";
    private long nextCheck,deadline;
    private bool disposed,networkUsed,tlsReady,checkHealthy;
    private CancellationTokenSource? cancel;
    private ConsoleHttp.HttpClient? client;
    private Task? request;
    internal bool Reachable {get;private set;}

    internal void Select(string origin)
    {
        if(selected==origin)return;
        selected=origin;Reachable=false;nextCheck=0;
        cancel?.Cancel();client?.Dispose();
    }

    internal void Update(string origin,long now)
    {
        if(disposed)return;
        Select(origin);
        if(request!=null){
            if(now>=deadline){Reachable=false;cancel!.Cancel();client!.Dispose();}
            if(!request.IsCompleted)return;
            bool cancelled=cancel!.IsCancellationRequested;
            request.GetAwaiter().GetResult();
            bool healthy=checkHealthy&&!cancelled;
            request=null;client!.Dispose();client=null;cancel!.Dispose();cancel=null;
            if(checking==selected&&(!cancelled||now>=deadline)){
                Reachable=healthy&&now<deadline;
                nextCheck=now+RetryDelay;
                DebugOverlay.WriteLine("ANIMALTOWN TITLE SERVER "+OnlineServiceChannel.Label(selected)+" "+(Reachable?"reachable":"unreachable"));
            }
        }
        if(selected.Length==0||now<nextCheck)return;
        Reachable=false;checkHealthy=false;checking=selected;deadline=now+CheckTimeout;
        cancel=new CancellationTokenSource();
        client=new ConsoleHttp.HttpClient{MaximumResponseBytes=1024,MaximumStreamBytes=1024,MaximumRedirects=0};
        request=Check(client,checking,cancel.Token);
    }

    private async Task Check(ConsoleHttp.HttpClient http,string origin,CancellationToken token)
    {
        try{
            token.ThrowIfCancellationRequested();
            if(!NetworkRuntime.IsReady){
                networkUsed=true;
                await NetworkRuntime.StartAsync(new NetworkOptions{OperationTimeoutMilliseconds=8000},token);
            }
            token.ThrowIfCancellationRequested();
            if(!tlsReady){
                var roots=OnlinePairing.ReadBounded(ContentPaths.Asset("online-roots.pem"),16*1024);
                var entropy=await PlatformEntropy.GetBytesAsync(48,token);
                try{
                    token.ThrowIfCancellationRequested();
                    var calendar=new TownClock();calendar.Update(NativeCalendar.ReadClock());
                    long localUnixTime=(10957L+calendar.CivilDay)*86400+calendar.MinuteOfDay*60;
                    TlsConfiguration.InitializeFromLocalClock(roots,entropy,localUnixTime);
                    tlsReady=true;
                }finally{Array.Clear(entropy,0,entropy.Length);}
            }
            await OnlinePairing.ResolveOrigin(origin,token);
            token.ThrowIfCancellationRequested();
            using var message=new ConsoleHttp.HttpRequestMessage(ConsoleHttp.HttpMethod.Get,origin+"/health");
            using var response=await http.SendAsync(message,ConsoleHttp.HttpCompletionOption.ResponseContentRead,token);
            token.ThrowIfCancellationRequested();
            checkHealthy=(int)response.StatusCode==200&&Healthy(await response.Content.ReadAsStringAsync());
        }catch(Exception){checkHealthy=false;}
    }

    internal static bool Healthy(string json)
    {
        var reader=new JsonReader(json);
        if(!reader.Read()||reader.TokenType!=JsonTokenType.StartObject)return false;
        bool service=false,protocol=false;
        while(reader.Read()&&reader.TokenType!=JsonTokenType.EndObject){
            if(reader.TokenType!=JsonTokenType.PropertyName)return false;
            string field=reader.Value;
            if(!reader.Read())return false;
            if(field=="service"){
                if(service||reader.TokenType!=JsonTokenType.String||reader.Value!="AnimalTown.Server")return false;
                service=true;
            }else if(field=="protocol"){
                if(protocol||reader.TokenType!=JsonTokenType.Number||reader.GetInt32()!=1)return false;
                protocol=true;
            }else{
                // Future health metadata must not let nested fields stand in
                // for the service and protocol at the root of the response.
                int depth=reader.TokenType==JsonTokenType.StartObject||reader.TokenType==JsonTokenType.StartArray?1:0;
                while(depth>0&&reader.Read()){
                    if(reader.TokenType==JsonTokenType.StartObject||reader.TokenType==JsonTokenType.StartArray)depth++;
                    if(reader.TokenType==JsonTokenType.EndObject||reader.TokenType==JsonTokenType.EndArray)depth--;
                }
                if(depth!=0)return false;
            }
        }
        return service&&protocol&&reader.TokenType==JsonTokenType.EndObject&&!reader.Read();
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;Reachable=false;cancel?.Cancel();client?.Dispose();
        // Every continuation checks cancellation before changing global TLS.
        // DHCP cannot be stopped while native configuration is in progress;
        // the next online operation adopts its result, as pairing already does.
        if(tlsReady){TlsConfiguration.Reset();tlsReady=false;}
        if(networkUsed&&NetworkRuntime.IsReady)NetworkRuntime.Stop();
        cancel?.Dispose();
    }
}
#endif
