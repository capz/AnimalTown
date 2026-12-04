using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AnimalTown;
using AnimalTown.Jobs;
using Npgsql;

internal static class HostedNpcVisitChecks
{
    private sealed record Player(Guid Id, Guid Device, string Token, GameState Town);
    private const string AuthorityPath = "/v1/online/npc-authority";

    internal static async Task Run(NpgsqlConnection connection, string server, int offset)
    {
        using var http = new HttpClient { BaseAddress = new Uri(server), Timeout = TimeSpan.FromSeconds(10) };
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60L * offset;
        int day = (int)((now - 21600) / 86400);
        ulong hostTown = Identity();
        var host = await Seed(connection, hostTown, "NPCHost");
        var source = await Seed(connection, QualifiedHome(hostTown, day), "NPCSource");
        var second = await Seed(connection, QualifiedHome(hostTown, day), "NPCSecond");
        var firstGuest = await Seed(connection, Identity(), "NPCGuest1");
        var nextGuest = await Seed(connection, Identity(), "NPCGuest2");
        await Execute(connection, """
            INSERT INTO friends(sender,recipient) VALUES
            ($1,$2),($2,$1),($1,$3),($3,$1),($1,$4),($4,$1),($1,$5),($5,$1)
            """, host.Id, source.Id, second.Id, firstGuest.Id, nextGuest.Id);
        await Send(http, host, HttpMethod.Post, "/v1/online/gate/open", HttpStatusCode.OK, new { });

        Guid authority = await Activate(http, source);
        await Execute(connection, "UPDATE devices SET generation=generation+1 WHERE id=$1", source.Device);
        var current = await Send(http, source, HttpMethod.Get, AuthorityPath, HttpStatusCode.OK);
        Check(current.GetProperty("available").GetBoolean() && current.GetProperty("id").GetGuid() == authority &&
            current.GetProperty("status").GetString() == "active", "Normal device generation changes cleared hosted authority");
        string rosterPath = $"/v1/online/towns/{host.Id}/npc-visits";
        var arrival = await WaitUntil(async () =>
        {
            var roster = await Send(http, host, HttpMethod.Get, rosterPath, HttpStatusCode.OK);
            return roster.GetProperty("visitors").EnumerateArray().SingleOrDefault();
        }, "A synchronized source with its gate closed did not send its NPC");
        Guid visit = arrival.GetProperty("id").GetGuid();
        Check(arrival.GetProperty("home").GetGuid() == source.Id &&
            arrival.GetProperty("returnAt").GetInt64() > arrival.GetProperty("departure").GetInt64(),
            "The durable destination roster did not publish the source identity and schedule");
        await WaitUntil(async () =>
        {
            await using var read = Sql(connection, "SELECT actor_pose FROM hosted_npc_visits WHERE id=$1", visit);
            return await read.ExecuteScalarAsync() is int[] pose && pose.Length == 9 ? JsonSerializer.SerializeToElement(pose) : default;
        }, "The unattended hosted town did not simulate and persist the visiting actor");
        await Send(http, nextGuest, HttpMethod.Get, rosterPath, HttpStatusCode.Forbidden);
        Guid seat = (await Send(http, firstGuest, HttpMethod.Post, "/v1/online/visits", HttpStatusCode.OK, new { host = host.Id }))
            .GetProperty("id").GetGuid();
        await Send(http, nextGuest, HttpMethod.Post, "/v1/online/visits", HttpStatusCode.Conflict, new { host = host.Id });

        await Execute(connection, """
            UPDATE hosted_npc_visits SET departure=clock_timestamp()-interval '2 hours',
                return_at=clock_timestamp()-interval '1 second' WHERE id=$1
            """, visit);
        var absent = await Send(http, firstGuest, HttpMethod.Get, rosterPath, HttpStatusCode.OK);
        Check(absent.GetProperty("visitors").GetArrayLength() == 0, "Expired guest kept occupying the destination roster");
        var freed = await Send(http, nextGuest, HttpMethod.Post, "/v1/online/visits", HttpStatusCode.OK, new { host = host.Id });
        await WaitUntil(async () =>
        {
            await using var read = Sql(connection, "SELECT ending_reason FROM hosted_npc_visits WHERE id=$1 AND return_notified", visit);
            return await read.ExecuteScalarAsync() is string reason && reason == "scheduled" ? JsonSerializer.SerializeToElement(reason) : default;
        }, "Scheduled return was not durably recorded and announced");
        await Send(http, firstGuest, HttpMethod.Post, $"/v1/online/visits/{seat}/end", HttpStatusCode.OK, new { });
        await Send(http, nextGuest, HttpMethod.Post, $"/v1/online/visits/{freed.GetProperty("id").GetGuid()}/end", HttpStatusCode.OK, new { });

        Guid secondAuthority = await Activate(http, second);
        var secondArrival = await WaitUntil(async () =>
        {
            var roster = await Send(http, host, HttpMethod.Get, rosterPath, HttpStatusCode.OK);
            return roster.GetProperty("visitors").EnumerateArray().SingleOrDefault();
        }, "A different synchronized source could not use the freed visitor seat");
        Guid secondVisit = secondArrival.GetProperty("id").GetGuid();
        await Send(http, second, HttpMethod.Delete, "/v1/online/gate", HttpStatusCode.OK);
        await using (var reason = Sql(connection, "SELECT ending_reason FROM hosted_npc_visits WHERE id=$1", secondVisit))
            Check((string?)await reason.ExecuteScalarAsync() == "gate-closed", "Closing either end did not recall the visit");
        var stillDelegated = await Send(http, second, HttpMethod.Get, $"{AuthorityPath}/{secondAuthority}", HttpStatusCode.OK);
        Check(stillDelegated.GetProperty("status").GetString() == "active", "Closing a source gate silently revoked delegation");
        var relinquished = await Send(http, source, HttpMethod.Post, $"{AuthorityPath}/{authority}/recall", HttpStatusCode.OK, new { });
        Check(relinquished.GetProperty("status").GetString() == "released", "Authority recall did not produce the terminal receipt");
        await Send(http, source, HttpMethod.Post, $"{AuthorityPath}/{authority}/activate", HttpStatusCode.OK, new { });
        var stillReleased = await Send(http, source, HttpMethod.Get, $"{AuthorityPath}/{authority}", HttpStatusCode.OK);
        Check(stillReleased.GetProperty("status").GetString() == "released", "An activation retry resurrected a recalled generation");
        var abandoned = await Send(http, nextGuest, HttpMethod.Post, AuthorityPath + "/prepare", HttpStatusCode.OK, new { });
        Guid abandonedId = abandoned.GetProperty("id").GetGuid();
        var head = await Send(http, nextGuest, HttpMethod.Get, "/v1/online/card", HttpStatusCode.OK);
        await Send(http, nextGuest, HttpMethod.Post, "/v1/online/closure", HttpStatusCode.OK, new
        {
            id = Guid.NewGuid(), revision = head.GetProperty("revision").GetInt64(),
            fingerprint = head.GetProperty("sha256").GetString(), wholeTown = true
        });
        var abandonedReceipt = await Send(http, nextGuest, HttpMethod.Get, $"{AuthorityPath}/{abandonedId}", HttpStatusCode.OK);
        Check(abandonedReceipt.GetProperty("status").GetString() == "released", "An unmarked prepare blocked closure or lost its exact terminal receipt");
        await Send(http, nextGuest, HttpMethod.Post, "/v1/online/retire", HttpStatusCode.OK, new { id = Guid.NewGuid() });
        await Send(http, host, HttpMethod.Delete, "/v1/online/gate", HttpStatusCode.OK);
        Console.WriteLine("Hosted NPC checks passed: verified card authority, unattended destination-only-gate departure, shared seats, expiry, recall and terminal retry.");
    }

