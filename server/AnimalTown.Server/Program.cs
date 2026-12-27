using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using AnimalTown;
using Npgsql;

var builder=WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k=>k.Limits.MaxRequestBodySize=128*1024);
static FixedWindowRateLimiterOptions MinuteLimit(int requests) => new()
{
    PermitLimit=requests,Window=TimeSpan.FromMinutes(1),QueueLimit=0
};
static string ConnectionAddress(HttpContext context) => context.Connection.RemoteIpAddress?.ToString()??"unknown";
using var linkApprovals=PartitionedRateLimiter.Create<Guid,Guid>(player=>RateLimitPartition.GetFixedWindowLimiter(player,_=>MinuteLimit(8)));
builder.Services.AddRateLimiter(o=>
{
    o.RejectionStatusCode=429;
    o.OnRejected=(context,_)=>
    {
        if(context.Lease.TryGetMetadata(MetadataName.RetryAfter,out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter=Math.Max(1,(int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ValueTask.CompletedTask;
    };
    o.GlobalLimiter=PartitionedRateLimiter.Create<HttpContext,string>(c=>RateLimitPartition.GetFixedWindowLimiter(ConnectionAddress(c),_=>MinuteLimit(90)));
    o.AddPolicy("device-link-start",c=>RateLimitPartition.GetFixedWindowLimiter(ConnectionAddress(c),_=>MinuteLimit(12)));
    o.AddPolicy("device-link-approve",c=>RateLimitPartition.GetFixedWindowLimiter(ConnectionAddress(c),_=>MinuteLimit(20)));
    o.AddPolicy("device-renew",c=>RateLimitPartition.GetFixedWindowLimiter(ConnectionAddress(c),_=>MinuteLimit(20)));
    o.AddPolicy("friend-code-lookup",c=>RateLimitPartition.GetFixedWindowLimiter(ConnectionAddress(c),_=>MinuteLimit(12)));
});
await using var data=NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("Game")??throw new InvalidOperationException("Set ConnectionStrings__Game"));
var onlinePlay = builder.Configuration.GetValue<bool>("OnlineGameplay:EnablePlay");
var db=new GameDatabase(data)
{
    HostedNpcVisitsEnabled=onlinePlay&&builder.Configuration.GetValue<bool>("OnlineGameplay:EnableNpcVisits"),
    HostedNpcUtcOffsetMinutes=Math.Clamp(builder.Configuration.GetValue<int>("OnlineGameplay:NpcVisitUtcOffsetMinutes"),-840,840)
};
await db.Initialize();
builder.Services.AddSingleton(db);
builder.Services.AddHostedService<TownRetention>();
builder.Services.AddSingleton<LiveTownTransport>();
builder.Services.AddHostedService(service=>service.GetRequiredService<LiveTownTransport>());
if(onlinePlay)builder.Services.AddHostedService<HostedSimulation>();
var app=builder.Build();
var gameplay=app.Services.GetRequiredService<LiveTownTransport>();db.LiveTransport=gameplay;
app.MapOnlineSettlement(db);
app.UseRateLimiter();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10), KeepAliveTimeout = TimeSpan.FromSeconds(15) });
app.Use(async(context,next)=>
{
    try
    {
        if(context.Request.Path.StartsWithSegments("/v1/auth")||context.Request.Path.StartsWithSegments("/v1/account/devices"))
            context.Response.Headers.CacheControl="no-store";
        var access=context.GetEndpoint()?.Metadata.GetMetadata<ApiAccess>()??ApiAccess.AccountOnly;
        if(context.Request.Path.StartsWithSegments("/v1")&&(access.Account||access.Device))
        {
            var header=context.Request.Headers.Authorization;
            if(header.Count!=1||header[0] is not string bearer||!bearer.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase)||bearer.Length>74)
                throw new GameError(401,"authentication-required");
            string credential=bearer[7..];
            if(access.Device&&credential.StartsWith("d2_",StringComparison.Ordinal))
            {
                var device=await db.AuthenticateDevice(credential)??throw new GameError(401,"device-authorization-expired");
                context.Items["device"]=device;
                context.Items["player"]=device.Player;
            }
            else if(access.Account&&credential.Length==64&&credential.All(char.IsAsciiHexDigit))
            {
                context.Items["player"]=await db.Authenticate(credential)??throw new GameError(401,"authentication-required");
            }
            else throw new GameError(401,"authentication-required");
        }
        await next();
    }
    catch(GameError e){context.Response.StatusCode=e.Status;await context.Response.WriteAsJsonAsync(new{error=e.Message});}
    catch(PostgresException e) when(e.SqlState=="23505"){context.Response.StatusCode=409;await context.Response.WriteAsJsonAsync(new{error="conflict"});}
});
Guid Me(HttpContext c)=>(Guid)c.Items["player"]!;
app.MapGet("/v1/gameplay", (HttpContext c) => gameplay.AcceptWebSocket(c)).WithMetadata(ApiAccess.Public);
var stableRelease=new StableRelease();
app.MapGet("/health",async (int? updates)=>Results.Json(new{
    service="AnimalTown.Server",protocol=1,catalog=Catalog.Version,
    latest=updates==1?await stableRelease.Latest():""
}));
app.MapOnlineControl(db);
app.MapHostedNpcVisits(db);
app.MapTravelPostcards(db);
app.MapPost("/v1/gameplay/tickets", (HttpContext c,LiveTicketRequest request) =>
    gameplay.Issue((DevicePrincipal)c.Items["device"]!,request)).WithMetadata(ApiAccess.DeviceOnly);
