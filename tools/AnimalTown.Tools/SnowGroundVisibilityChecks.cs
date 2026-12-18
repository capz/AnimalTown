using AnimalTown;

// Managed regressions for the renderer's proof. No native mask or GPU state
// is needed to exercise the strict ground receiver classification.
internal static class SnowGroundVisibilityChecks
{
    internal static void Run(byte[] floor)
    {
        var state=new GameState(9013);
        var town=state.Town;
        Array.Clear(town.Tiles,0,town.Tiles.Length);
        Array.Clear(town.Elevation,0,town.Elevation.Length);
        town.Paths.Clear();
        town.NotifyTerrainChanged();
        town.Traffic.SetWinter(true);
        var edges=new SnowEdges();
        var visibility=new SnowGroundVisibility();
        const int x=64,z=64;
        int archive=TerrainArchivePlan.Index(x,z);
        void Prepare(ulong snowMaterials=ulong.MaxValue)
        {
            edges.Prepare(state,floor,snowMaterials);visibility.Prepare(town,edges);
        }
        void Check(bool value,string label)
        {
            if(!value)throw new InvalidDataException("Snow ground proof check failed: "+label);
        }
        void Elevation(int cx,int cz,byte mode)
        {
            town.Elevation[cz*Town.Width+cx]=mode;town.NotifyTerrainChanged();Prepare();
        }

        Prepare();
        Check(visibility.CoveredStreamCell(x,z)&&visibility.CoveredStreamCell(x+7,z+3),"entire fresh stream page");
        Check(visibility.Covered(archive),"entire fresh archive page");
        int retired=visibility.Revision;visibility.Prepare(town,null);
        Check(visibility.Revision!=retired&&!visibility.CoveredStreamCell(x,z)&&!visibility.Covered(archive),
            "lost receiver publication invalidates consumers' cached compact base indices");
        int invalid=visibility.Revision;visibility.Prepare(town,null);
        Check(visibility.Revision==invalid,"repeated missing receiver proof does not churn index publication");
        Prepare();
        int fresh=visibility.Revision;Prepare();
        Check(visibility.Revision==fresh,"unchanged proof revision");
        Check(!visibility.CoveredStreamCell(0,z)&&!visibility.CoveredStreamCell(-1,z),"world edge retains base");

        // A non-snow floor material patch (or diagnostic no-material coverage)
        // may share the same grass tile identity. Only the receiver is evidence.
        Prepare(0);
        Check(!visibility.CoveredStreamCell(x,z)&&!visibility.Covered(archive),"material receiver absent");
        Prepare();
        Check(visibility.CoveredStreamCell(x,z),"restored receiver invalidates proof");

        // The archive spans two 8x4 builds. Disturb only the extra lower halo.
        Elevation(x+2,z+12,TerrainElevation.Block);
        Check(visibility.CoveredStreamCell(x,z)&&!visibility.Covered(archive),"archive includes entire 8x8 page and halo");
        Check(!visibility.CoveredStreamCell(x,z+4),"lower stream section checks its own halo");
        Elevation(x+2,z+12,TerrainElevation.Flat);
        Elevation(x+1,z+1,TerrainElevation.RampNorth);
        Check(!visibility.CoveredStreamCell(x,z),"slope retains base");
        Elevation(x+1,z+1,TerrainElevation.Block);
        Check(!visibility.CoveredStreamCell(x,z),"raised block retains base");
        Elevation(x+1,z+1,TerrainElevation.Flat);

        // A path at the last required halo cell is still a disqualifier,
        // even at zero current visible opacity.
        town.Paths.Set(x-SnowGroundVisibility.Halo,z,1);Prepare();
        Check(!visibility.CoveredStreamCell(x,z),"halo path retains base");
        town.Paths.Set(x-SnowGroundVisibility.Halo,z,0);Prepare();
        Check(visibility.CoveredStreamCell(x,z),"path removal invalidates proof");
        town.Tiles[(z+1)*Town.Width+x+1]=(byte)Terrain.Building;town.NotifyTerrainChanged();Prepare();
        Check(!visibility.CoveredStreamCell(x,z),"mixed terrain retains base");
        town.Tiles[(z+1)*Town.Width+x+1]=(byte)Terrain.Grass;town.NotifyTerrainChanged();Prepare();

        // Both shallow dents and open holes can expose the ground. The
        // neighbor's stamp/filter support is covered by the same halo.
        town.Traffic.Enter(town,x-2,z+1);Prepare();
        Check(!visibility.CoveredStreamCell(x,z),"shallow adjacent dent");
        for(int i=0;i<5;i++)town.Traffic.Enter(town,x+1,z+1);
        Prepare();
        Check(!visibility.CoveredStreamCell(x,z),"open hole");
        visibility.Prepare(town,null);
        Check(!visibility.CoveredStreamCell(x,z)&&!visibility.Covered(archive),"no published receiver means no culling");
        town.Traffic.SetWinter(false);town.Traffic.SetWinter(true);
        Prepare();Check(visibility.Covered(archive),"replacement snow owner restores proof");
        town.Traffic.UpdateSnow(true,false);
        visibility.Prepare(town,edges);
        Check(!visibility.CoveredStreamCell(x,z),"debug snow suppression retains base");
        Console.WriteLine("Snow ground proof checks passed: complete page, mask, halo, elevation, paths, wear and owner changes");
    }
}
