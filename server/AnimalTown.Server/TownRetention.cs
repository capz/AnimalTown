using System.Security.Cryptography;
using AnimalTown;

sealed class TownRetention(GameDatabase database,ILogger<TownRetention> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                int count=await database.ExpireTowns(stop);
                if(count>0)logger.LogInformation("Removed {Count} expired cloud towns",count);
                if(count==GameDatabase.RetentionBatch)continue;
            }
            catch(Exception error) when(!stop.IsCancellationRequested)
            {
                logger.LogError(error,"Cloud town cleanup failed, retrying in one hour");
            }
            await Task.Delay(TimeSpan.FromHours(1),stop);
        }
    }
}

sealed partial class GameDatabase
{
    internal const int RetentionBatch=64;
    const string Expired="last_synced_at + interval '4 months' < now()";

    internal async Task<int> ExpireTowns(CancellationToken stop)
    {
        await using var c=await source.OpenConnectionAsync(stop);
        await using(var retired=Cmd(c,null,"DELETE FROM retired_online_towns WHERE retired + interval '4 months' < now()"))
            await retired.ExecuteNonQueryAsync(stop);

        var candidates=new List<Guid>();
        await using(var scan=Cmd(c,null,$"SELECT player FROM initial_town_imports WHERE {Expired} ORDER BY last_synced_at LIMIT $1",RetentionBatch))
        await using(var rows=await scan.ExecuteReaderAsync(stop))
            while(await rows.ReadAsync(stop))candidates.Add(rows.GetGuid(0));

        int removed=0;
        foreach(Guid player in candidates)
        {
            await using var t=await c.BeginTransactionAsync(stop);
            // Serialize with imports, restores and sync. Check age again after
            // acquiring the player lock in case the card just checked in.
            await using var owner=Cmd(c,t,"SELECT name FROM players WHERE id=$1 FOR UPDATE SKIP LOCKED",player);
            if(await owner.ExecuteScalarAsync(stop) is not string name)continue;
            await using var check=Cmd(c,t,$"SELECT player FROM initial_town_imports WHERE player=$1 AND {Expired} FOR UPDATE",player);
            if(await check.ExecuteScalarAsync(stop)==null)continue;

            foreach(string sql in ClearTown)
            {
                await using var command=Cmd(c,t,sql,player);
                await command.ExecuteNonQueryAsync(stop);
            }
            // Keep the account, login and friends, with the same empty state as registration.
            var fresh=new GameState(RandomNumberGenerator.GetInt32(1,int.MaxValue)){Name=name};
            RolloverLegacy(fresh,UnixNow());
            await WriteParts(c,t,player,fresh,false);
            await t.CommitAsync(stop);
            removed++;
        }
        return removed;
    }

    // Delete only the owner's travel saves. Visiting players still need their
    // own return checkpoints, rewards and previously received postcards.
    static readonly string[] ClearTown={
        "DELETE FROM device_links WHERE player=$1",
        "UPDATE devices SET revoked_at=clock_timestamp() WHERE player=$1 AND revoked_at IS NULL",
        "UPDATE visits SET ended=true WHERE (host=$1 OR guest=$1) AND NOT ended",
        "DELETE FROM gates WHERE host=$1",
        "DELETE FROM tents WHERE host=$1 OR guest=$1",
        "DELETE FROM hosted_actors WHERE host=$1 OR player=$1",
        "DELETE FROM hosted_events WHERE host=$1",
        "DELETE FROM hosted_chat_evidence WHERE host=$1",
        "DELETE FROM hosted_towns WHERE host=$1",
        "DELETE FROM hosted_job_conversations WHERE host=$1 OR player=$1",
        "DELETE FROM hosted_jobs WHERE host=$1 OR player=$1",
        "DELETE FROM hosted_mail WHERE host=$1",
        "DELETE FROM travel_postcards WHERE home=$1",
        "DELETE FROM hosted_npc_visits WHERE home=$1",
        "UPDATE hosted_npc_visits SET ended_at=now(),ending_reason='expired',return_notified=true WHERE host=$1 AND ended_at IS NULL",
        "DELETE FROM hosted_npc_visit_decisions WHERE home=$1 OR host=$1",
        "DELETE FROM hosted_npc_authorities WHERE home=$1",
        "DELETE FROM town_review_leases WHERE host=$1",
        "DELETE FROM guest_placements WHERE host=$1",
        "DELETE FROM hosted_personal_calendar WHERE player=$1",
        "DELETE FROM listings WHERE seller=$1 AND buyer IS NULL",
        "DELETE FROM grants WHERE player=$1",
        "DELETE FROM operations WHERE player=$1",
        "DELETE FROM online_travel WHERE player=$1",
        "DELETE FROM online_town_closures WHERE player=$1",
        "DELETE FROM offline_resident_reviews WHERE player=$1",
        "DELETE FROM checkpoint_uploads WHERE player=$1",
        "DELETE FROM offline_town_checkpoints WHERE player=$1",
        "DELETE FROM online_card_heads WHERE player=$1",
        "DELETE FROM initial_town_imports WHERE player=$1",
        "UPDATE players SET revision=0 WHERE id=$1"
    };
}
