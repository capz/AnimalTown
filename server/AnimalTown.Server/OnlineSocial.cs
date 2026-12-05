using Npgsql;

sealed partial class GameDatabase
{
    private const int SocialPageSize = 3;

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