    private static async Task<Guid> Activate(HttpClient http, Player owner)
    {
        var status = await Send(http, owner, HttpMethod.Get, AuthorityPath, HttpStatusCode.OK);
        Check(status.GetProperty("available").GetBoolean() && status.GetProperty("id").ValueKind == JsonValueKind.Null,
            "Unprepared town already had an authority");
        var prepared = await Send(http, owner, HttpMethod.Post, AuthorityPath + "/prepare", HttpStatusCode.OK, new { });
        Guid id = prepared.GetProperty("id").GetGuid();
        string activation = $"{AuthorityPath}/{id}/activate";
        await Send(http, owner, HttpMethod.Post, activation, HttpStatusCode.Conflict, new { });
        Check(owner.Town.Town.Jobs.StageHostedNpcAuthority(id.ToString("D")), "Fixture could not stage card authority");
        owner.Town.Sequence++;
        var parts = SplitSaveCodec.Encode(owner.Town);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            var commit = SplitSaveCodec.EncodeCommit(owner.Town, parts);
            writer.Write(commit.Length); writer.Write(commit);
            foreach (var part in parts) { writer.Write(part.Length); writer.Write(part); }
        }
        byte[] bytes = stream.ToArray();
        var offer = new { length = bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes)), parentRevision = 1 };
        string path = $"/v1/towns/{owner.Id}/checkpoint-uploads";
        var opened = await Send(http, owner, HttpMethod.Post, path, HttpStatusCode.OK, offer);
        path += $"/{opened.GetProperty("id").GetGuid()}?offset=0";
        var uploaded = await Send(http, owner, HttpMethod.Put, path, HttpStatusCode.OK, bytes);
        Check(uploaded.GetProperty("completed").GetBoolean(), "The consent checkpoint was not verified and committed");
        var activated = await Send(http, owner, HttpMethod.Post, activation, HttpStatusCode.OK, new { });
        Check(activated.GetProperty("status").GetString() == "active", "Published consent did not activate hosted travel");
        return id;
    }

    private static async Task<Player> Seed(NpgsqlConnection connection, ulong identity, string name)
    {
        Guid id = Guid.NewGuid(), device = Guid.NewGuid();
        string token = "d2_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        string tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var state = new GameState(1859) { Name = name, Tutorial = 7, Sequence = 1 };
        state.ResidentJobs.Enable(identity, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var parts = SplitSaveCodec.Encode(state);
        await Execute(connection, """
            INSERT INTO players(id,name,salt,password,town_data,house_positions,shop_states,player_villager,
                player_villager2,player_villager3,player_villager4,revision)
            VALUES($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,1)
            """, id, name + id.ToString("N")[..4], new byte[16], new byte[32], parts[0], parts[1], parts[2], parts[3], parts[4], parts[5], parts[6]);
        var town = identity.ToString("X16");
        await Execute(connection, """
            INSERT INTO initial_town_imports(player,town_identity,fingerprint,revision,save_commit,save_records)
            VALUES($1,$2,$3,1,$4,$5)
            """, id, town, Convert.ToHexString(SHA256.HashData(parts[0])), SplitSaveCodec.EncodeCommit(state, parts), parts);
        await Execute(connection, """
            INSERT INTO devices(id,player,town_identity,access_hash,refresh_hash,access_expires,expires)
            VALUES($1,$2,$3,$4,$5,clock_timestamp()+interval '10 minutes',clock_timestamp()+interval '10 minutes')
            """, device, id, town, tokenHash, id.ToString("N"));
        return new(id, device, token, state);
    }

    private static ulong QualifiedHome(ulong destination, int day)
    {
        ulong home = Identity();
        while (home == destination || OfflineJobLedger.VisitDraw(home, destination, day) % 100 >= 15) home++;
        return home;
    }

    private static ulong Identity() => BitConverter.ToUInt64(Guid.NewGuid().ToByteArray()) | 1UL;

    private static async Task<JsonElement> WaitUntil(Func<Task<JsonElement>> read, string message)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        while (true)
        {
            var result = await read();
            if (result.ValueKind != JsonValueKind.Undefined) return result;
            try { await Task.Delay(1500, timeout.Token); }
            catch (OperationCanceledException) { throw new InvalidOperationException(message); }
        }
    }

    private static async Task<JsonElement> Send(HttpClient http, Player player, HttpMethod method, string path,
        HttpStatusCode expected, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", player.Token);
        if (body is byte[] bytes)
        {
            request.Content = new ByteArrayContent(bytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }
        else if (body != null) request.Content = JsonContent.Create(body);
        using var result = await http.SendAsync(request);
        if (result.StatusCode != expected)
            throw new InvalidOperationException($"{path} returned {(int)result.StatusCode}, expected {(int)expected}: {await result.Content.ReadAsStringAsync()}");
        return await result.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Execute(NpgsqlConnection connection, string sql, params object[] values)
    {
        await using var command = Sql(connection, sql, values);
        await command.ExecuteNonQueryAsync();
    }

    private static NpgsqlCommand Sql(NpgsqlConnection connection, string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (object value in values) command.Parameters.AddWithValue(value);
        return command;
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
