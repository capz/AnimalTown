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
    private bool newer;
    internal bool UpdateAvailable {get;private set;}
    internal bool Reachable {get;private set;}

    internal void Select(string origin)
    {
        if(selected==origin)return;
        selected=origin;Reachable=UpdateAvailable=false;nextCheck=0;
        cancel?.Cancel();client?.Dispose();
    }

    internal void Update(string origin,long now)
    {
        if(disposed)return;
        Select(origin);
        if(request!=null){
            if(now>=deadline){Reachable=UpdateAvailable=false;cancel!.Cancel();client!.Dispose();}
            if(!request.IsCompleted)return;
            bool cancelled=cancel!.IsCancellationRequested;
            request.GetAwaiter().GetResult();
            bool healthy=checkHealthy&&!cancelled;
            request=null;client!.Dispose();client=null;cancel!.Dispose();cancel=null;
            if(checking==selected&&(!cancelled||now>=deadline)){
                Reachable=healthy&&now<deadline;
                UpdateAvailable=Reachable&&newer;
                nextCheck=now+RetryDelay;
                DebugOverlay.WriteLine("ANIMALTOWN TITLE SERVER "+OnlineServiceChannel.Label(selected)+" "+(Reachable?"reachable":"unreachable"));
            }
        }
        if(selected.Length==0||now<nextCheck)return;
        newer=false;checkHealthy=false;checking=selected;deadline=now+CheckTimeout;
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
            using var message=new ConsoleHttp.HttpRequestMessage(ConsoleHttp.HttpMethod.Get,origin+(UpdaterLaunch.Available?"/health?updates=1":"/health"));
            using var response=await http.SendAsync(message,ConsoleHttp.HttpCompletionOption.ResponseContentRead,token);
            token.ThrowIfCancellationRequested();
            if((int)response.StatusCode==200){
                string json=await response.Content.ReadAsStringAsync();
                checkHealthy=Healthy(json);
                if(checkHealthy&&UpdaterLaunch.Available){
                    string latest=OnlineJson.Read(json).Optional("latest")?.Text??"";
                    newer=Newer(BuildInfo.Version,latest);
                }
            }
        }catch(Exception){checkHealthy=false;}
    }

    internal static bool Newer(string installed,string latest)
    {
        int suffix=installed.IndexOf('+');
        if(suffix>=0)installed=installed.Substring(0,suffix);
        int a=0,b=0,comparison=0;
        for(int i=0;i<3;i++){
            int local=Component(installed,ref a),remote=Component(latest,ref b);
            if(local<0||remote<0)return false;
            if(comparison==0)comparison=remote-local;
            if(i<2&&(a>=installed.Length||installed[a++]!='.'||b>=latest.Length||latest[b++]!='.'))return false;
        }
        return a==installed.Length&&b==latest.Length&&comparison>0;
    }
    private static int Component(string text,ref int offset)
    {
        int value=0,start=offset;
        while(offset<text.Length&&text[offset]>='0'&&text[offset]<='9'){
            int digit=text[offset++]-'0';
            if(value>(int.MaxValue-digit)/10)return -1;
            value=value*10+digit;
        }
        return offset==start?-1:value;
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
