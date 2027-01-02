using AnimalTown;
using AnimalTown.Jobs;
using Npgsql;

sealed partial class GameDatabase
{
    private sealed record GuestNpcDestination(Guid Player, Guid? Gate, GameState World);

    // Called while the new guest's seat and the home town are locked. The
    // day's highest occupancy owns the departures, even across reconnects.
    private async Task StartGuestNpcDepartures(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid home, Guid visitor)
    {
        long now = UnixNow();
        int seats;
        await using (var guests = Cmd(connection, transaction, """
            SELECT count(*)::int FROM hosted_actors
            WHERE host=$1 AND slot>0 AND expires>clock_timestamp()
            """, home))
            seats = Math.Min(GuestLimit, (int)(await guests.ExecuteScalarAsync())!);

        var world = (await Load(connection, transaction, home, false)).State;
        if (!world.Town.Jobs.Initialized) return;
        long local = NpcLocal(world, now);
        long tomorrow = NpcUtc(world, (CalendarMath.Day(local) + 1L) * 86400 + CalendarMath.Boundary);
        string town = Hex(world.Town.Jobs.TownId);
        int departed = 0;
        var away = new HashSet<string>();
        // An existing trip can have a legacy midnight return or have begun
        // before zone binding. It still occupies its overnight seat.
        await using (var active = Cmd(connection, transaction, """
            SELECT npc_town,npc_serial,COALESCE(overnight_seat,0)
            FROM hosted_npc_visits WHERE home=$1 AND home_town=$2 AND ended_at IS NULL AND return_at>clock_timestamp()
            """, home, town))
        await using (var rows = await active.ExecuteReaderAsync())
            while (await rows.ReadAsync())
            {
                away.Add(JobKey(new JobIdentity(ParseHex(rows.GetString(0)), ParseHex(rows.GetString(1)))));
                departed = Math.Max(departed, rows.GetInt32(2));
            }
        if (departed >= seats) return;

        world.AdvanceNpcVisitClock(local);
        int busy = await HostedNpcJobCommitments(connection, transaction, home, world, now);
        var residents = Enumerable.Range(0, Town.LocalResidentCount)
            .Where(npc => world.NpcPresent(npc) && !away.Contains(JobKey(world.Town.Jobs.Npc(npc))))
            .OrderBy(npc => (busy & (1 << npc)) != 0)
            .Take(seats - departed).ToArray();
        foreach (int npc in residents)
        {
            var destination = await PickGuestNpcDestination(connection, transaction, home, visitor, now);
            var resident = world.Town.NpcAt(npc);
            var identity = world.Town.Jobs.Npc(npc);
            await using var departure = Cmd(connection, transaction, """
                INSERT INTO hosted_npc_visits(id,home,host,gate,home_town,host_town,npc_slot,npc_town,npc_serial,
                  name,catchphrase,species,outfit,departure,return_at,postcard_scene,overnight_seat)
                VALUES ($1,$2,$3,NULLIF($4,'00000000-0000-0000-0000-000000000000'::uuid),$5,$6,$7,$8,$9,
                  $10,$11,$12,$13,to_timestamp($14),to_timestamp($15),$16,$17)
                """, Guid.NewGuid(), home, destination.Player, destination.Gate ?? Guid.Empty, town,
                Hex(destination.World.Town.Jobs.TownId), npc, Hex(identity.Town), Hex(identity.Serial),
                resident.Name, resident.Phrase, world.ResidentSpecies(npc), world.Town.Jobs.Outfit(npc),
                (double)now, (double)tomorrow, CapturePostcardScene(destination.World), ++departed);
            await departure.ExecuteNonQueryAsync();
            if (destination.Gate.HasValue) await InvalidateHostedNpcRoster(connection, transaction, destination.Player);
        }
        if (residents.Length != 0) await InvalidateHostedNpcRoster(connection, transaction, home);
    }

    private async Task<GuestNpcDestination> PickGuestNpcDestination(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid home, Guid visitor, long now)
    {
        var tried = new List<Guid>();
        while (tried.Count < NpcScheduleBatch)
        {
            Guid host, gate;
            // The joining guest and home already hold player locks. Skip
            // other locked towns so reciprocal arrivals cannot deadlock.
            await using (var search = Cmd(connection, transaction, """
                SELECT g.host,g.generation FROM gates g JOIN players p ON p.id=g.host
                JOIN initial_town_imports i ON i.player=g.host
                JOIN initial_town_imports origin ON origin.player=$1
                JOIN friendly_towns outgoing ON outgoing.home=origin.town_identity AND outgoing.destination=i.town_identity
                JOIN friendly_towns incoming ON incoming.home=i.town_identity AND incoming.destination=origin.town_identity
                WHERE g.host<>$1 AND g.host<>ALL($2) AND g.expires>clock_timestamp()
                  AND NOT EXISTS(SELECT 1 FROM blocks b WHERE (b.blocker=$1 AND b.blocked=g.host) OR (b.blocker=g.host AND b.blocked=$1))
                  AND NOT EXISTS(SELECT 1 FROM gate_removals r WHERE r.host=g.host AND r.guest=$1)
                  AND NOT EXISTS(SELECT 1 FROM online_town_closures c WHERE c.player=g.host)
                  AND NOT EXISTS(SELECT 1 FROM town_review_leases r WHERE r.host=g.host AND r.expires>clock_timestamp())
                  AND (SELECT count(*) FROM visits v WHERE v.host=g.host AND NOT v.ended AND v.expires>clock_timestamp())
                     + (SELECT count(*) FROM hosted_npc_visits n WHERE n.host=g.host AND n.gate=g.generation
                        AND n.ended_at IS NULL AND n.return_at>clock_timestamp()) < $3
                ORDER BY random() LIMIT 1 FOR UPDATE OF p SKIP LOCKED
                """, home, tried.ToArray(), GuestLimit))
            await using (var row = await search.ExecuteReaderAsync())
            {
                if (!await row.ReadAsync()) break;
                host = row.GetGuid(0);
                gate = row.GetGuid(1);
            }
            var world = (await Load(connection, transaction, host, false)).State;
            if (await HostedGuestCount(connection, transaction, host) < world.NpcVisitSeatLimit(NpcLocal(world, now)))
                return new(host, gate, world);
            tried.Add(host);
        }

        // A reciprocal postcard uses only the visitor's sanitized outdoor
        // snapshot. It does not open a human gate or reserve a live seat.
        var visitorWorld = (await Load(connection, transaction, visitor, false)).State;
        return new(visitor, null, visitorWorld);
    }

    private static async Task<int> ReadGuestNpcAbsences(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid home, GameState world)
    {
        await using var read = Cmd(connection, transaction, """
            SELECT npc_town,npc_serial FROM hosted_npc_visits WHERE home=$1 AND home_town=$2
              AND overnight_seat IS NOT NULL AND ended_at IS NULL AND return_at>clock_timestamp()
            """, home, Hex(world.Town.Jobs.TownId));
        int absent = 0;
        await using var rows = await read.ExecuteReaderAsync();
        while (await rows.ReadAsync())
        {
            var identity = new JobIdentity(ParseHex(rows.GetString(0)), ParseHex(rows.GetString(1)));
            int npc = world.Town.Jobs.FindNpc(identity);
            if ((uint)npc < Town.LocalResidentCount) absent |= 1 << npc;
        }
        return absent;
    }
}
