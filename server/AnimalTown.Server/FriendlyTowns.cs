using Npgsql;
using Sqids;

sealed partial class GameDatabase
{
    // $1 is the host, $2 the traveller. Neither a profile nor an account
    // friendship can authorize a different save linked to the same account.
    const string MutualTowns = """
        EXISTS(SELECT 1 FROM initial_town_imports h
          JOIN friendly_towns a ON a.home=h.town_identity
          JOIN initial_town_imports g ON g.town_identity=a.destination
          JOIN friendly_towns b ON b.home=a.destination AND b.destination=a.home
          WHERE h.player=$1 AND g.player=$2)
        """;

    // A one-way entry reserves a slot for the sender. Only an explicit
    // acceptance creates the reverse entry required by MutualTowns.
    const string PendingRequests = """
        FROM friendly_towns f
        JOIN initial_town_imports i ON i.town_identity=f.home
        JOIN town_visit_codes v ON v.town=f.home
        WHERE f.destination=$1
          AND NOT EXISTS(SELECT 1 FROM friendly_towns r WHERE r.home=$1 AND r.destination=f.home)
          AND NOT EXISTS(SELECT 1 FROM blocks WHERE (blocker=$2 AND blocked=i.player) OR (blocker=i.player AND blocked=$2))
        """;

    // Encode only the public sequence. Use long for decoding because an
    // arbitrary seven-character input can exceed the range of a database int.
    static readonly SqidsEncoder<long> TownCodes = new(new SqidsOptions { MinLength=4 });

    static (int Id,string Legacy) ParseTownCode(string? code)
    {
        code=code?.Trim();
        if(code is {Length:9} && code[4]=='-') code=code.Remove(4,1);
        if(code is {Length:8})
        {
            code=code.ToUpperInvariant();
            if(code.All(FriendCodeAlphabet.Contains)) return (0,code);
        }
        if(code is not {Length:>=4 and <=7} || !code.All(char.IsAsciiLetterOrDigit))
            throw new GameError(400,"invalid-town-code");
        // Sqids can decode aliases. Require the exact case and padding we issued.
        var ids=TownCodes.Decode(code);
        if(ids.Count!=1 || ids[0] is <=0 or >int.MaxValue || TownCodes.Encode(ids[0])!=code)
            throw new GameError(404,"town-unavailable");
        return ((int)ids[0],"");
    }

    static async Task<string> VisitCode(NpgsqlConnection c,NpgsqlTransaction t,string town)
    {
        // Caller holds the town lock. Avoid consuming a sequence value per read.
        await using var read=Cmd(c,t,"SELECT public_id FROM town_visit_codes WHERE town=$1",town);
        if(await read.ExecuteScalarAsync() is int id) return TownCodes.Encode(id);
        await using var insert=Cmd(c,t,"INSERT INTO town_visit_codes(town) VALUES($1) RETURNING public_id",town);
        return TownCodes.Encode((int)(await insert.ExecuteScalarAsync())!);
    }

