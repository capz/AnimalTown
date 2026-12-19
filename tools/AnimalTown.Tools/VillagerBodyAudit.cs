using System.Security.Cryptography;
using System.Text.Json;
using AnimalTown;

internal static class VillagerBodyAudit
{
    internal static void Run(string root)
    {
        var records=new List<object>();
        for(int appearance=0;appearance<VillagerAppearance.Count;appearance++){
            string name=VillagerAppearance.Models[appearance];
            string[] files=VillagerAuthoredModels.Contains(name)?
                Enumerable.Range(0,VillagerAuthoredModels.LodCount).Select(lod=>VillagerAuthoredModels.ModelFile(name,lod)).Append(name+".dndmodel").ToArray():
                new[]{name+"-tex128.dndmodel",name+".dndmodel"};
            foreach(string file in files){
            byte[] package=File.ReadAllBytes(Path.Combine(root,"out/disc",file));var b=ModelLodCooker.BindBounds(package);
            float width=b.Maximum.X-b.Minimum.X,height=b.Maximum.Y-b.Minimum.Y;
            if(Math.Abs(width-VillagerCollision.ModelWidth(appearance))>.00001f||Math.Abs(height-1)>.00001f||Math.Abs(b.Minimum.Y)>.00001f)
                throw new InvalidDataException("Villager collision dimensions differ from cooked full-detail model; update the width table: "+file);
            records.Add(new{appearance,name,file,width,diameter=width*VillagerCollision.ModelScale,radius=width*VillagerCollision.RadiusScale,height=height*VillagerCollision.ModelScale,sourceSha256=Convert.ToHexString(SHA256.HashData(package))});
            }
        }
        File.WriteAllText(Path.Combine(root,"out/villager-body-audit.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true})+"\n");
        Console.WriteLine("Villager cylinders: "+records.Count+" generated/authored packages match model-width diameters and 1.8m height; no runtime mesh reads");
    }
}
