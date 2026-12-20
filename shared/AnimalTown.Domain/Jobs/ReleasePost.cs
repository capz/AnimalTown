using System.Collections.Generic;

namespace AnimalTown.Jobs;

public readonly struct ReleasePost
{
    public readonly string Version,Summary,Markdown;
    public ReleasePost(string version,string summary,string markdown)
    {Version=version;Summary=summary;Markdown=markdown;}

    // The card already records the versions this town has read. Keep the
    // bodies in the build so updates never consume player posts or card space.
    public static List<ReleasePost> ForTown(OfflineJobLedger jobs,ReleasePost current,ReleasePost[] history)
    {
        var posts=new List<ReleasePost>();
        if(current.Summary.Length!=0)posts.Add(current);
        foreach(var post in history)
            if(post.Version!=current.Version&&jobs.HasSeenReleaseNote(post.Version))posts.Add(post);
        return posts;
    }
}
