using System.Security.Cryptography;
using AnimalTown;
using Npgsql;

static class AuditCheckpointRoutes
{
    internal static void MapAuditCheckpoints(this WebApplication app, GameDatabase database)
    {
        static DevicePrincipal Device(HttpContext context) => (DevicePrincipal)context.Items["device"]!;
        var routes = app.MapGroup("/v1/online/audit/{id:guid}").WithMetadata(ApiAccess.DeviceOnly);
        routes.MapGet("/checkpoint", async (HttpContext context, Guid id, int offset, int count) =>
            Results.Bytes(await database.ReadAuditCheckpoint(Device(context), id, offset, count), "application/octet-stream"));
        routes.MapPost("/published", (HttpContext context, Guid id, OnlinePublicationAck ack) =>
            database.AcknowledgeAuditCheckpoint(Device(context), id, ack));
    }
}

sealed partial class GameDatabase
{
    sealed record AuditCheckpointStatus(Guid Id, int Length, string Sha256, int Sequence);

    static async Task<(AuditCheckpointStatus? Pending, AuditCheckpointStatus? Progress)> AuditCheckpointState(
        NpgsqlConnection c, NpgsqlTransaction t, DevicePrincipal device)
    {
        await using var read = Cmd(c, t, """
            SELECT id,byte_count,fingerprint,sequence,published FROM online_audit_checkpoints
              WHERE player=$1 AND town_identity=$2
            """, device.Player, device.Town);
        await using var row = await read.ExecuteReaderAsync();
        if (!await row.ReadAsync()) return (null, null);
        var status = new AuditCheckpointStatus(row.GetGuid(0), row.GetInt32(1), row.GetString(2), row.GetInt32(3));
        return row.GetBoolean(4) ? (null, status) : (status, null);
    }

    static async Task RequireAuditCheckpointPublished(NpgsqlConnection c, NpgsqlTransaction t, DevicePrincipal device)
    {
        await using var pending = Cmd(c, t, """
            SELECT EXISTS(SELECT 1 FROM online_audit_checkpoints WHERE player=$1 AND town_identity=$2 AND NOT published)
            """, device.Player, device.Town);
        if (await pending.ExecuteScalarAsync() is true) throw new GameError(409, "audit-checkpoint-pending");
    }

    static async Task<int> AuditSequenceFloor(NpgsqlConnection c, NpgsqlTransaction t, DevicePrincipal device)
    {
        await using var read = Cmd(c, t, """
            SELECT sequence FROM online_audit_checkpoints WHERE player=$1 AND town_identity=$2 AND published
            """, device.Player, device.Town);
        return await read.ExecuteScalarAsync() is int sequence ? sequence : 0;
    }

    static async Task<bool> AuditCheckpointMode(NpgsqlConnection c, NpgsqlTransaction t, DevicePrincipal device, Guid lease)
    {
        await using var read = Cmd(c, t, "SELECT publish_checkpoint FROM town_review_leases WHERE host=$1 AND id=$2",
            device.Player, lease);
        return await read.ExecuteScalarAsync() is true;
    }

    async Task StageAuditCheckpoint(NpgsqlConnection c, NpgsqlTransaction t, DevicePrincipal device, Guid lease,
        GameState state, bool promoteOnPublish = false, bool required = false, bool fromResidentReview = false)
    {
        if (!await AuditCheckpointMode(c, t, device, lease))
        {
            if (required) throw new GameError(409, "audit-checkpoint-mode-required");
            return;
        }

        await RequireAuditCheckpointPublished(c, t, device);
        await EnsureOnlineCardHead(c, t, device.Player);
        long parent;
        int headSequence;
        await using (var head = Cmd(c, t, "SELECT revision,save_commit,save_records FROM online_card_heads WHERE player=$1", device.Player))
        await using (var row = await head.ExecuteReaderAsync())
        {
            if (!await row.ReadAsync()) throw new GameError(409, "card-lineage-changed");
            parent = row.GetInt64(0);
            headSequence = SplitSaveCodec.DecodeCommitted(row.GetFieldValue<byte[]>(1), row.GetFieldValue<byte[][]>(2)).Sequence;
        }

        // A pre-travel resident review starts with the newly uploaded card save.
        // During a normal active reservation, keep its original settlement parent.
        // The last acknowledged audit generation still determines the next card bank.
        bool uploaded;
        await using (var read = Cmd(c, t, """
            SELECT EXISTS(SELECT 1 FROM online_travel WHERE player=$1 AND phase<3),
                   EXISTS(SELECT 1 FROM offline_resident_reviews WHERE player=$1)
            """, device.Player))
        await using (var row = await read.ExecuteReaderAsync())
        {
            if (!await row.ReadAsync()) throw new GameError(409, "card-lineage-changed");
            uploaded = row.GetBoolean(1);
            if (uploaded != fromResidentReview) throw new GameError(409, "resident-review-required");
            bool independent = !row.GetBoolean(0) && !uploaded;
            if (promoteOnPublish && !independent) throw new GameError(409, "card-lineage-changed");
            promoteOnPublish = independent;
        }
        int originalSequence = state.Sequence;
        int localSequence = uploaded ? originalSequence : headSequence;
        int sequence = checked(Math.Max(Math.Max(headSequence, localSequence), await AuditSequenceFloor(c, t, device)) + 1);
        byte[][] records;
        byte[] commit;
        try
        {
            state.Sequence = sequence;
            records = SplitSaveCodec.Encode(state);
            commit = SplitSaveCodec.EncodeCommit(state, records);
        }
        finally { state.Sequence = originalSequence; }
        byte[] envelope = CheckpointEnvelope(commit, records);
        string fingerprint = Convert.ToHexString(SHA256.HashData(envelope));

        await using var stage = Cmd(c, t, """
            INSERT INTO online_audit_checkpoints(player,id,town_identity,parent_revision,sequence,
              fingerprint,byte_count,save_commit,save_records,promote_on_publish,published)
              VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,false)
            ON CONFLICT(player) DO UPDATE SET id=excluded.id,town_identity=excluded.town_identity,
              parent_revision=excluded.parent_revision,sequence=excluded.sequence,fingerprint=excluded.fingerprint,
              byte_count=excluded.byte_count,save_commit=excluded.save_commit,save_records=excluded.save_records,
              promote_on_publish=excluded.promote_on_publish,published=false
            WHERE online_audit_checkpoints.published
            """, device.Player, Guid.NewGuid(), device.Town, parent, sequence, fingerprint,
            envelope.Length, commit, records, promoteOnPublish);
        if (await stage.ExecuteNonQueryAsync() != 1) throw new GameError(409, "audit-checkpoint-pending");
    }

