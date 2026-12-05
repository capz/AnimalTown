using Microsoft.Extensions.Configuration;
using Npgsql;

internal static class GameDatabaseConnectionChecks
{
    internal static void Run()
    {
        var settings = new ConfigurationManager
        {
            ["DATABASE_URL"] = "postgres://role:fixture@pooled.example.net/game?sslmode=require",
            ["DATABASE_URL_UNPOOLED"] = "postgresql://role%2Btest:fi%3Bxt%40ure@host.example.net:6000/game%20town?sslmode=require&channel_binding=require"
        };
        var direct = new NpgsqlConnectionStringBuilder(GameDatabaseConnection.Read(settings));
        Check(direct.Host == "host.example.net" && direct.Port == 6000 && direct.Database == "game town" &&
            direct.Username == "role+test" && direct.Password == "fi;xt@ure", "Direct URL and escaped credentials");
        Check(direct.SslMode == SslMode.VerifyFull && direct.ChannelBinding == ChannelBinding.Require,
            "Neon URL verifies the host and retains required channel binding");
        settings["DATABASE_URL_UNPOOLED"] = "";
        var pooled = new NpgsqlConnectionStringBuilder(GameDatabaseConnection.Read(settings));
        Check(pooled.Host == "pooled.example.net" && pooled.Port == 5432, "Pooled URL fallback and default port");
        const string local = "Host=127.0.0.1;Database=game;Username=fixture;Password=fixture";
        settings["ConnectionStrings:Game"] = local;
        Check(GameDatabaseConnection.Read(settings) == local, "Existing Npgsql settings take precedence");
        settings["ConnectionStrings:Game"] = "postgresql://role:fixture@explicit.example.net/game";
        Check(new NpgsqlConnectionStringBuilder(GameDatabaseConnection.Read(settings)).Host == "explicit.example.net", "Explicit URL takes precedence");
        settings["DATABASE_URL"] = "postgresql://role:invalid-fixture@host.example.net";
        settings["ConnectionStrings:Game"] = null;
        bool rejected = false;
        try { GameDatabaseConnection.Read(settings); }
        catch (InvalidOperationException error) { rejected = !error.Message.Contains("invalid-fixture", StringComparison.Ordinal); }
        Check(rejected, "Malformed configuration reports without printing credentials");
        Console.WriteLine("PostgreSQL connection configuration checks passed.");
    }

    private static void Check(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
}
