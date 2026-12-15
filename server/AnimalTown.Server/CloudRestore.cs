using AnimalTown;
using Npgsql;
using System.Security.Cryptography;

sealed record RestoreStart(string Container);
sealed record RestoreReceipt(string Secret, string Sha256, long Revision);

sealed partial class GameDatabase
{
    // A restore link grants access to one staged town checkpoint only. The
    // original device stays active until the new card confirms its readback.
    public async Task<object> PrepareRestore(DeviceLinkPoll request)
    {
        if(request.Secret is not {Length:64} || !request.Secret.All(char.IsAsciiHexDigit))
            throw new GameError(400,"invalid-link-secret");
        string key=Hash(request.Secret.ToUpperInvariant());
        await using var c=await source.OpenConnectionAsync();
        await using var t=await c.BeginTransactionAsync();
        await using var lookup=Cmd(c,t,"""
            SELECT player FROM device_links WHERE secret_hash=$1 AND expires>clock_timestamp()
              AND restore_container IS NOT NULL AND device IS NULL
            """,key);
        object? owner=await lookup.ExecuteScalarAsync();
        if(owner==null)throw new GameError(404,"link-expired");
        if(owner is not Guid player)return new {status="pending"};
        await LockTown(c,t,player);
        await EnsureOnlineCardHead(c,t,player);
        await RequireRestorable(c,t,player);
        long parent;
        string container,town;
        GameState state;
        await using(var read=Cmd(c,t,"""
            SELECT l.restore_container,l.town_identity,h.revision,h.save_commit,h.save_records,
                   l.restore_sha,octet_length(l.restore_data),l.restore_parent
            FROM device_links l JOIN online_card_heads h ON h.player=l.player
            JOIN initial_town_imports i ON i.player=l.player AND i.town_identity=l.town_identity
            WHERE l.secret_hash=$1 AND l.player=$2 AND l.device IS NULL AND l.expires>clock_timestamp()
            FOR UPDATE OF l
            """,key,player))
        await using(var row=await read.ExecuteReaderAsync())
        {
            if(!await row.ReadAsync())throw new GameError(404,"link-expired");
            container=row.GetString(0);town=row.GetString(1);parent=row.GetInt64(2);
            if(!row.IsDBNull(5))
            {
                if(parent!=row.GetInt64(7))throw new GameError(409,"card-lineage-changed");
                return new {status="ready",town,revision=parent+1,sha256=row.GetString(5),length=row.GetInt32(6)};
            }
            state=SplitSaveCodec.DecodeCommitted(row.GetFieldValue<byte[]>(3),row.GetFieldValue<byte[][]>(4));
        }
        if(state.Visiting||state.IsOnlineProjection||state.Town.Jobs.HasUnsettledNpcVisits||
           Town.FormatCardBindingId(state.Town.Jobs.TownId)!=town)
            throw new GameError(409,"restore-pending");
        string code=state.Town.TownLinkCode;
        if(code.Length==0)code=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        BindRestoredTown(state,container,code);
        state.Sequence=checked(state.Sequence+1);
        var records=SplitSaveCodec.Encode(state);
        var data=CheckpointEnvelope(SplitSaveCodec.EncodeCommit(state,records),records);
        string sha256=Convert.ToHexString(SHA256.HashData(data));
        await using var stage=Cmd(c,t,"""
            UPDATE device_links SET restore_data=$2,restore_sha=$3,restore_parent=$4,
              expires=clock_timestamp()+interval '10 minutes' WHERE secret_hash=$1
            """,key,data,sha256,parent);
        await stage.ExecuteNonQueryAsync();
        await t.CommitAsync();
        return new {status="ready",town,revision=parent+1,sha256,length=data.Length};
    }

    static void BindRestoredTown(GameState state,string container,string code)
    {
        state.Town.SetCardBinding(Convert.ToUInt64(container,16),code);
        state.Town.OfflineCardContainerId=null;
    }

