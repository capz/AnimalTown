using System.Buffers.Binary;
using AnimalTown;

internal static class ModelTextureMipChecks
{
    private static int Int(byte[] b,int at)=>BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(at,4));
    private static void Put(byte[] b,int at,int n)=>BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(at,4),n);
    private static void Check(bool value,string message){if(!value)throw new InvalidDataException("Model mips: "+message);}
    private static void CompanionChecks()
    {
        string directory=Path.Combine(Path.GetTempPath(),"animaltown-model-mip-checks-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try{
            ModelTextureMips.AssertNoCompanions(directory);
            foreach(string name in new[]{"fox-tex128.dndmodel","villager-memory.bin","fox-tex128-mip.bin","fox-tex128-mipX.bin","fox-tex128-mip0.bin.bak","fox-tex256-mip0.bin","fox-tex128-mip0.dndtex.backup"})
                File.WriteAllBytes(Path.Combine(directory,name),Array.Empty<byte>());
            ModelTextureMips.AssertNoCompanions(directory);
            foreach(string name in new[]{"fox-tex128-mip0.bin","fox-tex128-mip12.dndtex"}){
                string path=Path.Combine(directory,name);File.WriteAllBytes(path,Array.Empty<byte>());
                bool rejected=false;try{ModelTextureMips.AssertNoCompanions(directory);}catch(InvalidDataException){rejected=true;}
                Check(rejected,"packaging rejects an orphan generated companion: "+name);File.Delete(path);
            }
        }finally{Directory.Delete(directory,true);}
    }
    internal static void Run()
    {
        bool disabled=false;try{ModelTextureMips.Run("",false);}catch(InvalidOperationException){disabled=true;}
        Check(disabled&&!ModelTextureMips.Enabled,"experimental split cooking is disabled pending memory and frame-time qualification");
        CompanionChecks();
        byte[] grid=ModelLodChecks.Grid();byte[][] sections=Enumerable.Range(0,6).Select(i=>grid.AsSpan(Int(grid,20+i*16),Int(grid,24+i*16)).ToArray()).ToArray();
        using var tx=new MemoryStream();var count=new byte[4];Put(count,0,3);tx.Write(count);
        foreach(var shape in new[]{(128,128,2),(64,32,2),(4,4,1)}){
            int size=shape.Item1*shape.Item2*4*(shape.Item3==2?5:4)/4;var header=new byte[28];
            Put(header,0,shape.Item1);Put(header,4,shape.Item2);Put(header,8,shape.Item3);Put(header,12,2);Put(header,16,1);Put(header,20,1);Put(header,24,size);tx.Write(header);
            tx.Write(Enumerable.Range(0,size).Select(i=>(byte)(i*17+shape.Item1)).ToArray());
        }
        sections[3]=tx.ToArray();byte[] original=ModelLodCooker.Package(sections,2);var pages=new Dictionary<int,byte[]>();
        sections[2]=new byte[44];Put(sections[2],0,1);Put(sections[2],20,0);Put(sections[2],36,1);Put(sections[2],40,1);
        original=ModelLodCooker.Package(sections,2);
        byte[] coarse=ModelTextureMips.Split(original,(i,b)=>pages.Add(i,b));
        Check(ModelTextureMips.Mask(coarse)==3&&pages.Count==2,"only textures with authored finer mips receive companions");
        Check(ModelTextureMips.Restore(coarse,i=>pages[i]).SequenceEqual(original),"every byte of the original model and mip chains round-trips exactly");
        for(int i=0;i<6;i++)if(i!=3)Check(coarse.AsSpan(Int(coarse,20+i*16),Int(coarse,24+i*16)).SequenceEqual(sections[i]),"geometry, skins, animation and materials remain exact");
        int cursor=Int(coarse,68)+4;
        foreach(var shape in new[]{(64,64),(32,16),(4,4)}){
            Check(Int(coarse,cursor)==shape.Item1&&Int(coarse,cursor+4)==shape.Item2&&Int(coarse,cursor+8)==1,"runtime package stores only the lowest authored resolution");
            cursor+=28+Int(coarse,cursor+24);
        }
        Check(Int(coarse,72)-4-3*28==(128*128+64*32+4*4*4),"coarse pixel payload excludes all unrequested fine pixels");
        var damaged=(byte[])pages[0].Clone();damaged[^1]^=1;bool rejected=false;
        try{ModelTextureMips.Restore(coarse,i=>i==0?damaged:pages[i]);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"a mismatched fine/coarse pair is rejected");
        Check(ModelTextureMips.PageName("fox-lod1-tex128",0)=="fox-tex128-mip0.bin","geometry LODs reuse identical fine texture companions");
        Check(pages[0].Length==32+128*128*4,"fine reads contain no duplicate coarse pixels");
        Check(ModelMemoryPlan.Estimate(coarse).SharedBytes>coarse.Length,"coarse memory plans account for native texture control storage");
        byte[] mesh=sections[1];int vertices=Int(mesh,16);
        for(int i=0;i<vertices;i++){Put(mesh,48+i*80+24,BitConverter.SingleToInt32Bits((i%9)/8f));Put(mesh,48+i*80+28,BitConverter.SingleToInt32Bits((i/9)/8f));}
        float[] density=ModelLodCooker.CoarseTextureDensity(ModelLodCooker.Package(sections,2),1);
        float[] scaled=ModelLodCooker.CoarseTextureDensity(ModelLodCooker.Package(sections,2),1.8f);
        Check(Math.Abs(density[0]-64/.024f)<.1f&&Math.Abs(density[1]-32/.024f)<.1f,"analytical planar UV density preserves rectangular map scale");
        Check(Math.Abs(scaled[0]-density[0]/1.8f)<.1f,"projected texture demand accounts for villager render scale");
        Console.WriteLine("Model mip cooking checks passed: exact round-trip, 80% lower streamed pixel payload, rectangular/tiny maps, ownership binding and shared LOD companions");
    }
}
