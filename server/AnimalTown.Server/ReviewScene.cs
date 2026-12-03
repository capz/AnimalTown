using System.Security.Cryptography;
using System.Text.Json.Serialization;
using AnimalTown;
using AnimalTown.Jobs;
using AnimalTown.Online;

sealed record ReviewFootprint(int Room, int X, int Z, int Width, int Depth,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Item = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Rotation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PreviousMove = false);

sealed partial class GameDatabase
{
    static ReviewFootprint[]? PreviousHome(GameState baseline, GameState local, int slot, bool profile, JobIdentity previous)
    {
        if (previous.IsEmpty || profile && !baseline.HomePlaced(slot)) return null;
        int building = profile ? BuildingWorld.PlayerBuilding(slot) : slot + 1;
        BuildingWorld.Origin(baseline, building, out float x, out float z);
        int survivor = profile ? local.Town.Jobs.FindPlayer(previous) : local.Town.Jobs.FindNpc(previous);
        if (survivor >= 0 && (!profile || local.HomePlaced(survivor)))
        {
            int current = profile ? BuildingWorld.PlayerBuilding(survivor) : survivor + 1;
            BuildingWorld.Origin(local, current, out float currentX, out float currentZ);
            if (x == currentX && z == currentZ) return null;
        }
        // Player and NPC cottages occupy three-by-three tiles in the town.
        return [new(0, (int)x, (int)z, 3, 3)];
    }

    static ReviewFootprint PlacementFootprint(Placement placement, bool previousMove = false)
    {
        BuildingWorld.Footprint(placement, out int width, out int depth);
        return new(placement.Room, placement.X, placement.Z, width, depth,
            placement.Item, placement.Rotation, previousMove);
    }

    static ReviewFootprint[]? PreviousPlacements(GameState hosted, GuestPlacement proposed)
    {
        // The entire paged reply must fit the console's bounded HTTP buffer.
        const int conflictLimit = 8;
        var after = new Placement();
        proposed.Project(after);
        List<ReviewFootprint>? footprints = null;
        if (proposed.Previous is { } location)
        {
            var before = new Placement { Item = proposed.Item, X = location.X, Z = location.Z,
                Room = location.Room, Rotation = location.Rotation };
            footprints = [PlacementFootprint(before, previousMove: true)];
        }
        int maximum = conflictLimit + (footprints?.Count ?? 0);
        for (int i = 0; i < hosted.Town.PlacedCount; i++)
        {
            var existing = hosted.Town.Placed[i];
            if (!OnlineTownMerge.Overlaps(after, existing)) continue;
            footprints ??= [];
            // Omit an oversized comparison in full so a partial conflict list
            // cannot be mistaken for the complete replacement preview.
            if (footprints.Count == maximum) return null;
            footprints.Add(PlacementFootprint(existing));
        }
        return footprints?.ToArray();
    }

    public async Task<object> PrepareReviewScene(DevicePrincipal device,Guid lease)
    {
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();
        await LockTown(c,t,device.Player);await RequireActiveDevice(c,t,device);
        var world=(await Load(c,t,device.Player,false)).State;
        await RequirePlacementLease(c,t,device,lease,ReviewDeviceVillager(world,device));
        // Resident changes inspect the actual uploaded offline town; ordinary
        // placement review inspects the current hosted town plus pending items.
        await using(var pending=Cmd(c,t,"SELECT save_commit,save_records FROM offline_resident_reviews WHERE player=$1",device.Player))
        await using(var row=await pending.ExecuteReaderAsync())if(await row.ReadAsync())world=AnimalTown.SplitSaveCodec.DecodeCommitted(row.GetFieldValue<byte[]>(0),row.GetFieldValue<byte[][]>(1));
        ProjectPlacements(world,await ReadPlacements(c,t,device.Player,Guid.Empty,PlacementLimit+1));
        var bytes=new byte[OnlineTownProjection.MaximumBytes];int length=OnlineTownProjection.Write(world,bytes);bytes=bytes[..length];
        await using(var write=Cmd(c,t,"UPDATE town_review_leases SET scene=$3 WHERE host=$1 AND id=$2",device.Player,lease,bytes))await write.ExecuteNonQueryAsync();
        await t.CommitAsync();return new{length,sha256=Convert.ToHexString(SHA256.HashData(bytes))};
    }
    public async Task<byte[]> ReadReviewScene(DevicePrincipal device,Guid lease,string sha256,int offset,int count)
    {
        if(offset<0||count is <1 or >16384||sha256 is not {Length:64})throw new GameError(400,"invalid-review-scene-page");
        await using var c=await source.OpenConnectionAsync();await using var t=await c.BeginTransactionAsync();
        await LockTown(c,t,device.Player);await RequireActiveDevice(c,t,device);
        var state=(await Load(c,t,device.Player,false)).State;
        await RequirePlacementLease(c,t,device,lease,ReviewDeviceVillager(state,device));
        await using var read=Cmd(c,t,"SELECT scene FROM town_review_leases WHERE host=$1 AND id=$2",device.Player,lease);
        if(await read.ExecuteScalarAsync() is not byte[] bytes||Convert.ToHexString(SHA256.HashData(bytes))!=sha256)
            throw new GameError(409,"review-scene-changed");
        if(offset>bytes.Length)throw new GameError(400,"invalid-review-scene-page");
        return bytes.AsSpan(offset,Math.Min(count,bytes.Length-offset)).ToArray();
    }
}
