using System.Text.Json;

// Share one bounded GitHub lookup across title screens. An unavailable feed
// never turns the service health check into a failure.
internal sealed class StableRelease
{
    readonly HttpClient client=new(){Timeout=TimeSpan.FromSeconds(4),MaxResponseContentBufferSize=32768};
    readonly object gate=new();
    DateTime next;
    Task<string> cached=Task.FromResult("");

    internal Task<string> Latest()
    {
        lock(gate)
        {
            if(DateTime.UtcNow>=next)
            {
                next=DateTime.UtcNow.AddMinutes(5);
                cached=Fetch();
            }
            return cached;
        }
    }

    async Task<string> Fetch()
    {
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.github.com/repos/capz/AnimalTown/releases/latest");
            request.Headers.UserAgent.ParseAdd("AnimalTown-Server/1");
            using var response=await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            using var document=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
            var release=document.RootElement;
            string tag=release.GetProperty("tag_name").GetString()??"";
            if(release.GetProperty("draft").GetBoolean()||release.GetProperty("prerelease").GetBoolean()||
                !tag.StartsWith('v')||!Version.TryParse(tag[1..],out var version)||version.Build<0||version.Revision>=0)return "";
            string file=$"AnimalTown-{version}.nkit.iso";
            foreach(var asset in release.GetProperty("assets").EnumerateArray())
                if(asset.GetProperty("name").GetString()==file&&asset.GetProperty("state").GetString()=="uploaded"&&
                    asset.GetProperty("size").GetInt64() is >=1280 and <=1459978240 &&
                    asset.GetProperty("browser_download_url").GetString()==$"https://github.com/capz/AnimalTown/releases/download/{tag}/{file}"&&
                    asset.GetProperty("digest").GetString() is {Length:71} digest&&digest.StartsWith("sha256:")&&digest[7..].All(char.IsAsciiHexDigit))
                    return version.ToString();
        }
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException){}
        return "";
    }
}
