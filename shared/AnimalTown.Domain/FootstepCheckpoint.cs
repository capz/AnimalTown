namespace AnimalTown;

// Optional cosmetic data. This never contributes to a player manifest or
// advances a town sequence. A previous checkpoint may lag several saves.
public static class FootstepCheckpoint
{
    public const string Name="AT-Footsteps";
    private const int Kind=11;

    public static byte[] Capture(GameState state)
    {
        var town=state.Town;
        town.Paths.Validate();
        var paths=town.Paths.Packed;
        var visits=town.Traffic.Visits;
        var snow=town.Traffic.Snow?.EncodeCheckpoint();
        int words=town.TownLinkCode.Length+4+SplitSaveCodec.Runs(paths)+SplitSaveCodec.Runs(visits)+(snow?.Length??0);
        var writer=new SplitSaveCodec.Writer(state,Kind,32+4*words);
        writer.Text(town.TownLinkCode);
        writer.Rle(paths);
        writer.Rle(visits);
        writer.Int(snow?.Length??0);
        if(snow!=null)foreach(int word in snow)writer.Int(word);
        return writer.Finish();
    }

    internal static void Restore(ISaveStorage storage,GameState state)
    {
        var town=state.Town;
        try{
            var reader=new SplitSaveCodec.Reader(storage.Read(Name),Kind);
            if(reader.Version!=4||reader.Seed!=town.Seed||reader.Sequence>state.Sequence||
                reader.Text(32)!=town.TownLinkCode)return;
            reader.Rle(town.Paths.Packed,85);
            town.Paths.Validate();
            reader.Rle(town.Traffic.Visits,255);
            reader.SnowCheckpoint(town.Traffic,true);
            reader.End();
        }catch(Exception){
            // A missing/torn checkpoint must never roll pockets back. Discard
            // any partially decoded overlay on this newly loaded town.
            town.Paths.Clear();
            Array.Clear(town.Traffic.Visits,0,TileTraffic.Bytes);
            town.Traffic.ResetSnowForTownEntry();
        }
    }
}
