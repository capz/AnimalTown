internal static class OnlineServiceChannel
{
    internal const string ProdOrigin="https://animaltown.dolphindotnet.dev";
    internal const string StagingOrigin="https://animaltown-dev.dolphindotnet.dev";

    internal static string Label(string origin)=>origin==ProdOrigin?"Prod":
        origin==StagingOrigin?"Staging":"Custom";
    internal static string NextOrigin(string current)=>current==ProdOrigin?StagingOrigin:ProdOrigin;
    internal static string BuildLabel(string channel,string version)=>channel+" | Build "+version;
}