    internal async Task<object> FriendlyTowns(DevicePrincipal device,int page)
    {
        if (page is <0 or >6) throw new GameError(400,"invalid-town-page");
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        await LockTown(c,t,device.Player);
        await RequireManagedGateOwner(c,t,device);
        string code=await VisitCode(c,t,device.Town);
        await using var total=Cmd(c,t,"SELECT count(*)::int FROM friendly_towns WHERE home=$1",device.Town);
        int count=(int)(await total.ExecuteScalarAsync())!;
        await using var incoming=Cmd(c,t,"SELECT count(*)::int "+PendingRequests,device.Town,device.Player);
        int requests=(int)(await incoming.ExecuteScalarAsync())!;
        var rows=new List<(Guid Id,string Code,bool Mutual,bool Open,bool Blocked)>();
        await using (var read=Cmd(c,t,"""
            SELECT i.player,v.public_id,
              EXISTS(SELECT 1 FROM friendly_towns r WHERE r.home=f.destination AND r.destination=f.home),
              EXISTS(SELECT 1 FROM gates g WHERE g.host=i.player AND g.expires>clock_timestamp())
                AND NOT EXISTS(SELECT 1 FROM gate_removals x WHERE x.host=i.player AND x.guest=$2),
              EXISTS(SELECT 1 FROM blocks WHERE (blocker=$2 AND blocked=i.player) OR (blocker=i.player AND blocked=$2))
            FROM friendly_towns f JOIN initial_town_imports i ON i.town_identity=f.destination
            JOIN town_visit_codes v ON v.town=f.destination
            WHERE f.home=$1 ORDER BY f.saved_at DESC,f.slot LIMIT 3 OFFSET $3
            """,device.Town,device.Player,page*SocialPageSize))
        await using (var r=await read.ExecuteReaderAsync())
            while(await r.ReadAsync()) rows.Add((r.GetGuid(0),TownCodes.Encode(r.GetInt32(1)),r.GetBoolean(2),r.GetBoolean(3),r.GetBoolean(4)));
        var towns=new List<object>();
        foreach(var row in rows)
        {
            var state=row.Blocked?null:(await Load(c,t,row.Id,false)).State;
            bool mutual=row.Mutual&&!row.Blocked;
            bool full=mutual&&row.Open&&await HostedGuestCount(c,t,row.Id)>=
                state!.NpcVisitSeatLimit(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            towns.Add(new{id=row.Id,name=state?.Town.Name??"Unavailable",code=row.Blocked?"":row.Code,mutual,
                open=mutual&&row.Open&&!full,full,unavailable=row.Blocked});
        }
        await t.CommitAsync();
        return new{code,count,requests,towns,more=(page+1)*SocialPageSize<count};
    }

    internal async Task<object> TownRequests(DevicePrincipal device,int page)
    {
        if(page is <0 or >4095) throw new GameError(400,"invalid-town-page");
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        await LockTown(c,t,device.Player);
        await RequireManagedGateOwner(c,t,device);
        var rows=new List<(Guid Request,Guid Player,int Code)>();
        await using(var read=Cmd(c,t,"SELECT f.request_id,i.player,v.public_id "+PendingRequests+
            " ORDER BY f.saved_at DESC,f.request_id LIMIT $3 OFFSET $4",
            device.Town,device.Player,SocialPageSize+1,page*SocialPageSize))
        await using(var r=await read.ExecuteReaderAsync())
            while(await r.ReadAsync()) rows.Add((r.GetGuid(0),r.GetGuid(1),r.GetInt32(2)));
        var towns=new List<object>();
        foreach(var row in rows.Take(SocialPageSize))
        {
            string name=(await Load(c,t,row.Player,false)).State.Town.Name;
            towns.Add(new{id=row.Request,name,code=TownCodes.Encode(row.Code)});
        }
        await t.CommitAsync();
        return new{towns,more=rows.Count>SocialPageSize};
    }

    static async Task AddTownEntry(NpgsqlConnection c,NpgsqlTransaction t,string home,string destination)
    {
        await using var save=Cmd(c,t,"""
            INSERT INTO friendly_towns(home,destination,slot)
            SELECT $1,$2,n FROM generate_series(1,20) n
            WHERE NOT EXISTS(SELECT 1 FROM friendly_towns WHERE home=$1 AND slot=n)
            ORDER BY n LIMIT 1
            """,home,destination);
        if(await save.ExecuteNonQueryAsync()!=1) throw new GameError(409,"friendly-towns-full");
    }

    internal async Task<object> FriendlyTownByCode(DevicePrincipal device,string? code,bool send)
    {
        var (number,legacy)=ParseTownCode(code);
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        await using var find=Cmd(c,t,"""
            SELECT i.player FROM town_visit_codes v JOIN initial_town_imports i ON i.town_identity=v.town
            WHERE v.public_id=$1 OR v.code=$2
            """,number,legacy);
        if(await find.ExecuteScalarAsync() is not Guid other || other==device.Player)
            throw new GameError(404,"town-unavailable");
        await LockVisitParticipants(c,t,device.Player,other);
        await RequireManagedGateOwner(c,t,device);
        // Recheck the binding and both directions under the same locks as visits.
        string destination;
        int publicId;
        await using(var check=Cmd(c,t,"""
            SELECT v.town,v.public_id,
              EXISTS(SELECT 1 FROM friendly_towns WHERE home=$5 AND destination=v.town),
              EXISTS(SELECT 1 FROM friendly_towns WHERE home=v.town AND destination=$5)
            FROM town_visit_codes v JOIN initial_town_imports i ON i.town_identity=v.town
            WHERE (v.public_id=$1 OR v.code=$2) AND i.player=$3
              AND NOT EXISTS(SELECT 1 FROM blocks WHERE (blocker=$3 AND blocked=$4) OR (blocker=$4 AND blocked=$3))
            """,number,legacy,other,device.Player,device.Town))
        await using(var row=await check.ExecuteReaderAsync())
        {
            if(!await row.ReadAsync()) throw new GameError(404,"town-unavailable");
            bool sent=row.GetBoolean(2),received=row.GetBoolean(3);
            if(sent || received)
                throw new GameError(409,sent&&received?"already-friendly":sent?"request-sent":"request-received");
            destination=row.GetString(0);
            publicId=row.GetInt32(1);
        }
        if(send)
        {
            await VisitCode(c,t,device.Town);
            await AddTownEntry(c,t,device.Town,destination);
        }
        string name=(await Load(c,t,other,false)).State.Town.Name;
        await t.CommitAsync();
        return new{id=other,name,code=TownCodes.Encode(publicId)};
    }

    internal async Task<object> AnswerTownRequest(DevicePrincipal device,Guid id,bool accept)
    {
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        const string pending=PendingRequests+" AND f.request_id=$3";
        await using var find=Cmd(c,t,"SELECT i.player "+pending,device.Town,device.Player,id);
        if(await find.ExecuteScalarAsync() is not Guid other) throw new GameError(404,"request-unavailable");
        await LockVisitParticipants(c,t,device.Player,other);
        await RequireManagedGateOwner(c,t,device);
        await using var check=Cmd(c,t,"SELECT f.home "+pending+" AND i.player=$4",device.Town,device.Player,id,other);
        if(await check.ExecuteScalarAsync() is not string sender) throw new GameError(404,"request-unavailable");
        if(accept)
            await AddTownEntry(c,t,device.Town,sender);
        else
        {
            await using var decline=Cmd(c,t,"DELETE FROM friendly_towns WHERE request_id=$1",id);
            await decline.ExecuteNonQueryAsync();
        }
        await t.CommitAsync();
        return new{ok=true};
    }

    internal async Task<object> RemoveFriendlyTown(DevicePrincipal device,Guid other)
    {
        if(other==device.Player) throw new GameError(400,"own-town");
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        await LockVisitParticipants(c,t,device.Player,other);
        await RequireManagedGateOwner(c,t,device);
        await using var remove=Cmd(c,t,"""
            DELETE FROM friendly_towns f USING initial_town_imports i
            WHERE i.player=$2 AND ((f.home=$1 AND f.destination=i.town_identity)
                               OR (f.home=i.town_identity AND f.destination=$1))
            """,device.Town,other);
        if(await remove.ExecuteNonQueryAsync()!=0)
            await RecallVisitsBetween(c,t,device.Player,other,includeHosted:true);
        await t.CommitAsync();
        return new{ok=true};
    }
}