    static async Task RequireRestorable(NpgsqlConnection c,NpgsqlTransaction t,Guid player)
    {
        await using var pending=Cmd(c,t,"""
            SELECT EXISTS(SELECT 1 FROM online_travel WHERE (player=$1 OR host=$1) AND phase<3)
                OR EXISTS(SELECT 1 FROM visits WHERE (host=$1 OR guest=$1) AND NOT ended AND expires>clock_timestamp())
                OR EXISTS(SELECT 1 FROM town_review_leases WHERE host=$1 AND expires>clock_timestamp())
                OR EXISTS(SELECT 1 FROM online_audit_checkpoints WHERE player=$1 AND NOT published)
                OR EXISTS(SELECT 1 FROM offline_resident_reviews WHERE player=$1)
                OR EXISTS(SELECT 1 FROM online_town_closures WHERE player=$1)
            """,player);
        if(await pending.ExecuteScalarAsync() is true)throw new GameError(409,"restore-pending");
    }

    public async Task<byte[]> RestorePage(string header,int offset,int count)
    {
        if(!header.StartsWith("Bearer ",StringComparison.Ordinal)||header.Length!=71||
           offset<0||offset>=SaveCodec.MaximumBytes||count<1||count>16384)
            throw new GameError(400,"invalid-restore-page");
        await using var c=await source.OpenConnectionAsync();
        await using var read=Cmd(c,null,"""
            SELECT substring(restore_data FROM $2 FOR $3) FROM device_links
            WHERE secret_hash=$1 AND expires>clock_timestamp() AND device IS NULL AND restore_data IS NOT NULL
            """,Hash(header[7..]),offset+1,count);
        return await read.ExecuteScalarAsync() as byte[] ?? throw new GameError(404,"link-expired");
    }

    async Task CommitRestore(NpgsqlConnection c,NpgsqlTransaction t,Guid player,string key,RestoreReceipt receipt)
    {
        await RequireRestorable(c,t,player);
        string container;
        byte[] data;
        await using(var read=Cmd(c,t,"""
            SELECT l.restore_container,l.restore_data FROM device_links l
            JOIN online_card_heads h ON h.player=l.player AND h.revision=l.restore_parent
            WHERE l.secret_hash=$1 AND l.player=$2 AND l.restore_sha=$3 AND l.restore_parent+1=$4
            """,key,player,receipt.Sha256,receipt.Revision))
        await using(var row=await read.ExecuteReaderAsync())
        {
            if(!await row.ReadAsync())throw new GameError(409,"card-lineage-changed");
            container=row.GetString(0);data=row.GetFieldValue<byte[]>(1);
        }
        var upload=await ReadInitialTown(new MemoryStream(data),CancellationToken.None,receipt.Sha256);
        var current=await Load(c,t,player,true);
        string code=upload.State.Town.TownLinkCode;
        BindRestoredTown(current.State,container,code);
        await WriteParts(c,t,player,current.State,true);
        await using(var bind=Cmd(c,t,"UPDATE initial_town_imports SET card_container=$2,town_link_code=$3 WHERE player=$1",player,container,code))
            await bind.ExecuteNonQueryAsync();
        await using(var advance=Cmd(c,t,"UPDATE online_card_heads SET revision=$2,fingerprint=$3,save_commit=$4,save_records=$5 WHERE player=$1",
            player,receipt.Revision,receipt.Sha256,upload.Commit,upload.Records))
            await advance.ExecuteNonQueryAsync();
        await using(var discard=Cmd(c,t,"DELETE FROM checkpoint_uploads WHERE player=$1",player))
            await discard.ExecuteNonQueryAsync();
        await using(var expire=Cmd(c,t,"UPDATE device_links SET expires=clock_timestamp(),restore_data=NULL WHERE player=$1 AND secret_hash<>$2",player,key))
            await expire.ExecuteNonQueryAsync();
    }
}
