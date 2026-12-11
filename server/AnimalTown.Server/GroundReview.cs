using System.Text.Json;
using AnimalTown;
using Npgsql;

sealed record GroundReviewOperation(Guid Id, Guid Removal, bool Approve);

sealed partial class GameDatabase
{
    static int[] GroundSignature(GroundItem ground) => [ground.Item, ground.Owner, ground.Day, ground.PackedKind];

    static bool GroundMatches(GroundItem? ground, int[] signature)
        => ground is not null && ground.Item == signature[0] && ground.Owner == signature[1] &&
            ground.Day == signature[2] && ground.PackedKind == signature[3];

    static async Task StageGroundRemoval(NpgsqlConnection c, NpgsqlTransaction t, HostedAuthority authority,
        GameState guest, GroundItem ground)
    {
        await using (var pending = Cmd(c, t, "SELECT count(*) FROM hosted_ground_removals WHERE host=$1", authority.Host))
            if ((long)(await pending.ExecuteScalarAsync())! >= PendingGroundRemovalLimit)
                throw new GameError(409, "ground-review-full");
        await using var stage = Cmd(c, t, """
            INSERT INTO hosted_ground_removals(host,id,guest,villager,cell,before) VALUES($1,$2,$3,$4,$5,$6)
            ON CONFLICT(host,cell) DO NOTHING
            """, authority.Host, Guid.NewGuid(), authority.Player, ReviewDeviceVillager(guest, authority.Device),
            ground.Z * Town.Width + ground.X, GroundSignature(ground));
        if (await stage.ExecuteNonQueryAsync() != 1) throw new GameError(409, "ground-removal-already-requested");
    }

    public async Task<object> ListGroundReview(DevicePrincipal device, Guid lease)
    {
        await using var c = await source.OpenConnectionAsync();
        await using var t = await c.BeginTransactionAsync();
        await LockTown(c, t, device.Player);
        await RequireActiveDevice(c, t, device);
        var town = (await Load(c, t, device.Player, false)).State;
        await RequirePlacementLease(c, t, device, lease, ReviewDeviceVillager(town, device));
        object? entry = null;
        await using (var read = Cmd(c, t, """
            SELECT r.id,p.name,r.cell,r.before FROM hosted_ground_removals r
            JOIN players p ON p.id=r.guest WHERE r.host=$1 ORDER BY r.id LIMIT 1
            """, device.Player))
        await using (var row = await read.ExecuteReaderAsync())
        {
            if (await row.ReadAsync())
            {
                int cell = row.GetInt32(2), x = cell % Town.Width, z = cell / Town.Width;
                int[] before = row.GetFieldValue<int[]>(3);
                int index = town.Town.FindGround(x, z);
                entry = new { id = row.GetGuid(0), villager = row.GetString(1), x, z, item = before[0],
                    kind = before[3] & 7, available = index >= 0 && !town.AnyGardenContains(x, z) &&
                        GroundMatches(town.Town.Ground[index], before) };
            }
        }
        await t.CommitAsync();
        return new { entry };
    }

    public async Task<object> DecideGroundReview(DevicePrincipal device, Guid lease, GroundReviewOperation op)
    {
        if (op.Id == Guid.Empty || op.Removal == Guid.Empty) throw new GameError(400, "invalid-ground-review-operation");
        Guid host = device.Player;
        await using var c = await source.OpenConnectionAsync();
        await using var t = await c.BeginTransactionAsync();
        await LockTown(c, t, host);
        await RequireActiveDevice(c, t, device);
        var (town, revision) = await Load(c, t, host, false);
        string villager = ReviewDeviceVillager(town, device);
        string fingerprint = Hash("ground-review:" + villager + ":" + JsonSerializer.Serialize(op));
        if (await ReadPlacementReceipt(c, t, host, op.Id, fingerprint) is JsonElement receipt) return receipt;
        await RequirePlacementLease(c, t, device, lease, villager);
        await RequireAuditCheckpointPublished(c, t, device);
        await RequireTownGroundWritable(c, t, host);
        int cell;
        int[] before;
        await using (var selected = Cmd(c, t, "SELECT cell,before FROM hosted_ground_removals WHERE host=$1 AND id=$2", host, op.Removal))
        await using (var row = await selected.ExecuteReaderAsync())
        {
            if (!await row.ReadAsync()) throw new GameError(404, "ground-removal-not-found");
            cell = row.GetInt32(0);
            before = row.GetFieldValue<int[]>(1);
        }
        if (op.Approve)
        {
            int x = cell % Town.Width, z = cell / Town.Width;
            int index = town.Town.FindGround(x, z);
            if (index < 0 || !GroundMatches(town.Town.Ground[index], before) || town.AnyGardenContains(x, z) ||
                !TownItemActions.RemoveGround(town, town, TownItemActor.LocalResident(town), index, keepRecovery: true))
                throw new GameError(409, "ground-removal-changed");
            await MarkHostedGroundChange(c, t, host, x, z);
            await Save(c, t, host, town);
            await using var hosted = Cmd(c, t, "SELECT EXISTS(SELECT 1 FROM hosted_towns WHERE host=$1)", host);
            if (await hosted.ExecuteScalarAsync() is true) await AppendHostedEvent(c, t, host, null, 1, host, [1]);
        }
        await using (var delete = Cmd(c, t, "DELETE FROM hosted_ground_removals WHERE host=$1 AND id=$2", host, op.Removal))
            await delete.ExecuteNonQueryAsync();
        await StageAuditCheckpoint(c, t, device, lease, town);
        var result = new { removal = op.Removal, approved = op.Approve, revision = op.Approve ? revision + 1 : revision };
        await WritePlacementReceipt(c, t, host, op.Id, fingerprint, result);
        await RequirePlacementLease(c, t, device, lease, villager);
        await t.CommitAsync();
        return result;
    }
}
