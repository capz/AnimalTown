using AnimalTown;
using AnimalTown.Online;
using Npgsql;

static class TravelPostcardEndpoints
{
    internal static void MapTravelPostcards(this WebApplication app, GameDatabase db)
    {
        static DevicePrincipal Device(HttpContext context) => (DevicePrincipal)context.Items["device"]!;
        var cards = app.MapGroup("/v1/online/postcards/{profile:int}").WithMetadata(ApiAccess.DeviceOnly);
        cards.MapGet("", (HttpContext context, int profile) => db.ListTravelPostcards(Device(context), profile));
        cards.MapGet("/{id:guid}/scene", async (HttpContext context, int profile, Guid id, int offset) =>
            Results.Bytes(await db.ReadPostcardScene(Device(context), profile, id, offset), "application/octet-stream"));
        cards.MapPost("/{id:guid}/visit", (HttpContext context, int profile, Guid id) =>
            db.Visit(Device(context).Player, Guid.Empty, Device(context), id, profile));
    }
}

sealed partial class GameDatabase
{
    private static byte[] CapturePostcardScene(GameState destination)
    {
        var scene = new byte[OnlineTownProjection.MaximumBytes];
        int length = OnlineTownProjection.WritePostcardScene(destination, scene);
        return scene[..length];
    }

    private async Task DeliverTravelPostcards(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid trip, Guid home, Guid host, CancellationToken stop)
    {
        // Notification and delivery commit together. Once the scheduled trip
        // returns, retries cannot create a second card or reorder older cards.
        string? homeTown = null, hostTown = null;
        await using (var read = Cmd(connection, transaction, """
            SELECT v.home_town,v.host_town FROM hosted_npc_visits v
            JOIN initial_town_imports origin ON origin.player=v.home AND origin.town_identity=v.home_town
            JOIN initial_town_imports destination ON destination.player=v.host AND destination.town_identity=v.host_town
            WHERE v.id=$1 AND v.ending_reason='scheduled' AND v.postcard_scene IS NOT NULL
              AND NOT EXISTS(SELECT 1 FROM blocks WHERE (blocker=$2 AND blocked=$3) OR (blocker=$3 AND blocked=$2))
            """, trip, home, host))
        await using (var row = await read.ExecuteReaderAsync(stop))
            if (await row.ReadAsync(stop))
            {
                homeTown = row.GetString(0);
                hostTown = row.GetString(1);
            }

        if (homeTown != null)
        {
            var origin = (await Load(connection, transaction, home, false)).State;
            var destination = (await Load(connection, transaction, host, false)).State;
            if (Hex(origin.Town.Jobs.TownId) == homeTown && Hex(destination.Town.Jobs.TownId) == hostTown)
            {
                for (int profile = 0; profile < GameState.ProfileCount; profile++)
                {
                    var resident = origin.Town.Jobs.Player(profile);
                    if (!origin.Profiles[profile].Created || resident.IsEmpty) continue;
                    string recipient = JobKey(resident);
                    string message = "I had a lovely wander around " + destination.Town.Name +
                        ". Here is a picture from my trip. I think you would like it here!";
                    await using (var insert = Cmd(connection, transaction, """
                        INSERT INTO travel_postcards(trip,recipient,home,home_town,town_name,message,sent_at)
                        SELECT id,$2,home,home_town,$3,$4,ended_at FROM hosted_npc_visits WHERE id=$1
                        ON CONFLICT DO NOTHING
                        """, trip, recipient, destination.Town.Name, message))
                        await insert.ExecuteNonQueryAsync(stop);

                    await using var trim = Cmd(connection, transaction, """
                        DELETE FROM travel_postcards WHERE recipient=$1 AND trip IN (
                          SELECT trip FROM travel_postcards WHERE home=$2 AND home_town=$3 AND recipient=$1
                          ORDER BY sent_at DESC,trip DESC OFFSET $4)
                        """, recipient, home, homeTown, TravelPostcards.Capacity);
                    await trim.ExecuteNonQueryAsync(stop);
                }
            }
        }

        await using var cleanup = Cmd(connection, transaction, """
            UPDATE hosted_npc_visits v SET postcard_scene=NULL
            WHERE v.home=$1 AND v.return_notified AND v.postcard_scene IS NOT NULL
              AND NOT EXISTS(SELECT 1 FROM travel_postcards p WHERE p.trip=v.id)
            """, home);
        await cleanup.ExecuteNonQueryAsync(stop);
    }

    private async Task<string> PostcardRecipient(NpgsqlConnection connection, NpgsqlTransaction transaction,
        DevicePrincipal device, int profile)
    {
        if ((uint)profile >= GameState.ProfileCount) throw new GameError(400, "invalid-postcard-profile");
        await RequireManagedGateOwner(connection, transaction, device);
        var home = (await Load(connection, transaction, device.Player, false)).State;
        var resident = home.Town.Jobs.Player(profile);
        if (!home.Profiles[profile].Created || resident.IsEmpty)
            throw new GameError(404, "postcard-profile-unavailable");
        return JobKey(resident);
    }

    internal async Task<object> ListTravelPostcards(DevicePrincipal device, int profile)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        string recipient = await PostcardRecipient(connection, transaction, device, profile);
        var postcards = new List<object>(TravelPostcards.Capacity);
        await using (var read = Cmd(connection, transaction, """
            SELECT p.trip,p.town_name,p.message,v.name,v.npc_town,v.npc_serial,
              extract(epoch FROM p.sent_at)::bigint,octet_length(v.postcard_scene)
            FROM travel_postcards p JOIN hosted_npc_visits v ON v.id=p.trip
            WHERE p.home=$1 AND p.home_town=$2 AND p.recipient=$3
            ORDER BY p.sent_at DESC,p.trip DESC LIMIT $4
            """, device.Player, device.Town, recipient, TravelPostcards.Capacity))
        await using (var rows = await read.ExecuteReaderAsync())
            while (await rows.ReadAsync())
                postcards.Add(new { id = rows.GetGuid(0), town = rows.GetString(1), text = rows.GetString(2),
                    villager = rows.GetString(3), villagerId = rows.GetString(4) + "/" + rows.GetString(5),
                    sent = rows.GetInt64(6), sceneBytes = rows.GetInt32(7) });
        await transaction.CommitAsync();
        return new { postcards };
    }

    internal async Task<byte[]> ReadPostcardScene(DevicePrincipal device, int profile, Guid trip, int offset)
    {
        if (offset < 0 || offset >= OnlineTownProjection.MaximumBytes || offset % TravelPostcards.SceneChunkBytes != 0)
            throw new GameError(400, "invalid-postcard-scene-offset");
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        string recipient = await PostcardRecipient(connection, transaction, device, profile);
        await using var read = Cmd(connection, transaction, """
            SELECT substring(v.postcard_scene FROM $5 FOR $6)
            FROM travel_postcards p JOIN hosted_npc_visits v ON v.id=p.trip
            WHERE p.home=$1 AND p.home_town=$2 AND p.recipient=$3 AND p.trip=$4
            """, device.Player, device.Town, recipient, trip, offset + 1, TravelPostcards.SceneChunkBytes);
        if (await read.ExecuteScalarAsync() is not byte[] pixels || pixels.Length == 0)
            throw new GameError(404, "postcard-unavailable");
        await transaction.CommitAsync();
        return pixels;
    }
}
