using AnimalTown;
using Npgsql;

sealed partial class GameDatabase
{
    static bool ValidCardSerial(string? serial) =>
        serial is { Length: 16 } && serial.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    async Task<bool> IsCheckpointCardMismatch(NpgsqlConnection connection, NpgsqlTransaction transaction,
        DevicePrincipal device, CheckpointCardBinding? card, CancellationToken cancellation)
    {
        if (card != null && (!ValidCardSerial(card.CurrentContainer) || !ValidCardSerial(card.SavedContainer) ||
            !Town.ValidTownLinkCode(card.LinkCode)))
            throw new GameError(400, "invalid-town-card-binding");

        await using var query = Cmd(connection,transaction,
            "SELECT town_identity,card_container,town_link_code FROM initial_town_imports WHERE player=$1",device.Player);
        await using var row = await query.ExecuteReaderAsync(cancellation);
        if (!await row.ReadAsync(cancellation))
            return card != null && card.CurrentContainer != card.SavedContainer;
        if (row.GetString(0) != device.Town)
            throw new GameError(403, "device-town-mismatch");
        if (row.IsDBNull(1))
            return card != null && card.CurrentContainer != card.SavedContainer;
        if (card == null)
            throw new GameError(409, "town-card-binding-required");
        if (row.GetString(2) != card.LinkCode)
            throw new GameError(409, "town-link-code-mismatch");

        return row.GetString(1) != card.CurrentContainer || card.CurrentContainer != card.SavedContainer;
    }

    public async Task<object> CheckpointBindingStatus(DevicePrincipal device, CheckpointCardBinding card,
        CancellationToken cancellation)
    {
        await using var connection = await source.OpenConnectionAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        await LockTown(connection,transaction,device.Player);
        await RequireActiveDevice(connection,transaction,device);
        bool mismatch = await IsCheckpointCardMismatch(connection,transaction,device,card,cancellation);
        await EnsureOnlineCardHead(connection,transaction,device.Player);
        await using var head = Cmd(connection,transaction,"SELECT revision FROM online_card_heads WHERE player=$1",device.Player);
        long revision = await head.ExecuteScalarAsync(cancellation) is long value ? value : 0;
        await transaction.CommitAsync(cancellation);
        return new { mismatch, revision };
    }

    async Task<InitialTownReceipt> ReplaceCardCheckpoint(NpgsqlConnection connection,NpgsqlTransaction transaction,
        DevicePrincipal device,long parent,ParsedInitialTown upload,CancellationToken cancellation)
    {
        await RequireAuditCheckpointPublished(connection,transaction,device);
        await using (var head = Cmd(connection,transaction,"SELECT revision FROM online_card_heads WHERE player=$1",device.Player))
            if (await head.ExecuteScalarAsync(cancellation) is not long actual || actual != parent)
                throw new GameError(409,"card-lineage-changed");

        // Guests and pending returns must finish against their original town.
        await using (var pending = Cmd(connection,transaction,"""
            SELECT EXISTS(SELECT 1 FROM online_travel WHERE (player=$1 OR host=$1) AND phase<3)
                OR EXISTS(SELECT 1 FROM visits WHERE (host=$1 OR guest=$1) AND NOT ended AND expires>clock_timestamp())
                OR EXISTS(SELECT 1 FROM town_review_leases WHERE host=$1 AND expires>clock_timestamp())
                OR EXISTS(SELECT 1 FROM guest_placements WHERE host=$1)
                OR EXISTS(SELECT 1 FROM hosted_ground_removals WHERE host=$1)
                OR EXISTS(SELECT 1 FROM hosted_mail WHERE (host=$1 OR sender=$1) AND NOT replied)
                OR EXISTS(SELECT 1 FROM hosted_jobs WHERE host=$1 AND parcel_pocket>=0)
                OR EXISTS(SELECT 1 FROM hosted_npc_authorities WHERE home=$1 AND status='active')
            """,device.Player))
            if (await pending.ExecuteScalarAsync(cancellation) is true)
                throw new GameError(409,"town-card-replacement-pending");

        if (upload.State.Town.Jobs.HasUnsettledNpcVisits || upload.State.Town.Jobs.HostedNpcAuthorityId.Length != 0)
            throw new GameError(409,"town-card-replacement-pending");

        await using (var close = Cmd(connection,transaction,"DELETE FROM gates WHERE host=$1",device.Player))
            await close.ExecuteNonQueryAsync(cancellation);
        await RecallHostedNpcVisitsForGate(connection,transaction,device.Player);
        await using (var reset = Cmd(connection,transaction,"""
            UPDATE hosted_jobs SET phase=7,version=version+1 WHERE host=$1 AND phase<=3;
            DELETE FROM online_town_closures WHERE player=$1;
            DELETE FROM hosted_ground_changes WHERE host=$1;
            DELETE FROM online_audit_checkpoints WHERE player=$1 AND published;
            """,device.Player))
            await reset.ExecuteNonQueryAsync(cancellation);

        // Replace the canonical state and its acknowledged save in one transaction
        // without using the offline merge or retiring the identity.
        await AcceptOfflineCheckpoint(connection,transaction,device.Player,parent,upload,cancellation);
        return new(device.Town,checked(parent+1));
    }
}
