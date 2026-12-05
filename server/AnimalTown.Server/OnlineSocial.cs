using System.Security.Cryptography;
using Npgsql;

sealed record FriendCodeLookup(string? Code);

sealed partial class GameDatabase
{
    private const int SocialPageSize = 3;
    private const string FriendCodeAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    internal async Task<object> OnlineFriendCode(DevicePrincipal device)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockTown(connection, transaction, device.Player);
        await RequireActiveDevice(connection, transaction, device);
        string? code;
        await using (var read = Cmd(connection, transaction, "SELECT code FROM online_friend_codes WHERE player=$1", device.Player))
            code = await read.ExecuteScalarAsync() as string;
        for (int attempt = 0; attempt < 4 && code == null; attempt++)
        {
            string candidate = RandomNumberGenerator.GetString(FriendCodeAlphabet, 8);
            await using var insert = Cmd(connection, transaction, """
                INSERT INTO online_friend_codes(player,code) VALUES($1,$2) ON CONFLICT DO NOTHING RETURNING code
                """, device.Player, candidate);
            code = await insert.ExecuteScalarAsync() as string;
        }
        if (code == null) throw new GameError(503, "friend-code-unavailable");
        await transaction.CommitAsync();
        return new { code };
    }

    internal async Task<object> LookupOnlineFriend(DevicePrincipal device, string? code)
    {
        if (code is { Length: 9 } && code[4] == '-') code = code.Remove(4, 1);
        if (code is not { Length: 8 } || code.Any(c => !FriendCodeAlphabet.Contains(char.ToUpperInvariant(c))))
            throw new GameError(400, "invalid-friend-code");
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await RequireActiveDevice(connection, transaction, device);
        Guid id;
        string name;
        await using (var read = Cmd(connection, transaction, """
            SELECT p.id,p.name FROM online_friend_codes c JOIN players p ON p.id=c.player
            WHERE c.code=$2 AND p.id<>$1
              AND NOT EXISTS(SELECT 1 FROM blocks WHERE (blocker=$1 AND blocked=p.id) OR (blocker=p.id AND blocked=$1))
            """, device.Player, code.ToUpperInvariant()))
        await using (var row = await read.ExecuteReaderAsync())
        {
            if (!await row.ReadAsync()) throw new GameError(404, "friend-unavailable");
            id = row.GetGuid(0); name = row.GetString(1);
        }
        await transaction.CommitAsync();
        return new { id, name };
    }

    internal async Task<object> OnlineFriendships(DevicePrincipal device, int page)
    {
        const string query = """
            SELECT player.id, player.name, bool_or(friend.sender=$1), bool_or(friend.recipient=$1)
            FROM friends friend
            JOIN players player ON player.id=CASE WHEN friend.sender=$1 THEN friend.recipient ELSE friend.sender END
            WHERE (friend.sender=$1 OR friend.recipient=$1)
              AND NOT EXISTS(SELECT 1 FROM blocks WHERE (blocker=$1 AND blocked=player.id) OR (blocker=player.id AND blocked=$1))
            GROUP BY player.id, player.name
            ORDER BY player.id LIMIT $2 OFFSET $3
            """;
        var (friends, more) = await ReadSocialPage(device, page, query,
            row => new { id = row.GetGuid(0), name = row.GetString(1), sent = row.GetBoolean(2), received = row.GetBoolean(3) });
        return new { friends, more };
    }

    internal async Task<object> OnlineBlocks(DevicePrincipal device, int page)
    {
        const string query = """
            SELECT player.id, player.name FROM blocks JOIN players player ON player.id=blocks.blocked
            WHERE blocks.blocker=$1 ORDER BY player.id LIMIT $2 OFFSET $3
            """;
        var (blocks, more) = await ReadSocialPage(device, page, query,
            row => new { id = row.GetGuid(0), name = row.GetString(1) });
        return new { blocks, more };
    }

    private async Task<(List<T> Results, bool More)> ReadSocialPage<T>(DevicePrincipal device, int page, string query,
        Func<NpgsqlDataReader, T> read)
    {
        if (page is < 0 or > 4095) throw new GameError(400, "invalid-social-page");
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await RequireActiveDevice(connection, transaction, device);
        var results = new List<T>(SocialPageSize + 1);
        await using (var command = Cmd(connection, transaction, query, device.Player, SocialPageSize + 1, page * SocialPageSize))
        await using (var rows = await command.ExecuteReaderAsync())
            while (await rows.ReadAsync()) results.Add(read(rows));
        await transaction.CommitAsync();
        bool more = results.Count > SocialPageSize;
        if (more) results.RemoveAt(SocialPageSize);
        return (results, more);
    }
}
