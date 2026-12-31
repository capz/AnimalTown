// Clean only generated disc staging. Run even when cooking is skipped, and
// again at ISO assembly so old large variants cannot survive an incremental build.
internal static class ModelVariants
{
    internal static bool Oversized(string filename)
    {
        if(!filename.EndsWith(".dndmodel",StringComparison.Ordinal))return false;
        string name=Path.GetFileNameWithoutExtension(filename);int marker=name.LastIndexOf("-tex",StringComparison.Ordinal);
        return marker>=0&&int.TryParse(name.Substring(marker+4),out int edge)&&edge>=512;
    }
    internal static int Prune(string root)
    {
        string disc=Path.Combine(root,"out/disc");int removed=0;long bytes=0;
        if(!Directory.Exists(disc))return 0;
        foreach(string path in Directory.GetFiles(disc,"*.dndmodel")){
            string stem=Path.GetFileNameWithoutExtension(path);
            bool obsolete=stem is "tent" or "building" or "building-tex128" or "tent-tex128" ||
                System.Text.RegularExpressions.Regex.IsMatch(stem,@"^(cottage|tent|shop|koban)-(exterior(-closed)?|door|floor|north|south|east|west)$");
            if(!Oversized(path)&&!obsolete)continue;
            bytes+=new FileInfo(path).Length;File.Delete(path);File.Delete(path+".deps.json");removed++;
        }
        Console.WriteLine($"Pruned {removed} oversized world/model variants ({bytes} bytes) from generated disc staging");
        return removed;
    }
}
