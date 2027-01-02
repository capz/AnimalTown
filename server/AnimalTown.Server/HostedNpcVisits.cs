using System.Globalization;
using System.Text.Json.Serialization;
using AnimalTown;
using AnimalTown.Jobs;
using Npgsql;

sealed record HostedNpcAuthorityView(Guid Id, string Status);
sealed record HostedNpcVisitorView(Guid Id, Guid Home, Guid Host, string HomeTown, int Slot, string NpcTown,
    string NpcSerial, string Name, string Catchphrase, int Species, int Outfit, long Departure, long ReturnAt)
{
    [JsonIgnore] public int[]? ActorPose { get; init; }
}
sealed record HostedNpcVisitRoster(HostedNpcVisitorView[] Visitors, HostedNpcVisitorView? Away, int HumanGuests);

static class HostedNpcVisitEndpoints
{
    internal static void MapHostedNpcVisits(this WebApplication app, GameDatabase db)
    {
        static DevicePrincipal Device(HttpContext context) => (DevicePrincipal)context.Items["device"]!;
        var authority = app.MapGroup("/v1/online/npc-authority").WithMetadata(ApiAccess.DeviceOnly);
        authority.MapGet("", (Delegate)((HttpContext context) => db.CurrentNpcHostedAuthority(Device(context))));
        authority.MapPost("/prepare", (Delegate)((HttpContext context) => db.PrepareNpcHostedAuthority(Device(context))));
        authority.MapGet("/{id:guid}", (HttpContext context, Guid id) => db.NpcHostedAuthorityStatus(Device(context), id));
        authority.MapPost("/{id:guid}/activate", (HttpContext context, Guid id) => db.ActivateNpcHostedAuthority(Device(context), id));
        authority.MapPost("/{id:guid}/recall", (HttpContext context, Guid id) => db.RecallNpcHostedAuthority(Device(context), id));
        app.MapGet("/v1/online/towns/{host:guid}/npc-visits", (HttpContext context, Guid host) =>
            db.ListHostedNpcVisits(Device(context), host)).WithMetadata(ApiAccess.DeviceOnly);
    }
}

sealed partial class GameDatabase
{
    internal bool HostedNpcVisitsEnabled { get; set; }
    internal int HostedNpcUtcOffsetMinutes { get; set; }
    private const int NpcScheduleBatch = 16;
    private const string PreparedAuthority = "prepared", ActiveAuthority = "active", ReleasedAuthority = "released";

