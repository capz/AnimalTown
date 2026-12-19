#if ANIMALTOWN_ONLINE_PAIRING
using Dolphin.Serialization.Json;

// Check the small manifest written by tools/update-feed.ps1. The resident
// updater independently verifies the latest release and the downloaded image.
internal static class OnlineUpdateFeed
{
    internal const int MaximumBytes=2048;
    internal const string Origin="https://github.com";
    private const string Releases=Origin+"/capz/AnimalTown/releases/";
    internal const string Url=Releases+"latest/download/update.json";

    internal static string Read(string json)
    {
        if(json.Length>MaximumBytes)return "";
        var feed=OnlineJson.Read(json);
        if(feed.Field("draft").Flag||feed.Optional("prerelease")?.Flag==true)return "";
        string tag=feed.Field("tag_name").Text;
        if(tag.Length<2||tag[0]!='v')return "";
        string version=tag.Substring(1);
        if(!Parse(version,out _,out _,out _))return "";
        var assets=feed.Field("assets");
        if(assets.Kind!=JsonTokenType.StartArray||assets.Children.Count!=1)return "";
        var iso=assets.Children[0];
        string name="AnimalTown-"+version+".nkit.iso";
        if(iso.Field("name").Text!=name||
           iso.Field("browser_download_url").Text!=Releases+"download/"+tag+"/"+name)return "";
        long size=iso.Field("size").Number;
        if(size<1280||size>1459978240)return "";
        string digest=iso.Field("digest").Text;
        if(digest.Length!=71||!digest.StartsWith("sha256:"))return "";
        for(int i=7;i<digest.Length;i++){
            char c=digest[i];
            if(!(c>='0'&&c<='9'||c>='a'&&c<='f'||c>='A'&&c<='F'))return "";
        }
        return version;
    }

    internal static bool Newer(string installed,string latest)
    {
        int suffix=installed.IndexOf('+');
        if(suffix>=0)installed=installed.Substring(0,suffix);
        if(!Parse(installed,out int a,out int b,out int c)||
           !Parse(latest,out int x,out int y,out int z))return false;
        return x!=a?x>a:y!=b?y>b:z>c;
    }

    private static bool Parse(string text,out int major,out int minor,out int patch)
    {
        int at=0;
        major=Component(text,ref at);
        minor=at<text.Length&&text[at++]=='.'?Component(text,ref at):-1;
        patch=at<text.Length&&text[at++]=='.'?Component(text,ref at):-1;
        return major>=0&&minor>=0&&patch>=0&&at==text.Length;
    }

    private static int Component(string text,ref int offset)
    {
        int value=0,start=offset;
        while(offset<text.Length&&text[offset]>='0'&&text[offset]<='9'){
            int digit=text[offset++]-'0';
            if(value>(int.MaxValue-digit)/10)return -1;
            value=value*10+digit;
        }
        return offset==start||offset>start+1&&text[start]=='0'?-1:value;
    }
}
#endif
