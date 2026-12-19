static void Check(bool condition,string message)
{
    if(!condition)throw new InvalidOperationException(message);
}

static void Reject(string json,string description)
{
    try{Check(OnlineUpdateFeed.Read(json)=="","Accepted "+description);}
    catch(FormatException){}
}

// Published v0.193.0 update.json. The title must be able to check this feed
// without relying on an AnimalTown server response or a live network in CI.
const string feed="""
{"tag_name":"v0.193.0","draft":false,"assets":[{"name":"AnimalTown-0.193.0.nkit.iso","browser_download_url":"https://github.com/capz/AnimalTown/releases/download/v0.193.0/AnimalTown-0.193.0.nkit.iso","size":36304896,"digest":"sha256:65c3ec2301a2f9fde772de2756196a261aaeec6a36fbcc769dfdd26900387f69"}]}
"""+"\n";
var latest=OnlineUpdateFeed.Read(feed);
Check(latest=="0.193.0","Lost the numbered release");
Check(OnlineUpdateFeed.Read(feed.PadRight(2048))==latest,"Rejected a feed at the 2 KiB limit");
foreach(string installed in new[]{"0.191.0","0.192.0","0.192.0+abcdef123456"})
    Check(OnlineUpdateFeed.Newer(installed,latest),"No update offered for "+installed);
foreach(string installed in new[]{"0.193.0","0.193.0+abcdef123456","0.194.0","1.0.0"})
    Check(!OnlineUpdateFeed.Newer(installed,latest),"Unnecessary update offered for "+installed);
Check(OnlineUpdateFeed.Newer("0.99.9","0.100.0"),"Versions must compare numerically");
Check(OnlineUpdateFeed.Newer("0.193.0","0.193.1"),"Missed a patch release");
foreach(string version in new[]{"","0.194","0.0194.0","0.194.0+abcdef123456","0.194.0.1","0.2147483648.0"})
    Check(!OnlineUpdateFeed.Newer("0.193.0",version),"Accepted an invalid latest version "+version);

Reject(feed.PadRight(2049),"a feed larger than 2 KiB");
Reject(feed[..^2],"a truncated document");
Reject(feed.Insert(1,"\"draft\":false,"),"a duplicate field");
Reject(feed.Replace("false","true"),"a draft release");
Reject(feed.Insert(1,"\"prerelease\":true,"),"a prerelease");
Reject(feed.Replace("0.193.0","0.193.0+abcdef123456"),"a review build");
Reject(feed.Replace("v0.193.0\",","v0.194.0\","),"an ISO from a different release");
Reject(feed.Replace("github.com","example.org"),"a foreign download URL");
Reject(feed.Replace("36304896","1279"),"an undersized ISO");
Reject(feed.Replace("36304896","1459978241"),"an oversized ISO");
Reject(feed.Replace("sha256:6","sha256:z"),"an invalid SHA-256 digest");
Console.WriteLine("Title update feed and version checks passed.");