app.MapPost("/v1/online/gate/open", (Delegate)((HttpContext c) =>
    db.OpenGate(Me(c),(DevicePrincipal)c.Items["device"]!))).WithMetadata(ApiAccess.DeviceOnly);
app.MapDelete("/v1/online/gate", (Delegate)((HttpContext c) =>
    db.CloseGate(Me(c),(DevicePrincipal)c.Items["device"]!))).WithMetadata(ApiAccess.DeviceOnly);
app.MapPost("/v1/online/visits", (HttpContext c,VisitRequest request) =>
    db.Visit(Me(c),request.Host,(DevicePrincipal)c.Items["device"]!)).WithMetadata(ApiAccess.DeviceOnly);
app.MapPost("/v1/online/visits/{id:guid}/end", (HttpContext c,Guid id) =>
    db.EndVisit(Me(c),id,(DevicePrincipal)c.Items["device"]!)).WithMetadata(ApiAccess.DeviceOnly);
app.MapPost("/v1/auth/register",async(Credentials c)=>await db.Register(c)).WithMetadata(ApiAccess.Public);
app.MapPost("/v1/auth/token",async(Credentials c)=>await db.Login(c)).WithMetadata(ApiAccess.Public);
if(onlinePlay)
{
    app.MapPost("/v1/auth/restore/start",(RestoreStart request)=>db.StartDeviceLink(new DeviceLinkStart(""),request.Container))
        .WithMetadata(ApiAccess.Public).RequireRateLimiting("device-link-start");
    app.MapPost("/v1/auth/restore/poll",(DeviceLinkPoll request)=>db.PrepareRestore(request)).WithMetadata(ApiAccess.Public);
    app.MapGet("/v1/auth/restore/checkpoint",async (HttpContext context,int offset,int count)=>
        Results.Bytes(await db.RestorePage(context.Request.Headers.Authorization.ToString(),offset,count),"application/octet-stream"))
        .WithMetadata(ApiAccess.Public);
    app.MapPost("/v1/auth/restore/finish",(RestoreReceipt receipt)=>db.PollDeviceLink(new DeviceLinkPoll(receipt.Secret),receipt))
        .WithMetadata(ApiAccess.Public);
}
app.MapPost("/v1/auth/link/start",(DeviceLinkStart request)=>db.StartDeviceLink(request))
    .WithMetadata(ApiAccess.Public).RequireRateLimiting("device-link-start");