    internal async Task<object> CurrentNpcHostedAuthority(DevicePrincipal device)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await RequireActiveDevice(connection, transaction, device);
        Guid? id = null;
        string? status = null;
        await using var read = Cmd(connection, transaction, """
            SELECT id,status FROM hosted_npc_authorities WHERE home=$1 AND town_identity=$2 AND status<>'released'
            """, device.Player, device.Town);
        await using var row = await read.ExecuteReaderAsync();
        if (await row.ReadAsync())
        {
            id = row.GetGuid(0);
            status = row.GetString(1);
        }
        return new { available = HostedNpcVisitsEnabled, id, status };
    }

    internal async Task<HostedNpcAuthorityView> PrepareNpcHostedAuthority(DevicePrincipal device)
    {
        if (!HostedNpcVisitsEnabled) throw new GameError(503, "hosted-npc-visits-unavailable");
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockTown(connection, transaction, device.Player);
        await RequireManagedGateOwner(connection, transaction, device);
        await RequireNpcAuthorityCardAvailable(connection, transaction, device.Player);
        await EnsureOnlineCardHead(connection, transaction, device.Player);
        await using (var pending = Cmd(connection, transaction, """
            SELECT id,status FROM hosted_npc_authorities WHERE home=$1 AND town_identity=$2 AND status<>'released'
            """, device.Player, device.Town))
        await using (var row = await pending.ExecuteReaderAsync())
        {
            if (await row.ReadAsync()) return new(row.GetGuid(0), row.GetString(1));
        }
        Guid id = Guid.NewGuid();
        const string state = PreparedAuthority;
        await using (var insert = Cmd(connection, transaction, """
            INSERT INTO hosted_npc_authorities(id,home,town_identity,status,prepared_revision)
            SELECT $2,original.player,original.town_identity,$3,head.revision
            FROM initial_town_imports original JOIN online_card_heads head ON head.player=original.player
            WHERE original.player=$1 AND original.town_identity=$4
            """, device.Player, id, state, device.Town))
            if (await insert.ExecuteNonQueryAsync() != 1) throw new GameError(409, "town-checkpoint-required");
        await transaction.CommitAsync();
        return new(id, state);
    }

    internal async Task<HostedNpcAuthorityView> NpcHostedAuthorityStatus(DevicePrincipal device, Guid id)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await RequireActiveDevice(connection, transaction, device);
        var result = await ReadNpcHostedAuthority(connection, transaction, device, id);
        await transaction.CommitAsync();
        return new(id, result.Status);
    }

    private static async Task<(string Status, long PreparedRevision)> ReadNpcHostedAuthority(NpgsqlConnection connection,
        NpgsqlTransaction transaction, DevicePrincipal device, Guid id)
    {
        await using var command = Cmd(connection, transaction, """
            SELECT status,prepared_revision FROM hosted_npc_authorities WHERE home=$1 AND id=$2 AND town_identity=$3
            """, device.Player, id, device.Town);
        await using var row = await command.ExecuteReaderAsync();
        if (!await row.ReadAsync()) throw new GameError(404, "hosted-npc-authority-not-found");
        return (row.GetString(0), row.GetInt64(1));
    }

    internal async Task<HostedNpcAuthorityView> ActivateNpcHostedAuthority(DevicePrincipal device, Guid id)
    {
        if (!HostedNpcVisitsEnabled) throw new GameError(503, "hosted-npc-visits-unavailable");
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockTown(connection, transaction, device.Player);
        await RequireActiveDevice(connection, transaction, device);
        var authority = await ReadNpcHostedAuthority(connection, transaction, device, id);
        if (authority.Status != PreparedAuthority) return new(id, authority.Status);

        await RequireNpcAuthorityCardAvailable(connection, transaction, device.Player);
        var checkpoint = await ReadNpcAuthorityCheckpoint(connection, transaction, device.Player);
        var world = await Load(connection, transaction, device.Player, false);
        string proof = id.ToString("D");
        if (checkpoint.Revision <= authority.PreparedRevision || checkpoint.Marker != proof ||
            world.State.Town.Jobs.HostedNpcAuthorityId != proof)
            throw new GameError(409, "npc-authority-card-checkpoint-required");
        await using (var enable = Cmd(connection, transaction, """
            UPDATE hosted_npc_authorities SET status='active', activated_at=clock_timestamp(),
              device=$3 WHERE home=$1 AND id=$2
            """, device.Player, id, device.Id))
            await enable.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return new(id, ActiveAuthority);
    }

    private static async Task<(long Revision, string Marker)> ReadNpcAuthorityCheckpoint(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid home)
    {
        await using var command = Cmd(connection, transaction, """
            SELECT raw.revision,raw.save_commit,raw.save_records
            FROM offline_town_checkpoints raw JOIN online_card_heads head ON head.player=raw.player
            WHERE raw.player=$1 AND raw.revision=head.revision AND raw.fingerprint=head.fingerprint
            """, home);
        await using var row = await command.ExecuteReaderAsync();
        if (!await row.ReadAsync()) throw new GameError(409, "town-checkpoint-required");
        var checkpoint = SplitSaveCodec.DecodeCommitted(row.GetFieldValue<byte[]>(1), row.GetFieldValue<byte[][]>(2));
        return (row.GetInt64(0), checkpoint.Town.Jobs.HostedNpcAuthorityId);
    }

    private static async Task RequireNpcAuthorityCardAvailable(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid home)
    {
        await using var read = Cmd(connection, transaction, """
            SELECT EXISTS(SELECT 1 FROM online_travel WHERE player=$1 AND phase<3)
                OR EXISTS(SELECT 1 FROM online_town_closures WHERE player=$1)
                OR EXISTS(SELECT 1 FROM offline_resident_reviews WHERE player=$1)
            """, home);
        if (await read.ExecuteScalarAsync() is true) throw new GameError(409, "npc-authority-card-busy");
    }

    // Called with the home row already locked during console upload. The
    // marker in an uploaded checkpoint cannot take away a live delegation.
    private static async Task VerifyNpcHostedAuthorityUpload(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid home, string marker)
    {
        await using var state = Cmd(connection, transaction, """
            SELECT id,status FROM hosted_npc_authorities WHERE home=$1 AND status<>'released'
            """, home);
        await using var row = await state.ExecuteReaderAsync();
        if (!await row.ReadAsync())
        {
            if (marker.Length != 0) throw new GameError(409, "npc-authority-marker-unknown");
            return;
        }
        bool matches = marker == row.GetGuid(0).ToString("D");
        if (!matches && (marker.Length != 0 || row.GetString(1) == ActiveAuthority))
            throw new GameError(409, "npc-authority-marker-changed");
    }

    internal async Task<HostedNpcAuthorityView> RecallNpcHostedAuthority(DevicePrincipal device, Guid id)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockTown(connection, transaction, device.Player);
        await RequireActiveDevice(connection, transaction, device);
        var authority = await ReadNpcHostedAuthority(connection, transaction, device, id);
        if (authority.Status != ReleasedAuthority)
        {
            await using var revoke = Cmd(connection, transaction, """
                UPDATE hosted_npc_authorities SET status='released',released_at=clock_timestamp()
                WHERE id=$1
                """, id);
            await revoke.ExecuteNonQueryAsync();
            await using var visits = Cmd(connection, transaction, """
                UPDATE hosted_npc_visits SET ended_at=clock_timestamp(),
                  ending_reason=CASE WHEN return_at<=clock_timestamp() THEN 'scheduled' ELSE 'recalled' END
                WHERE authority=$1 AND ended_at IS NULL
                """, id);
            await visits.ExecuteNonQueryAsync();
            var town = (await Load(connection, transaction, device.Player, false)).State;
            if (town.Town.Jobs.ClearHostedNpcAuthority(id.ToString("D")))
                await WriteParts(connection, transaction, device.Player, town, false);
        }
        await transaction.CommitAsync();
        return new(id, ReleasedAuthority);
    }

    private static async Task RecallHostedNpcVisitsForGate(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid town)
    {
        await using var visits = Cmd(connection, transaction, """
            UPDATE hosted_npc_visits SET ended_at=clock_timestamp(),
              ending_reason=CASE WHEN return_at<=clock_timestamp() THEN 'scheduled' ELSE 'gate-closed' END
            WHERE id IN (SELECT id FROM hosted_npc_visits WHERE (home=$1 OR host=$1)
              AND overnight_seat IS NULL AND ended_at IS NULL ORDER BY id FOR UPDATE)
            """, town);
        await visits.ExecuteNonQueryAsync();
    }

    private static async Task RecallHostedNpcVisitsBetween(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid first, Guid second)
    {
        await using var visits = Cmd(connection, transaction, """
            UPDATE hosted_npc_visits SET ended_at=clock_timestamp(),
              ending_reason=CASE WHEN return_at<=clock_timestamp() THEN 'scheduled' ELSE 'access-ended' END
            WHERE ((home=$1 AND host=$2) OR (home=$2 AND host=$1))
              AND overnight_seat IS NULL AND ended_at IS NULL
            """, first, second);
        await visits.ExecuteNonQueryAsync();
        await using var overnight = Cmd(connection, transaction, """
            UPDATE hosted_npc_visits SET gate=NULL WHERE ((home=$1 AND host=$2) OR (home=$2 AND host=$1))
              AND overnight_seat IS NOT NULL AND ended_at IS NULL AND gate IS NOT NULL
            """, first, second);
        await overnight.ExecuteNonQueryAsync();
    }

    internal async Task AdvanceHostedNpcVisits(CancellationToken cancellation)
    {
        var routes = new List<(Guid Home, Guid Host)>(NpcScheduleBatch);
        var notices = new List<(Guid Id, Guid Home, Guid Host)>(NpcScheduleBatch);
        await using (var connection = await source.OpenConnectionAsync(cancellation))
        {
            await using (var returns = Cmd(connection, null, """
                UPDATE hosted_npc_visits v SET ended_at=clock_timestamp(),
                  ending_reason=CASE WHEN v.return_at<=clock_timestamp() THEN 'scheduled' ELSE 'access-ended' END
                WHERE v.id IN (
                  SELECT pending.id FROM hosted_npc_visits pending
                  LEFT JOIN hosted_npc_authorities a ON a.id=pending.authority
                  WHERE pending.ended_at IS NULL AND (pending.return_at<=clock_timestamp() OR pending.overnight_seat IS NULL AND (
                    a.status<>'active'
                    OR NOT EXISTS(SELECT 1 FROM friendly_towns f WHERE f.home=pending.home_town AND f.destination=pending.host_town)
                    OR NOT EXISTS(SELECT 1 FROM friendly_towns f WHERE f.home=pending.host_town AND f.destination=pending.home_town)
                    OR NOT EXISTS(SELECT 1 FROM devices d WHERE d.id=a.device AND d.revoked_at IS NULL)
                    OR NOT EXISTS(SELECT 1 FROM gates g WHERE g.host=pending.host AND g.generation=pending.gate AND g.expires>clock_timestamp())
                    OR EXISTS(SELECT 1 FROM gate_removals r WHERE r.host=pending.host AND r.guest=pending.home)
                    OR EXISTS(SELECT 1 FROM blocks b WHERE (b.blocker=pending.home AND b.blocked=pending.host) OR (b.blocker=pending.host AND b.blocked=pending.home))))
                  ORDER BY pending.id LIMIT 32 FOR UPDATE OF pending SKIP LOCKED)
                """))
                await returns.ExecuteNonQueryAsync(cancellation);
            await using (var pending = Cmd(connection, null, """
                SELECT id,home,host FROM hosted_npc_visits
                WHERE ended_at IS NOT NULL AND return_notified=false ORDER BY ended_at,id LIMIT $1
                """, NpcScheduleBatch))
            await using (var rows = await pending.ExecuteReaderAsync(cancellation))
                while (await rows.ReadAsync(cancellation)) notices.Add((rows.GetGuid(0), rows.GetGuid(1), rows.GetGuid(2)));
            // The departure window belongs to each origin. Filter in the
            // locked transaction after resolving its saved time zone.
            {
                await using var candidates = Cmd(connection, null, """
                WITH origins AS (
                  SELECT a.home,home.town_identity FROM hosted_npc_authorities a
                  JOIN devices d ON d.id=a.device
                  JOIN initial_town_imports home ON home.player=a.home AND home.town_identity=a.town_identity
                  WHERE a.status='active' AND d.revoked_at IS NULL
                    AND NOT EXISTS(SELECT 1 FROM online_town_closures c WHERE c.player=a.home)
                    AND NOT EXISTS(SELECT 1 FROM hosted_npc_visits v WHERE v.home=a.home AND v.ended_at IS NULL)
                    AND NOT EXISTS(SELECT 1 FROM town_review_leases r WHERE r.host=a.home AND r.expires>clock_timestamp())
                  ORDER BY random() LIMIT $1
                )
                SELECT origin.home,route.host FROM origins origin
                CROSS JOIN LATERAL (
                  SELECT g.host FROM gates g JOIN initial_town_imports host ON host.player=g.host
                  WHERE g.host<>origin.home AND g.expires>clock_timestamp()
                    AND EXISTS(SELECT 1 FROM friendly_towns WHERE home=origin.town_identity AND destination=host.town_identity)
                    AND EXISTS(SELECT 1 FROM friendly_towns WHERE home=host.town_identity AND destination=origin.town_identity)
                    AND NOT EXISTS(SELECT 1 FROM online_town_closures c WHERE c.player=g.host)
                    AND NOT EXISTS(SELECT 1 FROM blocks b WHERE (b.blocker=origin.home AND b.blocked=g.host) OR (b.blocker=g.host AND b.blocked=origin.home))
                    AND NOT EXISTS(SELECT 1 FROM gate_removals r WHERE r.host=g.host AND r.guest=origin.home)
                    AND (SELECT count(*) FROM visits v WHERE v.host=g.host AND NOT v.ended AND v.expires>clock_timestamp())
                       + (SELECT count(*) FROM hosted_npc_visits n WHERE n.host=g.host AND n.gate=g.generation
                          AND n.ended_at IS NULL AND n.return_at>clock_timestamp()) < 2
                    AND NOT EXISTS(SELECT 1 FROM town_review_leases r WHERE r.host=g.host AND r.expires>clock_timestamp())
                  ORDER BY random() LIMIT 1
                ) route
                """, NpcScheduleBatch);
                await using var rows = await candidates.ExecuteReaderAsync(cancellation);
                while (await rows.ReadAsync(cancellation)) routes.Add((rows.GetGuid(0), rows.GetGuid(1)));
            }
        }
        foreach (var notice in notices)
            await NotifyHostedNpcReturn(notice.Id, notice.Home, notice.Host, cancellation);
        foreach (var route in routes)
            await ScheduleHostedNpcVisit(route.Home, route.Host, cancellation);
    }

    private async Task NotifyHostedNpcReturn(Guid id, Guid home, Guid host, CancellationToken cancellation)
    {
        await using var connection = await source.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        await LockVisitParticipants(connection, transaction, host, home);
        await using (var record = Cmd(connection, transaction, """
            UPDATE hosted_npc_visits SET return_notified=true
            WHERE id=$1 AND ended_at IS NOT NULL AND return_notified=false
            """, id))
            if (await record.ExecuteNonQueryAsync(cancellation) != 1) return;
        await DeliverTravelPostcards(connection, transaction, id, home, host, cancellation);
        await InvalidateHostedNpcRoster(connection, transaction, home);
        await InvalidateHostedNpcRoster(connection, transaction, host);
        await transaction.CommitAsync(cancellation);
    }

    // Keep the older deployment offset for unbound cards. Once a zone
    // has been selected only its transition table can determine an instant.
    private long NpcLocal(GameState world, long utc) => Zone(world) == 0
        ? utc + HostedNpcUtcOffsetMinutes * 60L : Calendar(world, utc).LocalSeconds;
    private long NpcUtc(GameState world, long local) => Zone(world) == 0
        ? local - HostedNpcUtcOffsetMinutes * 60L : CalendarMath.ToUtc(local, Zone(world));

    private async Task ScheduleHostedNpcVisit(Guid home, Guid host, CancellationToken cancellation)
    {
        await using var connection = await source.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        await LockVisitParticipants(connection, transaction, host, home);
        if (await ReviewActive(connection, transaction, home) || await ReviewActive(connection, transaction, host)) return;
        long utc = UnixNow();
        var homeWorld = (await Load(connection, transaction, home, false)).State;
        long now = NpcLocal(homeWorld, utc);
        int day = CalendarMath.Day(now);
        if (now % 86400 is < 28800 or >= 57600 || day < homeWorld.Town.Day) return;
        Guid authority, gate;
        string homeTown, hostTown;
        await using (var current = Cmd(connection, transaction, """
            SELECT a.id,g.generation,origin.town_identity,destination.town_identity FROM hosted_npc_authorities a
            JOIN devices d ON d.id=a.device
            JOIN gates g ON g.host=$1 AND g.expires>clock_timestamp()
            JOIN initial_town_imports origin ON origin.player=a.home AND origin.town_identity=a.town_identity
            JOIN initial_town_imports destination ON destination.player=g.host
            WHERE a.home=$2 AND a.status='active' AND d.revoked_at IS NULL
              AND NOT EXISTS(SELECT 1 FROM online_town_closures c WHERE c.player=$1 OR c.player=$2)
              AND NOT EXISTS(SELECT 1 FROM hosted_npc_visits v WHERE v.home=a.home AND v.ended_at IS NULL)
              AND NOT EXISTS(SELECT 1 FROM hosted_npc_visit_decisions v WHERE v.home=$2 AND v.host=$1 AND v.home_town=origin.town_identity AND v.host_town=destination.town_identity AND v.visit_day=$3)
              AND
            """ + "\n" + OpenGateAccess + " AND " + MutualTowns, host, home, day))
        await using (var row = await current.ExecuteReaderAsync(cancellation))
        {
            if (!await row.ReadAsync(cancellation)) return;
            authority = row.GetGuid(0); gate = row.GetGuid(1);
            homeTown = row.GetString(2); hostTown = row.GetString(3);
        }
        var hostWorld = (await Load(connection, transaction, host, false)).State;
        int capacity = hostWorld.NpcVisitSeatLimit(NpcLocal(hostWorld, utc));
        int taken = await HostedGuestCount(connection, transaction, host);
        if (taken >= capacity || homeWorld.Town.Jobs.HostedNpcAuthorityId != authority.ToString("D")) return;
        int busyResidents = await HostedNpcJobCommitments(connection, transaction, home, homeWorld, utc);
        bool considered = homeWorld.Town.Jobs.ConsiderHostedSightseeing(homeWorld, hostWorld, now, busyResidents, out var planned);
        await using (var decision = Cmd(connection, transaction, """
            INSERT INTO hosted_npc_visit_decisions(home,host,home_town,host_town,visit_day) VALUES($1,$2,$3,$4,$5)
            ON CONFLICT DO NOTHING
            """, home, host, homeTown, hostTown, day))
            await decision.ExecuteNonQueryAsync(cancellation);
        if (considered)
            await WriteParts(connection, transaction, home, homeWorld, false);
        if (planned != null)
        {
            var guest = planned.Guest;
            Guid id = Guid.NewGuid();
            await using var arrival = Cmd(connection, transaction, """
                INSERT INTO hosted_npc_visits(id,home,host,authority,gate,home_town,host_town,npc_slot,npc_town,npc_serial,
                  name,catchphrase,species,outfit,departure,return_at,postcard_scene)
                VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,to_timestamp($15),to_timestamp($16),$17)
                """, id, home, host, authority, gate, homeTown, hostTown, guest.Slot, Hex(guest.Identity.Town),
                Hex(guest.Identity.Serial), guest.Name, guest.Catchphrase, guest.Species, guest.Outfit,
                (double)utc, (double)NpcUtc(homeWorld, planned.ReturnAt), CapturePostcardScene(hostWorld));
            await arrival.ExecuteNonQueryAsync(cancellation);
            await InvalidateHostedNpcRoster(connection, transaction, home);
            await InvalidateHostedNpcRoster(connection, transaction, host);
        }
        await transaction.CommitAsync(cancellation);
    }

    private static async Task<int> HostedNpcJobCommitments(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid home, GameState world, long now)
    {
        int occupied = 0;
        await using var read = Cmd(connection, transaction, """
            SELECT DISTINCT requester,target,requester_identity,target_identity FROM hosted_jobs
            WHERE host=$1 AND phase BETWEEN 1 AND 4 AND (due>=$2 OR parcel_pocket>=0)
            """, home, now);
        await using var rows = await read.ExecuteReaderAsync();
        while (await rows.ReadAsync())
        {
            for (int i = 0; i < 2; i++)
            {
                int slot = rows.GetInt32(i);
                if ((uint)slot >= Town.LocalResidentCount) continue;
                if (rows.IsDBNull(i + 2) || rows.GetString(i + 2) == JobKey(world.Town.Jobs.Npc(slot)))
                    occupied |= 1 << slot;
            }
        }
        return occupied;
    }

    private static async Task InvalidateHostedNpcRoster(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid town)
    {
        await using var hosted = Cmd(connection, transaction, "SELECT EXISTS(SELECT 1 FROM hosted_towns WHERE host=$1)", town);
        if (await hosted.ExecuteScalarAsync() is true)
            await AppendHostedEvent(connection, transaction, town, null, 1, null, [1]);
    }

    private static string Hex(ulong value) => value.ToString("X16", CultureInfo.InvariantCulture);

    private static async Task<int> HostedGuestCount(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid host)
    {
        await using var command = Cmd(connection, transaction, """
            SELECT (SELECT count(*) FROM visits WHERE host=$1 AND NOT ended AND expires>clock_timestamp())
                 + (SELECT count(*) FROM hosted_npc_visits n JOIN gates g ON g.host=n.host AND g.generation=n.gate
                    WHERE n.host=$1 AND n.ended_at IS NULL AND n.return_at>clock_timestamp())
            """, host);
        return checked((int)(long)(await command.ExecuteScalarAsync())!);
    }

    internal async Task<HostedNpcVisitRoster> ListHostedNpcVisits(DevicePrincipal device, Guid host)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await RequireActiveDevice(connection, transaction, device);
        if (host == device.Player) await RequireManagedGateOwner(connection, transaction, device);
        else await CheckVisit(connection, transaction, device.Player, host);
        var result = await ReadHostedNpcVisitors(connection, transaction, host);
        await transaction.CommitAsync();
        return host == device.Player ? result : result with { Away = null };
    }

    private static async Task<HostedNpcVisitRoster> HydrateHostedNpcRoster(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid host, GameState world, long? utc = null)
    {
        var roster = await ReadHostedNpcVisitors(connection, transaction, host);
        var guests = new SavedVisitor[roster.Visitors.Length];
        for (int i = 0; i < guests.Length; i++)
        {
            var guest = roster.Visitors[i];
            guests[i] = new SavedVisitor(ParseHex(guest.HomeTown), guest.Slot, Identity(guest),
                guest.Name, guest.Catchphrase, guest.Species, guest.Outfit);
        }
        world.AdvanceNpcVisitClock(Calendar(world, utc ?? UnixNow()).LocalSeconds);
        int overnight = await ReadGuestNpcAbsences(connection, transaction, host, world);
        world.SetHostedNpcVisitors(guests, roster.Away is { } outbound ? Identity(outbound) : default,
            roster.HumanGuests, overnightResidents: overnight);
        foreach (var guest in roster.Visitors)
        {
            int slot = HostedNpcSlot(world, Identity(guest));
            if (slot < 0 || guest.ActorPose is not { Length: 9 } pose ||
                !BuildingWorld.CanVisitPublicSpace(pose[0]) || pose[4] >= 0 && pose[4] is not (7 or 8)) continue;
            var actor = world.Town.NpcAt(slot);
            actor.Space = pose[0]; actor.PosX = pose[1] / 65536f; actor.PosZ = pose[2] / 65536f;
            actor.X = (int)actor.PosX; actor.Z = (int)actor.PosZ; actor.Yaw = pose[3] / 65536f;
            actor.JourneyBuilding = pose[4]; actor.JourneyPhase = pose[5]; actor.Dwell = pose[6];
            actor.JourneyNextX = pose[7]; actor.JourneyNextZ = pose[8];
        }
        return roster;
    }

    private static async Task StoreHostedNpcPoses(NpgsqlConnection connection, NpgsqlTransaction transaction,
        GameState world, HostedNpcVisitRoster roster, CancellationToken cancellation)
    {
        foreach (var guest in roster.Visitors)
        {
            int slot = HostedNpcSlot(world, Identity(guest));
            if (slot < 0) continue;
            var actor = world.Town.NpcAt(slot);
            int[] pose = [actor.Space, (int)(actor.PosX * 65536), (int)(actor.PosZ * 65536), (int)(actor.Yaw * 65536),
                actor.JourneyBuilding, actor.JourneyPhase, actor.Dwell, actor.JourneyNextX, actor.JourneyNextZ];
            await using var update = Cmd(connection, transaction,
                "UPDATE hosted_npc_visits SET actor_pose=$2 WHERE id=$1 AND ended_at IS NULL", guest.Id, pose);
            await update.ExecuteNonQueryAsync(cancellation);
        }
    }

    private static int HostedNpcSlot(GameState world, JobIdentity identity)
    {
        for (int slot = Town.LocalResidentCount; slot < Town.NpcActorCount; slot++)
            if (world.NpcVisitor(slot)?.Identity == identity) return slot;
        return -1;
    }

    private static JobIdentity Identity(HostedNpcVisitorView guest) =>
        new(ParseHex(guest.NpcTown), ParseHex(guest.NpcSerial));

    private static ulong ParseHex(string value) => ulong.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static async Task<HostedNpcVisitRoster> ReadHostedNpcVisitors(NpgsqlConnection connection,
        NpgsqlTransaction? transaction, Guid host)
    {
        await using var command = Cmd(connection, transaction, """
            SELECT seats.humans,guest.* FROM (
                SELECT count(*) AS humans FROM visits WHERE host=$1 AND NOT ended AND expires>clock_timestamp()
            ) seats LEFT JOIN LATERAL (
                SELECT v.id,v.home,v.host,v.home_town,v.npc_slot,v.npc_town,v.npc_serial,v.name,v.catchphrase,v.species,v.outfit,
                  extract(epoch FROM v.departure)::bigint AS departure,extract(epoch FROM v.return_at)::bigint,v.actor_pose
                FROM hosted_npc_visits v LEFT JOIN hosted_npc_authorities a ON a.id=v.authority
                LEFT JOIN devices d ON d.id=a.device
                JOIN gates g ON g.host=v.host AND g.generation=v.gate AND g.expires>clock_timestamp()
                JOIN initial_town_imports origin ON origin.player=v.home AND origin.town_identity=v.home_town
                JOIN initial_town_imports destination ON destination.player=v.host AND destination.town_identity=v.host_town
                WHERE (v.host=$1 OR v.home=$1 AND v.overnight_seat IS NULL)
                  AND v.ended_at IS NULL AND v.return_at>clock_timestamp()
                  AND (v.overnight_seat IS NOT NULL OR a.status='active' AND d.id IS NOT NULL AND d.revoked_at IS NULL)
                  AND NOT EXISTS(SELECT 1 FROM blocks b WHERE (b.blocker=v.home AND b.blocked=v.host) OR (b.blocker=v.host AND b.blocked=v.home))
                  AND NOT EXISTS(SELECT 1 FROM gate_removals r WHERE r.host=v.host AND r.guest=v.home)
                ORDER BY v.departure,v.id LIMIT 3
            ) guest ON true ORDER BY guest.departure,guest.id
            """, host);
        await using var rows = await command.ExecuteReaderAsync();
        int humans = 0;
        var guests = new List<HostedNpcVisitorView>(Town.VisitorCount);
        HostedNpcVisitorView? away = null;
        while (await rows.ReadAsync())
        {
            humans = checked((int)rows.GetInt64(0));
            if (rows.IsDBNull(1)) continue;
            var view = new HostedNpcVisitorView(rows.GetGuid(1), rows.GetGuid(2), rows.GetGuid(3), rows.GetString(4),
                rows.GetInt32(5),rows.GetString(6),rows.GetString(7),rows.GetString(8),rows.GetString(9),
                rows.GetInt32(10),rows.GetInt32(11),rows.GetInt64(12),rows.GetInt64(13))
            { ActorPose = rows.IsDBNull(14) ? null : rows.GetFieldValue<int[]>(14) };
            if (view.Host == host) guests.Add(view); else away = view;
        }
        return new(guests.ToArray(), away, humans);
    }
}
