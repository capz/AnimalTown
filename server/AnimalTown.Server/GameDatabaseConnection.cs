using System.Web;
using Npgsql;

public static class GameDatabaseConnection
{
    public static string Read(IConfiguration configuration)
    {
        string? configured = configuration.GetConnectionString("Game");
        if (!string.IsNullOrWhiteSpace(configured))
            return IsPostgresUrl(configured) ? ParsePostgresUrl(configured) : configured;

        // The backend owns an Npgsql connection pool and runs schema updates at startup.
        string? databaseUrl = configuration["DATABASE_URL_UNPOOLED"];
        if (string.IsNullOrWhiteSpace(databaseUrl)) databaseUrl = configuration["DATABASE_URL"];
        if (string.IsNullOrWhiteSpace(databaseUrl))
            throw new InvalidOperationException("Set ConnectionStrings__Game or a PostgreSQL DATABASE_URL.");
        return ParsePostgresUrl(databaseUrl);
    }

    private static bool IsPostgresUrl(string value) =>
        value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) ||
        value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase);

    private static string ParsePostgresUrl(string value)
    {
        const string invalid = "The PostgreSQL URL must contain a host, credentials and database name.";
        if (!IsPostgresUrl(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            string.IsNullOrEmpty(uri.Host) || uri.AbsolutePath.Length < 2 || uri.Fragment.Length != 0)
            throw new InvalidOperationException(invalid);

        string userInfo = uri.GetComponents(UriComponents.UserInfo, UriFormat.UriEscaped);
        int colon = userInfo.IndexOf(':');
        if (colon < 1 || colon == userInfo.Length - 1) throw new InvalidOperationException(invalid);
        var query = HttpUtility.ParseQueryString(uri.Query);
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.IdnHost,
            Port = uri.IsDefaultPort ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath[1..]),
            Username = Uri.UnescapeDataString(userInfo[..colon]),
            Password = Uri.UnescapeDataString(userInfo[(colon + 1)..]),
            SslMode = SslMode.VerifyFull,
            ChannelBinding = query["channel_binding"]?.ToLowerInvariant() switch
            {
                null or "prefer" => ChannelBinding.Prefer,
                "require" => ChannelBinding.Require,
                "disable" => ChannelBinding.Disable,
                _ => throw new InvalidOperationException("The PostgreSQL URL has an invalid channel_binding value.")
            },
            Options = query["options"]
        }.ConnectionString;
    }
}