app.MapPost("/v1/auth/link/poll",(DeviceLinkPoll request)=>db.PollDeviceLink(request)).WithMetadata(ApiAccess.Public);
app.MapPost("/v1/auth/device/renew",(DeviceRenewRequest request)=>db.RenewDevice(request))
    .WithMetadata(ApiAccess.Public).RequireRateLimiting("device-renew");
app.MapPost("/v1/account/link",async(HttpContext c,DeviceLinkApproval request)=>
{
    using var attempt=linkApprovals.AttemptAcquire(Me(c));
    if(!attempt.IsAcquired)throw new GameError(429,"too-many-link-approvals");
    return await db.ApproveDeviceLink(Me(c),request);
}).RequireRateLimiting("device-link-approve");
app.MapGet("/v1/account/devices",(Delegate)(async(HttpContext c)=>await db.Devices(Me(c))));
app.MapDelete("/v1/account/devices/{device:guid}",async(HttpContext c,Guid device)=>await db.RevokeDevice(Me(c),device));
foreach(string page in new[]{"/link","/restore"})
app.MapGet(page,(HttpContext c)=>
{
    c.Response.Headers.CacheControl="no-store";
    c.Response.Headers.ContentSecurityPolicy="default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; form-action 'none'; base-uri 'none'; frame-ancestors 'none'";
    return Results.Content(DeviceLinkPage.Html,"text/html; charset=utf-8");
});
app.MapGet("/link.css",()=>Results.Content(DeviceLinkPage.Style,"text/css; charset=utf-8"));
app.MapGet("/link.js",()=>Results.Content(DeviceLinkPage.Script,"text/javascript; charset=utf-8"));
app.MapGet("/v1/me",(Delegate)(async(HttpContext c)=>await db.Profile(Me(c)))).WithMetadata(ApiAccess.AccountOrDevice);
app.MapGet("/v1/inventory",(Delegate)(async(HttpContext c)=>await db.Profile(Me(c))));
app.MapPost("/v1/inventory/ops",async(HttpContext c,InventoryOp op)=>await db.Apply(Me(c),op));
app.MapGet("/v1/towns/{host:guid}/shop",async(HttpContext c,Guid host)=>await db.Shop(Me(c),host));
app.MapPost("/v1/towns/{host:guid}/shop/ops",async(HttpContext c,Guid host,TownShopOp op)=>await db.ShopOperation(Me(c),host,op));
app.MapGet("/v1/towns/{host:guid}/items",async(HttpContext c,Guid host)=>await db.TownItems(Me(c),host));
app.MapGet("/v1/towns/{host:guid}/lost-found",async(HttpContext c,Guid host)=>await db.LostFound(Me(c),host));
app.MapPost("/v1/towns/{host:guid}/items/ops",async(HttpContext c,Guid host,TownItemOp op)=>await db.TownItemOperation(Me(c),host,op));
app.MapGet("/v1/towns/{id:guid}",async(HttpContext c,Guid id)=>
{
    if(Me(c)!=id)throw new GameError(403,"owner-only");var state=await db.State(id);c.Response.Headers.ETag="\""+state.Revision+"\"";return Results.Bytes(SaveCodec.Encode(state.State),"application/octet-stream");
});
app.MapCheckpointTransfers(db);
app.MapPost("/v1/towns/{id:guid}/initial-save",async(HttpContext c,Guid id)=>
{
    if(Me(c)!=id)throw new GameError(403,"owner-only");
    return await db.ImportInitialTown(id,c.Request);
});
app.MapPut("/v1/towns/{id:guid}",(HttpContext c,Guid id)=>
{
    if(Me(c)!=id)throw new GameError(403,"owner-only");
    // Subsequent checkpoints need reconciliation against permanent online transactions.
    throw new GameError(409,"offline-import-not-yet-supported");
});
app.MapGet("/v1/friends",(Delegate)(async(HttpContext c)=>await db.FriendList(Me(c)))).WithMetadata(ApiAccess.AccountOrDevice);
app.MapPost("/v1/friends/{id:guid}",async(HttpContext c,Guid id)=>await db.Friend(Me(c),id,true));
app.MapDelete("/v1/friends/{id:guid}",async(HttpContext c,Guid id)=>await db.Friend(Me(c),id,false));
app.MapPost("/v1/blocks/{id:guid}",async(HttpContext c,Guid id)=>await db.Block(Me(c),id,true));
app.MapDelete("/v1/blocks/{id:guid}",async(HttpContext c,Guid id)=>await db.Block(Me(c),id,false));
app.MapPost("/v1/gate",(Delegate)(async(HttpContext c)=>await db.OpenGate(Me(c))));
app.MapDelete("/v1/gate",(Delegate)(async(HttpContext c)=>await db.CloseGate(Me(c))));
app.MapPost("/v1/visits",async(HttpContext c,VisitRequest v)=>await db.Visit(Me(c),v.Host));
app.MapPost("/v1/visits/{id:guid}/heartbeat",async(HttpContext c,Guid id)=>await db.HeartbeatVisit(Me(c),id));
app.MapPost("/v1/visits/{id:guid}/end",async(HttpContext c,Guid id)=>await db.EndVisit(Me(c),id));
app.MapPost("/v1/shops/listings",async(HttpContext c,ListingRequest l)=>await db.List(Me(c),l));
app.MapPost("/v1/shops/listings/{id:guid}/purchase",async(HttpContext c,Guid id)=>await db.Purchase(Me(c),id));
app.MapDelete("/v1/shops/listings/{id:guid}",async(HttpContext c,Guid id)=>await db.CancelListing(Me(c),id));
app.MapGet("/v1/grants",(Delegate)(async(HttpContext c)=>await db.Grants(Me(c))));
app.MapPost("/v1/grants/{id:guid}/claim",async(HttpContext c,Guid id)=>await db.Claim(Me(c),id));
app.MapPost("/v1/reports",async(HttpContext c,ReportRequest r)=>await db.Report(Me(c),r));
app.MapPlacementReview(db);
app.Run();

