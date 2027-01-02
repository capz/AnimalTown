using Npgsql;

static class OnlineControlRoutes
{
    internal static void MapOnlineControl(this WebApplication app,GameDatabase database)
    {
        DevicePrincipal Device(HttpContext c)=>(DevicePrincipal)c.Items["device"]!;
        app.MapGet("/v1/online/card",(Delegate)((HttpContext c)=>database.OnlineCardHead(Device(c)))).WithMetadata(ApiAccess.DeviceOnly);
        app.MapGet("/v1/online/friends",(HttpContext c,int? page)=>database.OpenOnlineFriends(Device(c),page??0)).WithMetadata(ApiAccess.DeviceOnly);
        var towns=app.MapGroup("/v1/online/towns").WithMetadata(ApiAccess.DeviceOnly);
        towns.MapGet("",(HttpContext c,int? page)=>database.FriendlyTowns(Device(c),page??0));
        towns.MapGet("/requests",(HttpContext c,int? page)=>database.TownRequests(Device(c),page??0));
        towns.MapPost("/requests/{id:guid}/accept",(HttpContext c,Guid id)=>database.AnswerTownRequest(Device(c),id,accept:true));
        towns.MapPost("/requests/{id:guid}/decline",(HttpContext c,Guid id)=>database.AnswerTownRequest(Device(c),id,accept:false));
        towns.MapPost("/lookup",(HttpContext c,FriendCodeLookup request)=>database.FriendlyTownByCode(Device(c),request.Code,send:false))
            .RequireRateLimiting("friend-code-lookup");
        towns.MapPost("",(HttpContext c,FriendCodeLookup request)=>database.FriendlyTownByCode(Device(c),request.Code,send:true))
            .RequireRateLimiting("friend-code-lookup");
        towns.MapDelete("/{id:guid}",(HttpContext c,Guid id)=>database.RemoveFriendlyTown(Device(c),id));
        var social=app.MapGroup("/v1/online/social").WithMetadata(ApiAccess.DeviceOnly);
        social.MapGet("/code",(Delegate)((HttpContext c)=>database.OnlineFriendCode(Device(c))));
        social.MapPost("/lookup",(HttpContext c,FriendCodeLookup request)=>database.LookupOnlineFriend(Device(c),request.Code))
            .RequireRateLimiting("friend-code-lookup");
        social.MapGet("/friends",(HttpContext c,int? page)=>database.OnlineFriendships(Device(c),page??0));
        social.MapGet("/blocks",(HttpContext c,int? page)=>database.OnlineBlocks(Device(c),page??0));
        social.MapPut("/friends/{id:guid}",(HttpContext c,Guid id)=>database.Friend(Device(c).Player,id,true,Device(c)));
        social.MapDelete("/friends/{id:guid}",(HttpContext c,Guid id)=>database.Friend(Device(c).Player,id,false,Device(c)));
        social.MapPut("/blocks/{id:guid}",(HttpContext c,Guid id)=>database.Block(Device(c).Player,id,true,Device(c)));
        social.MapDelete("/blocks/{id:guid}",(HttpContext c,Guid id)=>database.Block(Device(c).Player,id,false,Device(c)));
        app.MapGet("/v1/online/gate",(Delegate)((HttpContext c)=>database.OnlineGateStatus(Device(c)))).WithMetadata(ApiAccess.DeviceOnly);
        app.MapPost("/v1/online/closure",(HttpContext c,OnlineClosureRequest request)=>database.CloseOnlineTown(Device(c),request)).WithMetadata(ApiAccess.DeviceOnly);
        app.MapPost("/v1/online/retire",(HttpContext c,OnlineRetirementRequest request)=>database.RetireOnlineTown(Device(c),request)).WithMetadata(ApiAccess.DeviceOnly);
    }
}

