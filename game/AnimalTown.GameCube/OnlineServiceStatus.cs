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

// One bounded, anonymous request at a time. Rendering continues
// while the SDK services adapter setup, entropy, DNS and HTTPS asynchronously.
internal sealed class OnlineServiceStatus : IDisposable
{
    private const long RetryDelay=30000000,CheckTimeout=60000000,FeedInterval=300000000;
    // Carry only a fresh result between scenes. The title must release its
    // own HTTP client, TLS context and adapter before loading a town.
    private static string reachableOrigin="";
    private static long reachableUntil;
    private bool town;
    private bool CheckUpdates=>!town&&UpdaterLaunch.Available;
    internal bool WasReachable {get;private set;}
    private string selected="",checking="";
    private long nextHealth,nextFeed,deadline;
    private bool disposed,networkUsed,tlsReady,checkingFeed;
    private CancellationTokenSource? cancel;
    private ConsoleHttp.HttpClient? client;
    private Task<string?>? request;
    internal bool UpdateAvailable {get;private set;}
    internal bool Reachable {get;private set;}

    internal static OnlineServiceStatus ForTown(string origin,long now)
    {
        bool fresh=origin.Length!=0&&origin==reachableOrigin&&now<reachableUntil;
        return new OnlineServiceStatus{town=true,selected=origin,Reachable=fresh,WasReachable=fresh};
    }

    // Queue diagnostics behind any automatic probe. A network-only check
    // must not change the service icon or trigger a release lookup.
    private bool wantNetwork,checkingNetwork,wantCloud;
    internal string DiagnosticResult="";
    internal void Diagnose(bool network)
    {
        if(wantCloud||wantNetwork||checkingNetwork||DiagnosticResult.Length!=0)return;
        if(network)wantNetwork=true;
        else if(selected.Length==0)DiagnosticResult="No server selected.";
        else{wantCloud=true;nextHealth=0;}
    }

    internal void Update(long now)=>Update(selected,now);

    internal void Select(string origin)
    {
        if(selected==origin)return;
        selected=origin;WasReachable=Reachable=false;nextHealth=0;
        // Check the new channel promptly. A confirmed release still applies
        // to the same disc, regardless of which channel the player selects.
        cancel?.Cancel();client?.Dispose();
    }

    internal void Update(string origin,long now)
    {
        if(disposed)return;
        Select(origin);
        if(request!=null){
            bool expired=now>=deadline;
            if(expired){cancel!.Cancel();client!.Dispose();}
            if(!request.IsCompleted)return;
            bool cancelled=cancel!.IsCancellationRequested;
            string? latest=request.GetAwaiter().GetResult();
            request=null;client!.Dispose();client=null;cancel!.Dispose();cancel=null;
            if(checkingNetwork){
                checkingNetwork=false;
                DiagnosticResult=!expired&&latest!=null?"Network reachable.":"Network check failed.";
            }else if(checking==selected&&(!cancelled||expired))Complete(expired?null:latest,now);
        }
        // Prefer the cached server answer. An older or unreachable service
        // must never prevent an independent check of the public release.
        checkingNetwork=wantNetwork;wantNetwork=false;
        checkingFeed=!checkingNetwork&&(selected.Length==0||now<nextHealth);
        if(checkingFeed&&(!CheckUpdates||UpdateAvailable||now<nextFeed))return;
        checking=selected;deadline=now+CheckTimeout;
        cancel=new CancellationTokenSource();
        int limit=checkingFeed?OnlineUpdateFeed.MaximumBytes:1024;
        client=new ConsoleHttp.HttpClient{MaximumResponseBytes=limit,MaximumStreamBytes=limit,MaximumRedirects=checkingFeed?2:0};
        request=Check(client,checking,checkingFeed,cancel.Token);
    }

    private void Complete(string? latest,long now)
    {
        if(checkingFeed){
            nextFeed=now+(latest==null?RetryDelay:FeedInterval);
            DebugOverlay.WriteLine("ANIMALTOWN TITLE UPDATE FEED "+(latest??"unavailable"));
        }else{
            Reachable=latest!=null;
            nextHealth=now+RetryDelay;
            if(wantCloud){
                wantCloud=false;
                DiagnosticResult=Reachable?"Server reachable.":"Server unavailable.";
            }
            WasReachable|=Reachable;
            reachableOrigin=Reachable?selected:"";
            reachableUntil=nextHealth;
            DebugOverlay.WriteLine((town?"ANIMALTOWN TOWN SERVER ":"ANIMALTOWN TITLE SERVER ")+OnlineServiceChannel.Label(selected)+" "+(Reachable?"reachable":"unreachable"));
            // No adapter or TLS yet. Let the next health attempt retry setup.
            if(!tlsReady)nextFeed=nextHealth;
        }
        if(!UpdateAvailable&&CheckUpdates&&latest!=null&&OnlineUpdateFeed.Newer(BuildInfo.Version,latest)){
            UpdateAvailable=true;
            DebugOverlay.WriteLine("ANIMALTOWN TITLE UPDATE AVAILABLE "+latest);
        }
    }

    // A non-null health result means the service is reachable, even when it
    // provides no version. Feed failures never change the server indicator.
    private async Task<string?> Check(ConsoleHttp.HttpClient http,string origin,bool feed,CancellationToken token)
    {
        try{
            token.ThrowIfCancellationRequested();
            if(!NetworkRuntime.IsReady){
                networkUsed=true;
                await NetworkRuntime.StartAsync(new NetworkOptions{OperationTimeoutMilliseconds=8000},token);
            }
            token.ThrowIfCancellationRequested();
            if(checkingNetwork){
                // Probe an independent Internet endpoint without sending data.
                using var socket=new TcpClient();
                await socket.ConnectAsync("github.com",443,token);
                return "";
            }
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
            // Each SDK operation captures the timeout when it starts, including
            // DNS. Allow for both redirects and three TLS handshakes on GitHub.
            NetworkRuntime.Options.OperationTimeoutMilliseconds=feed?20000:8000;
            await OnlinePairing.ResolveOrigin(feed?OnlineUpdateFeed.Origin:origin,token);
            token.ThrowIfCancellationRequested();
            string url=feed?OnlineUpdateFeed.Url:origin+(CheckUpdates?"/health?updates=1":"/health");
            using var message=new ConsoleHttp.HttpRequestMessage(ConsoleHttp.HttpMethod.Get,url);
            if(feed)message.Headers.Add("User-Agent","AnimalTown-Title/1");
            using var response=await http.SendAsync(message,ConsoleHttp.HttpCompletionOption.ResponseContentRead,token);
            token.ThrowIfCancellationRequested();
            if((int)response.StatusCode!=200)return null;
            string json=await response.Content.ReadAsStringAsync();
            if(!feed)return Healthy(json,out string latest)?latest:null;
            string version=OnlineUpdateFeed.Read(json);
            return version.Length==0?null:version;
        }catch(Exception){return null;}
    }

    private static bool Healthy(string json,out string latest)
    {
        latest="";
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
            }else if(field=="latest"&&reader.TokenType==JsonTokenType.String){
                latest=reader.Value;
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