record Credentials(string Name,string Password);
record InventoryOp(Guid Id,string Kind,int Amount=0,int Slot=0,int Item=0);
record TownShopOp(Guid Id,string Kind,string Source,int Slot,int Revision,int Pocket=0,int Price=0);
record VisitRequest(Guid Host);
record ListingRequest(Guid Id,int Slot,int Price);
record ReportRequest(Guid Reported,string[] Lines);
sealed class GameError(int status,string message):Exception(message){public int Status=>status;}

sealed partial class GameDatabase(NpgsqlDataSource source)
{
    public async Task Initialize()
    {
        await using var c=await source.OpenConnectionAsync();
        await using(var command=new NpgsqlCommand(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Schema.sql")),c))await command.ExecuteNonQueryAsync();
        await InitializeHostedIssuer(c);
        // One locked row/transaction at a time: restartable migration, bounded
        // memory, and no window where only some records exist.
        while(true){
            await using var t=await c.BeginTransactionAsync();Guid id;byte[] legacy;
            await using(var cmd=Cmd(c,t,"SELECT id,state FROM players WHERE state IS NOT NULL LIMIT 1 FOR UPDATE"))await using(var r=await cmd.ExecuteReaderAsync()){
                if(!await r.ReadAsync()){await r.DisposeAsync();await t.CommitAsync();break;}id=r.GetGuid(0);legacy=r.GetFieldValue<byte[]>(1);
            }
            await WriteParts(c,t,id,SaveCodec.Decode(legacy),false);await t.CommitAsync();
        }
    }
    static NpgsqlCommand Cmd(NpgsqlConnection c,NpgsqlTransaction? t,string sql,params object[] values)
    {var cmd=new NpgsqlCommand(sql,c,t);foreach(object v in values)cmd.Parameters.Add(new NpgsqlParameter{Value=v});return cmd;}
    static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    static byte[] Password(string text,byte[] salt)=>Rfc2898DeriveBytes.Pbkdf2(text,salt,210000,HashAlgorithmName.SHA256,32);
    static int Day=>(int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds()/86400);
    static int Month {get{var now=DateTime.UtcNow;return now.Year*12+now.Month-1;}}
    public async Task<object> Register(Credentials request)
    {
        if(string.IsNullOrWhiteSpace(request.Name)||request.Name.Length>16||request.Password==null||request.Password.Length<12||request.Password.Length>128)throw new GameError(400,"name-or-password-invalid");
        Guid id=Guid.NewGuid();var state=new GameState(RandomNumberGenerator.GetInt32(1,int.MaxValue)){Name=request.Name};state.Rollover(Day,Month);
        byte[] salt=RandomNumberGenerator.GetBytes(16);await using var c=await source.OpenConnectionAsync();
        var parts=SplitSaveCodec.Encode(state);
        await using(var cmd=Cmd(c,null,"INSERT INTO players(id,name,salt,password,town_data,house_positions,shop_states,player_villager,player_villager2,player_villager3,player_villager4) VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11)",id,request.Name,salt,Password(request.Password,salt),parts[0],parts[1],parts[2],parts[3],parts[4],parts[5],parts[6]))await cmd.ExecuteNonQueryAsync();
        return new{id,token=await Token(c,id)};
    }
    async Task<string> Token(NpgsqlConnection c,Guid id)
    {string token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));await using var cmd=Cmd(c,null,"INSERT INTO sessions VALUES($1,$2,now()+interval '7 days')",Hash(token),id);await cmd.ExecuteNonQueryAsync();return token;}
    public async Task<object> Login(Credentials request)
    {
        if(request.Name==null||request.Password==null||request.Name.Length>16||request.Password.Length>128)throw new GameError(401,"invalid-login");await using var c=await source.OpenConnectionAsync();Guid id;
        await using(var cmd=Cmd(c,null,"SELECT id,salt,password FROM players WHERE name=$1",request.Name))await using(var r=await cmd.ExecuteReaderAsync())
        {if(!await r.ReadAsync())throw new GameError(401,"invalid-login");id=r.GetGuid(0);if(!CryptographicOperations.FixedTimeEquals(Password(request.Password,r.GetFieldValue<byte[]>(1)),r.GetFieldValue<byte[]>(2)))throw new GameError(401,"invalid-login");}
        return new{id,token=await Token(c,id)};
    }
    public async Task<Guid?> Authenticate(string token)
    {await using var c=await source.OpenConnectionAsync();await using var cmd=Cmd(c,null,"SELECT player FROM sessions WHERE token_hash=$1 AND expires>now()",Hash(token));return await cmd.ExecuteScalarAsync() is Guid id?id:null;}
    async Task<(GameState State,long Revision)> Load(NpgsqlConnection c,NpgsqlTransaction? t,Guid id,bool locked)
    {await using var cmd=Cmd(c,t,"SELECT town_data,house_positions,shop_states,player_villager,player_villager2,player_villager3,player_villager4,revision FROM players WHERE id=$1"+(locked?" FOR UPDATE":""),id);await using var r=await cmd.ExecuteReaderAsync();if(!await r.ReadAsync())throw new GameError(404,"player-not-found");var parts=new byte[r.IsDBNull(4)?4:7][];for(int i=0;i<parts.Length;i++)parts[i]=r.GetFieldValue<byte[]>(i);return(SplitSaveCodec.Decode(parts),r.GetInt64(7));}
    static async Task WriteParts(NpgsqlConnection c,NpgsqlTransaction t,Guid id,GameState state,bool bump)
    {var p=SplitSaveCodec.Encode(state);await using var cmd=Cmd(c,t,"UPDATE players SET state=NULL,town_data=$2,house_positions=$3,shop_states=$4,player_villager=$5,player_villager2=$6,player_villager3=$7,player_villager4=$8"+(bump?",revision=revision+1":"")+" WHERE id=$1",id,p[0],p[1],p[2],p[3],p[4],p[5],p[6]);await cmd.ExecuteNonQueryAsync();}
    async Task Save(NpgsqlConnection c,NpgsqlTransaction t,Guid id,GameState state)
    {state.Sequence=checked(state.Sequence+1);await WriteParts(c,t,id,state,true);}
    public async Task<(GameState State,long Revision)> State(Guid id)
    {await using var c=await source.OpenConnectionAsync();return await Load(c,null,id,false);}
    public async Task<object> Profile(Guid id)
    {var s=await State(id);return new{id,name=s.State.Name,species=s.State.Species,pockets=s.State.Pockets,capacity=s.State.Capacity,wallet=s.State.Wallet,savings=s.State.Savings,debt=s.State.Debt,revision=s.Revision};}
    public async Task<object> Apply(Guid id,InventoryOp op)
    {
        if(op.Id==Guid.Empty)throw new GameError(400,"operation-id-required");string fingerprint=Hash(JsonSerializer.Serialize(op));await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();var loaded=await Load(c,t,id,true);
        await using(var cmd=Cmd(c,t,"SELECT fingerprint,result::text FROM operations WHERE player=$1 AND id=$2",id,op.Id))await using(var r=await cmd.ExecuteReaderAsync())if(await r.ReadAsync())
        {if(r.GetString(0)!=fingerprint)throw new GameError(409,"idempotency-key-reused");return JsonSerializer.Deserialize<JsonElement>(r.GetString(1));}
        await RequireLegacyCommerce(c,t,id);
        var s=loaded.State;s.Rollover(Day,Month);
        bool ok=op.Kind switch{"buy"=>s.Buy(op.Slot),"sell"=>s.Sell(op.Slot),"deposit"=>s.Deposit(op.Amount),"withdraw"=>s.Withdraw(op.Amount),"repay"=>s.Repay(op.Amount),"expand-house"=>s.Expand(false,Day),"expand-garden"=>s.Expand(true,Day),"order"=>s.Order(op.Item),_=>false};
        if(op.Kind=="upgrade-backpack")ok=s.UpgradeBackpack();
        if(!ok)throw new GameError(409,"operation-rejected");await Save(c,t,id,s);var result=new{ok=true,revision=loaded.Revision+1,wallet=s.Wallet,savings=s.Savings,debt=s.Debt,capacity=s.Capacity};
        await using(var cmd=Cmd(c,t,"INSERT INTO operations VALUES($1,$2,$3,$4::jsonb)",id,op.Id,fingerprint,JsonSerializer.Serialize(result)))await cmd.ExecuteNonQueryAsync();await t.CommitAsync();return result;
    }
    public async Task<object> FriendList(Guid id)
    {await using var c=await source.OpenConnectionAsync();await using var cmd=Cmd(c,null,"SELECT f.recipient,p.name,EXISTS(SELECT 1 FROM friends r WHERE r.sender=f.recipient AND r.recipient=$1) FROM friends f JOIN players p ON p.id=f.recipient WHERE f.sender=$1",id);await using var r=await cmd.ExecuteReaderAsync();var result=new List<object>();while(await r.ReadAsync())result.Add(new{id=r.GetGuid(0),name=r.GetString(1),mutual=r.GetBoolean(2)});return result;}
    public async Task<object> Friend(Guid me,Guid other,bool add,DevicePrincipal? device=null)
    {
        if(me==other)throw new GameError(400,"self-friend");
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        await LockVisitParticipants(c,t,me,other);
        if(device is not null)
        {
            await RequireActiveDevice(c,t,device);
            if(add)
            {
                await using var blocked=Cmd(c,t,"SELECT EXISTS(SELECT 1 FROM blocks WHERE (blocker=$1 AND blocked=$2) OR (blocker=$2 AND blocked=$1))",me,other);
                if(await blocked.ExecuteScalarAsync() is true)throw new GameError(404,"friend-unavailable");
            }
        }
        await using var cmd=Cmd(c,t,add?"INSERT INTO friends VALUES($1,$2) ON CONFLICT DO NOTHING":"DELETE FROM friends WHERE sender=$1 AND recipient=$2",me,other);
        await cmd.ExecuteNonQueryAsync();
        if(!add)await RecallVisitsBetween(c,t,me,other,includeHosted:false);
        await t.CommitAsync();
        return new{ok=true};
    }
    public async Task<object> Block(Guid me,Guid other,bool add,DevicePrincipal? device=null)
    {
        if(me==other)throw new GameError(400,"self-block");await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();
        await LockVisitParticipants(c,t,me,other);
        if(device is not null)await RequireActiveDevice(c,t,device);
        await using(var cmd=Cmd(c,t,add?"INSERT INTO blocks VALUES($1,$2) ON CONFLICT DO NOTHING":"DELETE FROM blocks WHERE blocker=$1 AND blocked=$2",me,other))await cmd.ExecuteNonQueryAsync();
        if(add)await RecallVisitsBetween(c,t,me,other,includeHosted:true);
        await t.CommitAsync();return new{ok=true};
    }
    public async Task<object> List(Guid seller,ListingRequest l)
    {
        if(l.Id==Guid.Empty||l.Slot<0||l.Slot>=GameState.MaximumPockets||l.Price<1||l.Price>999999)throw new GameError(400,"invalid-listing");await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();var s=(await Load(c,t,seller,true)).State;
        if(l.Slot>=s.Capacity)throw new GameError(409,"backpack-slot-locked");
        await using(var cmd=Cmd(c,t,"SELECT seller FROM listings WHERE id=$1",l.Id))if(await cmd.ExecuteScalarAsync() is Guid existing){if(existing!=seller)throw new GameError(409,"listing-id-used");return new{id=l.Id};}
        await RequireLegacyCommerce(c,t,seller);
        int item=s.Pockets[l.Slot];if(!Catalog.Has(item,ItemFlags.Gift)||item==18||item==19)throw new GameError(409,"item-not-tradable");
        await using(var cmd=Cmd(c,t,"SELECT count(*) FROM listings WHERE seller=$1 AND buyer IS NULL AND NOT cancelled",seller))if((long)(await cmd.ExecuteScalarAsync())!>=4)throw new GameError(409,"stall-full");
        s.Pockets[l.Slot]=0;await Save(c,t,seller,s);await using(var cmd=Cmd(c,t,"INSERT INTO listings(id,seller,item,price) VALUES($1,$2,$3,$4)",l.Id,seller,item,l.Price))await cmd.ExecuteNonQueryAsync();await t.CommitAsync();return new{id=l.Id};
    }
    public async Task<object> Purchase(Guid buyer,Guid listing)
    {
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();Guid seller;int item,price;Guid? bought;
        await using(var cmd=Cmd(c,t,"SELECT seller,item,price,buyer,cancelled FROM listings WHERE id=$1 FOR UPDATE",listing))await using(var r=await cmd.ExecuteReaderAsync())
        {if(!await r.ReadAsync())throw new GameError(404,"listing-not-found");seller=r.GetGuid(0);item=r.GetInt32(1);price=r.GetInt32(2);bought=r.IsDBNull(3)?null:r.GetGuid(3);if(r.GetBoolean(4))throw new GameError(409,"cancelled");}
        if(bought==buyer)return new{ok=true};if(bought!=null)throw new GameError(409,"sold-out");if(seller==buyer)throw new GameError(400,"own-listing");
        Guid first=buyer.CompareTo(seller)<0?buyer:seller,second=first==buyer?seller:buyer;var a=(await Load(c,t,first,true)).State;var b=(await Load(c,t,second,true)).State;var bs=first==buyer?a:b;var ss=first==seller?a:b;
        await CheckVisit(c,t,buyer,seller);
        await RequireLegacyCommerce(c,t,buyer);
        await RequireLegacyCommerce(c,t,seller);
        if(bs.Wallet<price||ss.Savings>long.MaxValue-price)throw new GameError(409,"insufficient-funds-or-overflow");bs.Wallet-=price;ss.Savings+=price;await Save(c,t,buyer,bs);await Save(c,t,seller,ss);
        await using(var cmd=Cmd(c,t,"UPDATE listings SET buyer=$2 WHERE id=$1",listing,buyer))await cmd.ExecuteNonQueryAsync();
        await using(var cmd=Cmd(c,t,"INSERT INTO grants VALUES($1,$2,$3,false,$4)",Guid.NewGuid(),buyer,item,"purchase:"+listing))await cmd.ExecuteNonQueryAsync();await t.CommitAsync();return new{ok=true};
    }
    public async Task<object> CancelListing(Guid seller,Guid id)
    {
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();int item;
        await using(var cmd=Cmd(c,t,"SELECT item FROM listings WHERE id=$1 AND seller=$2 AND buyer IS NULL AND NOT cancelled FOR UPDATE",id,seller))item=await cmd.ExecuteScalarAsync() is int i?i:throw new GameError(404,"listing-unavailable");
        await LockTown(c,t,seller);
        await RequireLegacyCommerce(c,t,seller);
        await using(var cmd=Cmd(c,t,"UPDATE listings SET cancelled=true WHERE id=$1",id))await cmd.ExecuteNonQueryAsync();
        await using(var cmd=Cmd(c,t,"INSERT INTO grants VALUES($1,$2,$3,false,$4)",Guid.NewGuid(),seller,item,"cancel:"+id))await cmd.ExecuteNonQueryAsync();await t.CommitAsync();return new{ok=true};
    }
    public async Task<object> Grants(Guid player)
    {await using var c=await source.OpenConnectionAsync();await using var cmd=Cmd(c,null,"SELECT id,item FROM grants WHERE player=$1 AND NOT claimed",player);await using var r=await cmd.ExecuteReaderAsync();var list=new List<object>();while(await r.ReadAsync())list.Add(new{id=r.GetGuid(0),item=r.GetInt32(1)});return list;}
    public async Task<object> Claim(Guid player,Guid id)
    {
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();var s=(await Load(c,t,player,true)).State;int item;
        await using(var cmd=Cmd(c,t,"SELECT item,claimed FROM grants WHERE id=$1 AND player=$2 FOR UPDATE",id,player))await using(var r=await cmd.ExecuteReaderAsync()){if(!await r.ReadAsync())throw new GameError(404,"grant-not-found");if(r.GetBoolean(1))return new{ok=true};item=r.GetInt32(0);}
        await RequireLegacyCommerce(c,t,player);
        if(!s.Receive(item))throw new GameError(409,"pockets-full");await Save(c,t,player,s);await using(var cmd=Cmd(c,t,"UPDATE grants SET claimed=true WHERE id=$1",id))await cmd.ExecuteNonQueryAsync();await t.CommitAsync();return new{ok=true};
    }
    public async Task<object> Report(Guid reporter,ReportRequest report)
    {
        if(report.Lines.Length>50||report.Lines.Any(l=>l.Length>160)||report.Reported==reporter)throw new GameError(400,"invalid-report");await using var c=await source.OpenConnectionAsync();await using var cmd=Cmd(c,null,"INSERT INTO reports SELECT $1,$2,$3,$4::jsonb,now() WHERE EXISTS(SELECT 1 FROM visits WHERE (host=$2 AND guest=$3) OR (host=$3 AND guest=$2))",Guid.NewGuid(),reporter,report.Reported,JsonSerializer.Serialize(report.Lines));if(await cmd.ExecuteNonQueryAsync()!=1)throw new GameError(403,"shared-visit-required");return new{ok=true};
    }
}
