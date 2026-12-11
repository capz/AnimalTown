using System.Security.Cryptography;
using System.Text.Json;
using AnimalTown;
using AnimalTown.Online;
using Npgsql;

sealed record AuditKobanClaim(Guid Id, long Revision, int Index, int Item);

static class AuditKobanRoutes
{
    static DevicePrincipal Device(HttpContext context) => (DevicePrincipal)context.Items["device"]!;

    internal static void MapAuditKoban(this WebApplication app, GameDatabase db)
    {
        app.MapGet("/v1/review/{lease:guid}/koban", (HttpContext context, Guid lease, int? offset, long? revision) =>
            db.ListAuditKoban(Device(context), lease, offset ?? 0, revision)).WithMetadata(ApiAccess.DeviceOnly);
        app.MapPost("/v1/review/{lease:guid}/koban/ops", (HttpContext context, Guid lease, AuditKobanClaim claim) =>
            db.ClaimAuditKoban(Device(context), lease, claim)).WithMetadata(ApiAccess.DeviceOnly);
    }
}

sealed partial class GameDatabase
{
    const int AuditKobanPageSize = 3;

    static async Task<bool> WaitingForResidentSettlement(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid host)
    {
        await using var read = Cmd(connection, transaction,
            "SELECT EXISTS (SELECT 1 FROM offline_resident_reviews WHERE player=$1)", host);
        return await read.ExecuteScalarAsync() is true;
    }

    async Task<(GameState Town, long Revision, ResidentReview? Review)> AuditKobanCandidate(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid host, GameState hosted, long revision)
    {
        if (!await WaitingForResidentSettlement(connection, transaction, host))
            return (hosted, revision, null);

        // Claim into the staged local profile. Editing hosted pockets before
        // the three-way merge would turn this into an unrelated offline fork.
        var review = await ReadResidentReview(connection, transaction, host);
        var candidate = review.State();
        RequireLocalPlayer(candidate);
        OnlineTownMerge.ExposeNewDeletedCustody(candidate, await ResidentBaseline(connection, transaction, host, review));
        return (candidate, review.Version, review);
    }

    static async Task<ResidentReview> SaveResidentKobanCandidate(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid host, ResidentReview review, GameState candidate)
    {
        byte[][] records = SplitSaveCodec.Encode(candidate);
        byte[] commit = SplitSaveCodec.EncodeCommit(candidate, records);
        string fingerprint = Convert.ToHexString(SHA256.HashData(CheckpointEnvelope(commit, records)));
        await using var update = Cmd(connection, transaction, """
            UPDATE offline_resident_reviews SET save_commit=$4,save_records=$5,fingerprint=$6,version=version+1
            WHERE player=$1 AND id=$2 AND version=$3
            """, host, review.Id, review.Version, commit, records, fingerprint);
        if (await update.ExecuteNonQueryAsync() != 1)
            throw new GameError(409, "resident-review-changed");
        return review with { Commit = commit, Records = records, Fingerprint = fingerprint, Version = checked(review.Version + 1) };
    }

    public async Task<object> ListAuditKoban(DevicePrincipal device, Guid lease, int offset, long? revision)
    {
        if (offset < 0 || revision is < 0)
            throw new GameError(400, "invalid-koban-reclaim-page");
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockTown(connection, transaction, device.Player);
        await RequireActiveDevice(connection, transaction, device);
        var (hosted, hostedRevision) = await Load(connection, transaction, device.Player, false);
        await RequirePlacementLease(connection, transaction, device, lease, ReviewDeviceVillager(hosted, device));
        var (town, version, _) = await AuditKobanCandidate(connection, transaction, device.Player, hosted, hostedRevision);
        if (revision.HasValue && revision.Value != version)
            throw new GameError(409, "koban-reclaim-changed");
        if (offset > town.Town.GroundCount)
            throw new GameError(400, "invalid-koban-reclaim-page");

        var entries = new List<object>(AuditKobanPageSize);
        int? next = null;
        // Only physical ground custody frees space needed for a displaced object.
        // A compact index identifies an item only at the given town revision.
        for (int index = offset; index < town.Town.GroundCount; index++)
        {
            int item = town.Town.LostAndFound.ItemAt(index);
            if (item == 0) continue;
            if (entries.Count == AuditKobanPageSize)
            {
                next = index;
                break;
            }
            entries.Add(new { index, item });
        }
        await transaction.CommitAsync();
        return new { revision = version, entries, next, pocketAvailable = town.FreeSlot() >= 0 };
    }

    public async Task<object> ClaimAuditKoban(DevicePrincipal device, Guid lease, AuditKobanClaim claim)
    {
        if (claim.Id == Guid.Empty || claim.Revision < 0 || claim.Index < 0 || !Catalog.Valid(claim.Item))
            throw new GameError(400, "invalid-koban-reclaim");

        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockTown(connection, transaction, device.Player);
        await RequireActiveDevice(connection, transaction, device);
        var (hosted, hostedRevision) = await Load(connection, transaction, device.Player, false);
        string resident = ReviewDeviceVillager(hosted, device);
        string fingerprint = Hash("audit-koban:" + resident + ":" + JsonSerializer.Serialize(claim));
        if (await ReadPlacementReceipt(connection, transaction, device.Player, claim.Id, fingerprint) is JsonElement receipt)
            return receipt;

        await RequirePlacementLease(connection, transaction, device, lease, resident);
        await RequireAuditCheckpointPublished(connection, transaction, device);
        var (town, revision, residentReview) = await AuditKobanCandidate(connection, transaction, device.Player, hosted, hostedRevision);
        if (claim.Revision != revision || claim.Index >= town.Town.GroundCount ||
            town.Town.LostAndFound.ItemAt(claim.Index) != claim.Item)
            throw new GameError(409, "koban-reclaim-changed");
        if (town.FreeSlot() < 0)
            throw new GameError(409, "koban-pockets-full");
        if (!TownItemActions.ClaimLost(town, town, TownItemActor.LocalResident(town), claim.Index))
            throw new GameError(409, "koban-reclaim-unavailable");

        var checkpoint = town;
        if (residentReview is null)
        {
            await Save(connection, transaction, device.Player, town);
            await using var active = Cmd(connection, transaction, "SELECT EXISTS(SELECT 1 FROM hosted_towns WHERE host=$1)", device.Player);
            if (await active.ExecuteScalarAsync() is true)
            {
                await AppendHostedEvent(connection, transaction, device.Player, null, 1, device.Player, [1]);
                await AppendHostedEvent(connection, transaction, device.Player, device.Player, 2, device.Player, InventoryPacket(town, revision + 1));
            }
        }
        else
        {
            var updated = await SaveResidentKobanCandidate(connection, transaction, device.Player, residentReview, town);
            checkpoint = await ResidentAuditCandidate(connection, transaction, device.Player, updated, hosted);
        }
        await StageAuditCheckpoint(connection, transaction, device, lease, checkpoint,
            required:true, fromResidentReview:residentReview is not null);
        var result = new { revision = revision + 1, item = claim.Item };
        await WritePlacementReceipt(connection, transaction, device.Player, claim.Id, fingerprint, result);
        await RequirePlacementLease(connection, transaction, device, lease, resident);
        await transaction.CommitAsync();
        return result;
    }
}
