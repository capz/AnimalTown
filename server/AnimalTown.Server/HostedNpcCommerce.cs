using AnimalTown;
using Npgsql;

sealed partial class GameDatabase
{
    private sealed record HostedNpcExchange(Guid Id, Guid Home, GameState Archive, HostedNpcCommerce Activity, int[]? Before);

    private static async Task<Guid[]> FindHostedNpcCommerceHomes(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid host, CancellationToken stop)
    {
        await using var command = Cmd(connection, transaction, """
            SELECT home FROM hosted_npc_visits WHERE host=$1 AND overnight_seat IS NULL
              AND ended_at IS NULL AND return_at>clock_timestamp()
            """, host);
        await using var rows = await command.ExecuteReaderAsync(stop);
        var homes = new List<Guid>(Town.VisitorCount);
        while (await rows.ReadAsync(stop)) homes.Add(rows.GetGuid(0));
        return homes.ToArray();
    }

    private async Task<(HostedNpcCommerce?[]? Actors, List<HostedNpcExchange>? Visits)> LoadHostedNpcCommerce(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid host, GameState world,
        HostedNpcVisitRoster roster, Guid[] lockedHomes, uint epoch, CancellationToken stop)
    {
        if (lockedHomes.Length == 0) return default;
        Guid[] connected = LiveTransport?.ConnectedActors(host, epoch) ?? [];
        if (connected.Length == 0) return default;
        await using (var presence = Cmd(connection, transaction, """
            SELECT EXISTS (
                SELECT 1 FROM hosted_actors a JOIN devices d ON d.id=a.device AND d.player=a.player
                WHERE a.host=$1 AND a.connection=ANY($2) AND a.expires>clock_timestamp()
                  AND d.generation=a.generation AND d.revoked_at IS NULL AND d.access_expires>clock_timestamp()
                  AND (a.player=$1 OR EXISTS (
                    SELECT 1 FROM visits v WHERE v.id=a.visit AND v.host=$1 AND v.guest=a.player
                      AND NOT v.ended AND v.expires>clock_timestamp()
                      AND NOT EXISTS(SELECT 1 FROM blocks b WHERE (b.blocker=$1 AND b.blocked=a.player) OR (b.blocker=a.player AND b.blocked=$1))))
            )
            """, host, connected))
            if (await presence.ExecuteScalarAsync(stop) is not true) return default;
        var actors = new HostedNpcCommerce?[Town.NpcActorCount];
        var visits = new List<HostedNpcExchange>(Town.VisitorCount);
        foreach (var visitor in roster.Visitors.OrderBy(visitor => visitor.Id))
        {
            int slot = HostedNpcSlot(world, Identity(visitor));
            if (slot < 0 || !lockedHomes.Contains(visitor.Home) || await ReviewActive(connection, transaction, visitor.Home)) continue;
            int[]? before;
            await using (var command = Cmd(connection, transaction, """
                SELECT commerce_progress FROM hosted_npc_visits
                WHERE id=$1 AND overnight_seat IS NULL AND ended_at IS NULL
                  AND departure<=clock_timestamp() AND return_at>clock_timestamp() FOR UPDATE
                """, visitor.Id))
            await using (var row = await command.ExecuteReaderAsync(stop))
            {
                if (!await row.ReadAsync(stop)) continue;
                before = row.IsDBNull(0) ? null : row.GetFieldValue<int[]>(0);
            }
            var archive = (await Load(connection, transaction, visitor.Home, false)).State;
            var guest = world.NpcVisitor(slot)!.Value;
            if (archive.Town.Jobs.TownId != guest.TownId || archive.Town.Jobs.Npc(guest.Slot) != guest.Identity) continue;
            var activity = new HostedNpcCommerce(archive, world.Town.Jobs.TownId, guest, visitor.Departure, before);
            actors[slot] = activity;
            visits.Add(new(visitor.Id, visitor.Home, archive, activity, before));
        }
        return (actors, visits);
    }

    private static async Task SaveHostedNpcCommerce(NpgsqlConnection connection, NpgsqlTransaction transaction,
        List<HostedNpcExchange>? visits, CancellationToken stop)
    {
        if (visits is null) return;
        foreach (var visit in visits)
        {
            if (visit.Activity.ApplyToHome())
            {
                visit.Archive.Sequence = checked(visit.Archive.Sequence + 1);
                await WriteParts(connection, transaction, visit.Home, visit.Archive, false);
            }
            int[] progress = visit.Activity.Progress();
            if (visit.Before != null && visit.Before.AsSpan().SequenceEqual(progress)) continue;
            await using var update = Cmd(connection, transaction,
                "UPDATE hosted_npc_visits SET commerce_progress=$2 WHERE id=$1", visit.Id, progress);
            await update.ExecuteNonQueryAsync(stop);
        }
    }
}
