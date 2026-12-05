using AnimalTown;
using Npgsql;

sealed partial class GameDatabase
{
    // Only cells actually changed by a hosted tool participate in this merge.
    // Canonical shop/NPC clocks and independent offline landscaping cannot
    // overwrite each other. Keep contested cells on their current lineage.
    static async Task MergeHostedGround(NpgsqlConnection c, NpgsqlTransaction t, Guid host, GameState local,
        GameState baseline, GameState online)
    {
        await using var read = Cmd(c, t, "SELECT cell FROM hosted_ground_changes WHERE host=$1 ORDER BY cell", host);
        await using var rows = await read.ExecuteReaderAsync();
        while (await rows.ReadAsync())
        {
            int cell = rows.GetInt32(0), x = cell % Town.Width, z = cell / Town.Width;
            int beforeIndex = baseline.Town.FindGround(x, z), afterIndex = online.Town.FindGround(x, z);
            GroundItem? before = beforeIndex < 0 ? null : baseline.Town.Ground[beforeIndex];
            GroundItem? after = afterIndex < 0 ? null : online.Town.Ground[afterIndex];
            if (before is null ? after is null : GroundMatches(after, GroundSignature(before))) continue;
            int localIndex = local.Town.FindGround(x, z);
            if (before is null ? localIndex >= 0 : localIndex < 0 || !GroundMatches(local.Town.Ground[localIndex], GroundSignature(before)))
                throw new GameError(409, "offline-ground-conflict");
            if (localIndex >= 0) local.Town.RemoveGround(localIndex);
            if (after is null) continue;
            if (local.AnyGardenContains(x, z) || !local.CanWalk(x + .5f, z + .5f, 0) ||
                !local.Town.AddGround(after.Item, x, z, after.Kind, after.Day, after.Wrapped))
                throw new GameError(409, "offline-ground-conflict");
            local.Town.Ground[local.Town.GroundCount - 1].Owner = after.Owner;
        }
        local.Town.NotifyObjectsChanged();
    }
}