sealed partial class GameDatabase
{
    public async Task<object> OnlineCardHead(DevicePrincipal device)
    {
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();
        await LockTown(c,t,device.Player);await RequireActiveDevice(c,t,device);await EnsureOnlineCardHead(c,t,device.Player);
        long revision=0;string sha256="";
        await using(var read=Cmd(c,t,"SELECT revision,fingerprint FROM online_card_heads WHERE player=$1",device.Player))
        await using(var row=await read.ExecuteReaderAsync())if(await row.ReadAsync()){revision=row.GetInt64(0);sha256=row.GetString(1);}
        object? pending=null;
        await using(var read=Cmd(c,t,"SELECT id,phase,profile,host,visit,parent_revision FROM online_travel WHERE player=$1 AND town_identity=$2 AND phase<3",device.Player,device.Town))
        await using(var row=await read.ExecuteReaderAsync())if(await row.ReadAsync())pending=new{id=row.GetGuid(0),phase=row.GetInt32(1),profile=row.GetInt32(2),host=row.GetGuid(3),visit=row.GetGuid(4),parentRevision=row.GetInt64(5)};
        object? residentReview=null;
        await using(var read=Cmd(c,t,"SELECT id,fingerprint,parent_revision FROM offline_resident_reviews WHERE player=$1",device.Player))
        await using(var row=await read.ExecuteReaderAsync())if(await row.ReadAsync())residentReview=new{id=row.GetGuid(0),sha256=row.GetString(1),parentRevision=row.GetInt64(2)};
        bool closed;await using(var read=Cmd(c,t,"SELECT EXISTS(SELECT 1 FROM online_town_closures WHERE player=$1 AND town_identity=$2)",device.Player,device.Town))closed=await read.ExecuteScalarAsync() is true;
        bool retired;await using(var read=Cmd(c,t,"SELECT EXISTS(SELECT 1 FROM retired_online_towns WHERE player=$1 AND town_identity=$2)",device.Player,device.Town))retired=await read.ExecuteScalarAsync() is true;
        var (auditCheckpoint,auditProgress)=await AuditCheckpointState(c,t,device);
        await t.CommitAsync();return new{calendarProtocol=1,revision,sha256,pending,residentReview,auditCheckpoint,auditProgress,closed,retired,groundReview=true,groundConflicts=true};
    }

    public async Task<object> OpenOnlineFriends(DevicePrincipal device,int page)
    {
        if(page<0||page>4095)throw new GameError(400,"invalid-friends-page");
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();
        await RequireActiveDevice(c,t,device);
        var towns=new List<(Guid Id,int Guests)>();
        await using(var read=Cmd(c,t,"""
            SELECT p.id,
                ((SELECT count(*) FROM visits v WHERE v.host=p.id AND NOT v.ended AND v.expires>clock_timestamp())
                 +(SELECT count(*) FROM hosted_npc_visits n WHERE n.host=p.id AND n.gate=g.generation
                   AND n.ended_at IS NULL AND n.return_at>clock_timestamp()))::int
            FROM initial_town_imports origin
            JOIN friendly_towns f ON f.home=origin.town_identity
            JOIN initial_town_imports dest ON dest.town_identity=f.destination
            JOIN players p ON p.id=dest.player JOIN gates g ON g.host=p.id
            WHERE origin.player=$1 AND origin.town_identity=$3 AND g.expires>clock_timestamp()
              AND EXISTS(SELECT 1 FROM friendly_towns r WHERE r.home=f.destination AND r.destination=f.home)
              AND NOT EXISTS(SELECT 1 FROM blocks b WHERE b.blocker=$1 AND b.blocked=p.id OR b.blocker=p.id AND b.blocked=$1)
              AND NOT EXISTS(SELECT 1 FROM gate_removals x WHERE x.host=p.id AND x.guest=$1)
            ORDER BY f.saved_at DESC,p.id LIMIT 17 OFFSET $2
            """,device.Player,page*16,device.Town))
        await using(var rows=await read.ExecuteReaderAsync())while(await rows.ReadAsync())towns.Add((rows.GetGuid(0),rows.GetInt32(1)));
        bool more=towns.Count>16;
        if(more)towns.RemoveAt(16);
        var friends=new List<object>(towns.Count);
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach(var town in towns)
        {
            var state=(await Load(c,t,town.Id,false)).State;
            friends.Add(new{id=town.Id,name=state.Town.Name,guests=town.Guests,capacity=state.NpcVisitSeatLimit(Calendar(state,now).LocalSeconds)});
        }
        await t.CommitAsync();return new{friends,more};
    }

    public async Task<object> OnlineGateStatus(DevicePrincipal device)
    {
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();await RequireActiveDevice(c,t,device);
        bool open;await using(var read=Cmd(c,t,"SELECT EXISTS(SELECT 1 FROM gates WHERE host=$1 AND expires>clock_timestamp())",device.Player))open=await read.ExecuteScalarAsync() is true;
        var guests=new List<object>();
        await using(var read=Cmd(c,t,"SELECT v.id,p.name FROM visits v JOIN players p ON p.id=v.guest WHERE v.host=$1 AND NOT v.ended AND v.expires>clock_timestamp() ORDER BY v.id LIMIT 2",device.Player))
        await using(var rows=await read.ExecuteReaderAsync())while(await rows.ReadAsync())guests.Add(new{id=rows.GetGuid(0),name=rows.GetString(1)});
        await t.CommitAsync();return new{open,guests};
    }
}
