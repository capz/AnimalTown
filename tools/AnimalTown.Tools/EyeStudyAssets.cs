using System.Text;
using System.Text.Json;
using AnimalTown;

// Keep the demo self-contained without staging or changing the town disc.
internal static class EyeStudyAssets
{
    internal static void Prepare(string root)
    {
        string work=Path.Combine(root,"out/eye-study");
        BrandAssets.BuildHeading(root,work);
        foreach(string model in VillagerAppearance.Models){
            string input=model switch {
                "fox"=>"Meshy_AI_Rigged_Fox_All_Animations",
                "cat"=>"villager_mainecoon",
                "spaniel"=>"villager_cockerspaniel",
                _=>"villager_"+model
            };
            Program.Prepare(Path.Combine(root,"assets/models/villagers",input+".glb"),
                            Path.Combine(work,model+".glb"),true);
        }
        File.WriteAllLines(Path.Combine(work,"models.txt"),VillagerAppearance.Models);
    }

    internal static void Pack(string root)
    {
        string work=Path.Combine(root,"out/eye-study");
        using var source=new StreamWriter(Path.Combine(work,"Roster.g.cs"),false,Encoding.UTF8);
        // Array literals become static initializer data. Only the active
        // villager's package gets a managed array and a native Model.
        void Embed(string path){
            source.Write("new byte[]{");
            var bytes=File.ReadAllBytes(path);
            for(int i=0;i<bytes.Length;i+=1024)
                source.WriteLine(string.Join(',',bytes.Skip(i).Take(1024))+",");
            source.Write("}");
        }
        source.WriteLine("internal static class Roster {");
        source.WriteLine($"internal const int Count={VillagerAppearance.Count};");
        foreach(string part in new[]{"metrics","dndtex"}){
            source.Write($"internal static byte[] {part}()=>");
            Embed(Path.Combine(work,"out/disc/gorditas-bold."+part));
            source.WriteLine(";");
        }
        source.WriteLine("internal static readonly string[] Names={");
        foreach(string name in VillagerAppearance.Names){
            string label=name switch {"Grumpy pug officer"=>"Pug officer","Fox in green jacket"=>"Jacket fox",_=>name};
            source.WriteLine(JsonSerializer.Serialize(label)+",");
        }
        source.WriteLine("}; internal static byte[] Package(int id){switch(id){");
        for(int i=0;i<VillagerAppearance.Count;i++){
            string path=Path.Combine(work,VillagerAppearance.Models[i]+".dndmodel");
            NativeModelWinding.ConvertFile(path);
            source.Write($"case {i}: return ");
            Embed(path);
            source.WriteLine(";");
        }
        source.WriteLine("default: throw new System.ArgumentOutOfRangeException();}}}");
    }
}