    public async Task<byte[]> ReadAuditCheckpoint(DevicePrincipal device, Guid id, int offset, int count)
    {
        if (offset < 0 || count is < 1 or > 16384) throw new GameError(400, "invalid-checkpoint-page");
        await using var c = await source.OpenConnectionAsync();
        await using var t = await c.BeginTransactionAsync();
        await RequireActiveDevice(c, t, device);
        await using var read = Cmd(c, t, """
            SELECT save_commit,save_records FROM online_audit_checkpoints WHERE player=$1 AND town_identity=$2 AND id=$3
            """, device.Player, device.Town, id);
        await using var row = await read.ExecuteReaderAsync();
        if (!await row.ReadAsync()) throw new GameError(404, "audit-checkpoint-not-found");
        byte[] envelope = CheckpointEnvelope(row.GetFieldValue<byte[]>(0), row.GetFieldValue<byte[][]>(1));
        if (offset > envelope.Length) throw new GameError(400, "invalid-checkpoint-page");
        return envelope.AsSpan(offset, Math.Min(count, envelope.Length - offset)).ToArray();
    }

    public async Task<object> AcknowledgeAuditCheckpoint(DevicePrincipal device, Guid id, OnlinePublicationAck ack)
    {
        await using var c = await source.OpenConnectionAsync();
        await using var t = await c.BeginTransactionAsync();
        await LockTown(c, t, device.Player);
        await RequireActiveDevice(c, t, device);
        long parent;
        bool promote, published;
        int length, sequence;
        string fingerprint;
        await using (var read = Cmd(c, t, """
            SELECT parent_revision,promote_on_publish,published,byte_count,sequence,fingerprint
              FROM online_audit_checkpoints WHERE player=$1 AND town_identity=$2 AND id=$3
            """, device.Player, device.Town, id))
        await using (var row = await read.ExecuteReaderAsync())
        {
            if (!await row.ReadAsync()) throw new GameError(404, "audit-checkpoint-not-found");
            parent = row.GetInt64(0); promote = row.GetBoolean(1); published = row.GetBoolean(2);
            length = row.GetInt32(3); sequence = row.GetInt32(4); fingerprint = row.GetString(5);
        }
        if (fingerprint != ack.Fingerprint) throw new GameError(409, "publication-fingerprint-mismatch");
        if (!published)
        {
            if (promote)
            {
                await using var advance = Cmd(c, t, """
                    UPDATE online_card_heads h SET revision=h.revision+1,fingerprint=a.fingerprint,
                      save_commit=a.save_commit,save_records=a.save_records
                    FROM online_audit_checkpoints a WHERE h.player=$1 AND h.revision=$2 AND a.player=h.player AND a.id=$3
                    """, device.Player, parent, id);
                if (await advance.ExecuteNonQueryAsync() != 1) throw new GameError(409, "card-lineage-changed");
            }
            await using var update = Cmd(c, t, "UPDATE online_audit_checkpoints SET published=true WHERE player=$1 AND id=$2", device.Player, id);
            await update.ExecuteNonQueryAsync();
        }
        await t.CommitAsync();
        return new AuditCheckpointStatus(id, length, fingerprint, sequence);
    }
}
