using Npgsql;
using System.Security.Cryptography;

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

    static async Task<string> VisitCode(NpgsqlConnection c, NpgsqlTransaction t, string town)
    {
        await using var read = Cmd(c,t,"SELECT code FROM town_visit_codes WHERE town=$1",town);
        if (await read.ExecuteScalarAsync() is string existing) return existing;
        for (int attempt=0; attempt<4; attempt++)
        {
            string code=RandomNumberGenerator.GetString(FriendCodeAlphabet,8);
            await using var insert=Cmd(c,t,"INSERT INTO town_visit_codes(town,code) VALUES($1,$2) ON CONFLICT DO NOTHING",town,code);
            if (await insert.ExecuteNonQueryAsync()==1) return code;
        }
        throw new GameError(503,"town-code-unavailable");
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
        var rows=new List<(Guid Id,string Code,bool Mutual,bool Open,bool Blocked)>();
        await using (var read=Cmd(c,t,"""
            SELECT i.player,v.code,
              EXISTS(SELECT 1 FROM friendly_towns r WHERE r.home=f.destination AND r.destination=f.home),
              EXISTS(SELECT 1 FROM gates g WHERE g.host=i.player AND g.expires>clock_timestamp())
                AND NOT EXISTS(SELECT 1 FROM gate_removals x WHERE x.host=i.player AND x.guest=$2),
              EXISTS(SELECT 1 FROM blocks WHERE (blocker=$2 AND blocked=i.player) OR (blocker=i.player AND blocked=$2))
            FROM friendly_towns f JOIN initial_town_imports i ON i.town_identity=f.destination
            JOIN town_visit_codes v ON v.town=f.destination
            WHERE f.home=$1 ORDER BY f.saved_at DESC,f.slot LIMIT 3 OFFSET $3
            """,device.Town,device.Player,page*SocialPageSize))
        await using (var r=await read.ExecuteReaderAsync())
            while(await r.ReadAsync()) rows.Add((r.GetGuid(0),r.GetString(1),r.GetBoolean(2),r.GetBoolean(3),r.GetBoolean(4)));
        var towns=new List<object>();
        foreach(var row in rows)
        {
            var state=row.Blocked?null:(await Load(c,t,row.Id,false)).State;
            bool mutual=row.Mutual&&!row.Blocked;
            bool full=mutual&&row.Open&&await HostedGuestCount(c,t,row.Id)>=
                state!.NpcVisitSeatLimit(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            towns.Add(new{id=row.Id,name=state?.Town.Name??"Unavailable",code=row.Code,mutual,
                open=mutual&&row.Open&&!full,full,unavailable=row.Blocked});
        }
        await t.CommitAsync();
        return new{code,count,towns,more=(page+1)*SocialPageSize<count};
    }

    internal async Task<object> SaveFriendlyTown(DevicePrincipal device,string? code)
    {
        code=code?.Trim().ToUpperInvariant();
        if (code is {Length:9} && code[4]=='-') code=code.Remove(4,1);
        if (code is not {Length:8} || code.Any(ch=>!FriendCodeAlphabet.Contains(ch)))
            throw new GameError(400,"invalid-town-code");
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        await using var find=Cmd(c,t,"SELECT i.player FROM town_visit_codes v JOIN initial_town_imports i ON i.town_identity=v.town WHERE v.code=$1",code);
        if(await find.ExecuteScalarAsync() is not Guid other || other==device.Player)
            throw new GameError(404,"town-unavailable");
        await LockVisitParticipants(c,t,device.Player,other);
        await RequireManagedGateOwner(c,t,device);
        // Recheck the binding after taking both locks, in case the town retired.
        await using var check=Cmd(c,t,"""
            SELECT v.town FROM town_visit_codes v JOIN initial_town_imports i ON i.town_identity=v.town
            WHERE v.code=$1 AND i.player=$2
              AND NOT EXISTS(SELECT 1 FROM blocks WHERE (blocker=$2 AND blocked=$3) OR (blocker=$3 AND blocked=$2))
            """,code,other,device.Player);
        if(await check.ExecuteScalarAsync() is not string destination) throw new GameError(404,"town-unavailable");
        await using var save=Cmd(c,t,"""
            INSERT INTO friendly_towns(home,destination,slot)
            SELECT $1,$2,n FROM generate_series(1,20) n
            WHERE NOT EXISTS(SELECT 1 FROM friendly_towns WHERE home=$1 AND slot=n AND destination<>$2)
            ORDER BY n LIMIT 1
            ON CONFLICT(home,destination) DO UPDATE SET saved_at=clock_timestamp()
            """,device.Town,destination);
        if(await save.ExecuteNonQueryAsync()!=1) throw new GameError(409,"friendly-towns-full");
        string name=(await Load(c,t,other,false)).State.Town.Name;
        await t.CommitAsync();
        return new{name};
    }

    internal async Task<object> RemoveFriendlyTown(DevicePrincipal device,Guid other)
    {
        if(other==device.Player) throw new GameError(400,"own-town");
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        await LockVisitParticipants(c,t,device.Player,other);
        await RequireManagedGateOwner(c,t,device);
        await using var remove=Cmd(c,t,"""
            DELETE FROM friendly_towns WHERE home=$1 AND destination=(
              SELECT town_identity FROM initial_town_imports WHERE player=$2)
            """,device.Town,other);
        if(await remove.ExecuteNonQueryAsync()!=0)
            await RecallVisitsBetween(c,t,device.Player,other,includeHosted:true);
        await t.CommitAsync();
        return new{ok=true};
    }
}
