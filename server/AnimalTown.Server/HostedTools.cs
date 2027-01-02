using AnimalTown;
using AnimalTown.Online;
using Npgsql;

sealed partial class GameDatabase
{
    const int PendingGroundRemovalLimit = 64;

    static int UnlockedToolMask(GameState town)
    {
        int mask = 0;
        for (int i = 0; i < Catalog.ToolCount; i++)
        {
            int tool = Catalog.ToolAt(i);
            foreach (var resident in town.Profiles)
            {
                if (!resident.Created || resident.Owned[tool] == 0 && resident.Tool != tool &&
                    !resident.Pockets.Contains(tool)) continue;
                mask |= 1 << tool;
                break;
            }
        }
        return mask;
    }

    static byte[] ToolReply(OnlineCommand command, long revision, OnlineToolOutcome outcome, int item = 0, int mask = 0)
        => CommandResult(command, 200, revision, extra: w => { w.Int((int)outcome); w.Int(item); w.Int(mask); });

    static async Task RequireTownGroundWritable(NpgsqlConnection c, NpgsqlTransaction t, Guid host)
    {
        if (await HasPendingGroundPublication(c, t, host)) throw new GameError(409, "town-save-in-progress");
    }

    static async Task<bool> HasPendingGroundPublication(NpgsqlConnection c, NpgsqlTransaction t, Guid host)
    {
        await using var sealedCard = Cmd(c, t, "SELECT EXISTS(SELECT 1 FROM online_travel WHERE player=$1 AND phase=2)", host);
        return await sealedCard.ExecuteScalarAsync() is true;
    }

    async Task<(byte[] Reply, bool Town, bool Inventory)> ExecuteHostedTool(NpgsqlConnection c, NpgsqlTransaction t,
        HostedAuthority authority, HostedSeat seat, OnlineCommand command, GameState town, GameState player, long revision)
    {
        await RequireOnlineInventory(c, t, authority.Device, authority.Host, authority.Visit);
        bool guest = authority.Player != authority.Host;
        var actor = guest ? TownItemActor.Visitor(town, player) : TownItemActor.LocalResident(town);
        if (command.Revision != revision) throw new GameError(409, "visitor-inventory-changed");
        int mask = UnlockedToolMask(town);

        if (command.Kind is OnlineCommandKind.EquipTool or OnlineCommandKind.UsePocketItem or OnlineCommandKind.Plant)
        {
            int pocket = command.A;
            if ((uint)pocket >= player.Capacity || player.Pockets[pocket] != command.B || player.IsJobItem(pocket))
                throw new GameError(409, "visitor-inventory-changed");
            await RequireUnboundOnlinePocket(c, t, authority.Player, pocket);
            if (command.Kind == OnlineCommandKind.EquipTool)
            {
                CheckUnlockedTool(command.B, mask);
                if (!PocketMenu.Perform(player, pocket, PocketAction.Equip, 0, 0, 0, seat.Room))
                    throw new GameError(409, "tool-required");
                return (ToolReply(command, revision + 1, OnlineToolOutcome.Equipped, player.Tool, mask), false, true);
            }
            if (command.Kind == OnlineCommandKind.UsePocketItem)
            {
                var action = (PocketAction)command.E;
                if (action is not (PocketAction.Eat or PocketAction.Wear or PocketAction.OpenMoneyBag) ||
                    !PocketMenu.Perform(player, pocket, action, 0, 0, 0, seat.Room))
                    throw new GameError(409, "pocket-action-unavailable");
                return (ToolReply(command, revision + 1, OnlineToolOutcome.Used, command.B), false, true);
            }
        }

        await RequireTownGroundWritable(c, t, authority.Host);
        if (command.Entity.Second != 0 || command.Entity.First > long.MaxValue)
            throw new GameError(400, "invalid-tool-world-cursor");
        await using (var snapshot = Cmd(c, t, "SELECT $2 BETWEEN world_cursor AND cursor FROM hosted_towns WHERE host=$1",
            authority.Host, (long)command.Entity.First))
            if (await snapshot.ExecuteScalarAsync() is not true) throw new GameError(409, "tool-target-changed");
        int x = command.C, z = command.D;
        int baseCount = town.Town.PlacedCount;
        ProjectPlacements(town, await ReadPlacements(c, t, authority.Host, Guid.Empty, PlacementLimit + 1));
        try
        {
            int index = town.Town.FindGround(x, z);
            GroundItem? ground = index >= 0 ? town.Town.Ground[index] : null;
            RequireToolReach(town, seat, x, z, ground, guest);
            if (command.Kind == OnlineCommandKind.Plant)
            {
                if(command.B!=2&&town.Town.Helipad.ArrivalLaneContains(x,z))throw new GameError(409,"planting-spot-blocked");
                if (!TownItemActions.AddGround(town, player, actor, command.A, x, z, 2))
                    throw new GameError(409, "planting-spot-blocked");
                await MarkHostedGroundChange(c, t, authority.Host, x, z);
                return (ToolReply(command, revision + 1, OnlineToolOutcome.Planted, command.B), true, true);
            }

            if (command.A != player.Tool || command.E != (ground?.Item ?? 0) ||
                command.F != (ground?.Kind ?? -1)) throw new GameError(409, "tool-target-changed");
            int tool = Catalog.Has(player.Tool, ItemFlags.Tool) && (mask & (1 << player.Tool)) != 0 ? player.Tool : 0;
            OnlineToolOutcome outcome;
            int item = ground?.Item ?? 0;
            bool townChanged = false, inventoryChanged = false;
            if (ground?.Kind == 3 && tool != Catalog.Axe)
            {
                await TakeToolYield(c, t, authority.Host, 1, x, z, town.Town.Day);
                item = TownItemActions.TreeFruit(town, ground);
                bool portable = !guest || IsWildTree(town.Town, ground);
                if (portable ? !player.Receive(item) : !TownItemActions.Harvest(town, player, actor, index))
                    throw new GameError(409, portable ? "visitor-pockets-full" : "koban-capacity-exceeded");
                outcome = portable ? OnlineToolOutcome.Collected : OnlineToolOutcome.SentToKoban;
                townChanged = !portable;
                inventoryChanged = portable;
            }
            else if (ground?.Kind == 0 && item == 17 && ground.IsGenerated && !ground.Wrapped)
            {
                if (guest && !ground.IsHostedFind) throw new GameError(409, "tool-yield-not-ready");
                if (!player.Receive(item)) throw new GameError(409, "visitor-pockets-full");
                town.Town.RemoveGround(index);
                await MarkHostedGroundChange(c, t, authority.Host, x, z);
                outcome = OnlineToolOutcome.Collected;
                townChanged = inventoryChanged = true;
            }
            else
            {
                CheckUnlockedTool(player.Tool, mask);
                if (ground is not null)
                {
                    if (ground.Kind == 3 && tool == Catalog.Axe || ground.Kind == 2 && tool == Catalog.Shovel)
                    {
                        if (guest)
                        {
                            await StageGroundRemoval(c, t, authority, player, ground);
                            return (ToolReply(command, revision, OnlineToolOutcome.RemovalRequested, item), false, false);
                        }
                        if (!TownItemActions.RemoveGround(town, player, actor, index)) throw new GameError(409, "tool-target-changed");
                        outcome = OnlineToolOutcome.SentToKoban;
                    }
                    else if (ground.Kind == 1 && tool == Catalog.Shovel)
                    {
                        if(guest&&ground.IsGenerated&&!ground.IsHostedFind)throw new GameError(409,"tool-yield-not-ready");
                        if (ground.IsHole)
                        {
                            town.Town.RemoveGround(index);
                            outcome = OnlineToolOutcome.Filled;
                        }
                        else if (!guest || ground.IsHostedFind && (item == 16 || item == 12))
                        {
                            if (!player.Receive(item)) throw new GameError(409, "visitor-pockets-full");
                            town.Town.RemoveGround(index);
                            inventoryChanged = true;
                            outcome = OnlineToolOutcome.Collected;
                        }
                        else
                        {
                            if (!TownItemActions.Dig(town, player, actor, index)) throw new GameError(409, "koban-capacity-exceeded");
                            outcome = OnlineToolOutcome.SentToKoban;
                        }
                    }
                    else throw new GameError(409, "tool-target-unavailable");
                    townChanged = true;
                    await MarkHostedGroundChange(c, t, authority.Host, x, z);
                }
                else if (tool == Catalog.Shovel)
                {
                    if (!TownItemActions.DigHole(town, player, actor, x, z)) throw new GameError(409, "digging-spot-blocked");
                    townChanged = true;
                    outcome = OnlineToolOutcome.Dug;
                    await MarkHostedGroundChange(c, t, authority.Host, x, z);
                }
                else
                {
                    item = tool == Catalog.FishingRod && WaterSurface.IsWater(town.Town, x, z) ? 14 :
                        tool == Catalog.BugNet && town.Town.At(x, z) == (int)Terrain.Grass ? 15 : 0;
                    if (item == 0) throw new GameError(409, "tool-target-unavailable");
                    int acreX = x / Town.ScreenTileSize, acreZ = z / Town.ScreenTileSize;
                    await TakeToolYield(c, t, authority.Host, item, acreX, acreZ, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
                    if (!player.Receive(item)) throw new GameError(409, "visitor-pockets-full");
                    inventoryChanged = true;
                    outcome = OnlineToolOutcome.Collected;
                }
            }
            return (ToolReply(command, revision + (inventoryChanged || !guest && townChanged ? 1 : 0), outcome, item), townChanged, inventoryChanged);
        }
        finally { town.Town.PlacedCount = baseCount; }
    }

    static void CheckUnlockedTool(int tool, int mask)
    {
        if (!Catalog.Has(tool, ItemFlags.Tool)) throw new GameError(409, "tool-required");
        if ((mask & (1 << tool)) == 0) throw new GameError(403, "tool-locked-in-town");
    }

    static bool IsWildTree(Town town, GroundItem ground)
    {
        if (ground.IsGenerated) return true;
        // Old generated trees used day zero. Normal planting uses the card's
        // calendar day and can also replace a tree on its original tile.
        if (ground.Day != 0 || ground.Owner != 0) return false;
        var original = new Town(town.Seed);
        int index = original.FindGround(ground.X, ground.Z, 3);
        return index >= 0 && original.Ground[index].Item == ground.Item;
    }

    static void RequireToolReach(GameState town, HostedSeat seat, int x, int z, GroundItem? ground, bool guest)
    {
        if (seat.Room != 0 || !town.Town.Inside(x, z) || Math.Abs(x - (int)seat.X) > 1 || Math.Abs(z - (int)seat.Z) > 1 ||
            town.HomeBlocks(x, z) || guest && town.AnyGardenContains(x, z)) throw new GameError(403, "tool-target-out-of-reach");
        float dx = x + .5f - seat.X, dz = z + .5f - seat.Z;
        if (dx * dx + dz * dz > 4 || town.Town.At(x, z) is (int)Terrain.Building or (int)Terrain.Cliff)
            throw new GameError(403, "tool-target-out-of-reach");
        // A tree or river occupies the endpoint. Check the path up to its edge.
        float step = 1;
        if (ground?.Kind == 3 || WaterSurface.IsWater(town.Town, x, z))
        {
            const float edge = .51f;
            var scale = Math.Max(Math.Abs(dx), Math.Abs(dz));
            if (scale <= edge) throw new GameError(403, "tool-target-out-of-reach");
            step = 1 - edge / scale;
        }
        if (!BuildingWorld.Segment(town, 0, seat.X, seat.Z, seat.X + dx * step, seat.Z + dz * step))
            throw new GameError(403, "tool-target-out-of-reach");
    }

    static async Task MarkHostedGroundChange(NpgsqlConnection c, NpgsqlTransaction t, Guid host, int x, int z)
    {
        await using var mark = Cmd(c, t, "INSERT INTO hosted_ground_changes(host,cell) VALUES($1,$2) ON CONFLICT DO NOTHING",
            host, z * Town.Width + x);
        await mark.ExecuteNonQueryAsync();
    }

    static async Task TakeToolYield(NpgsqlConnection c, NpgsqlTransaction t, Guid host, int item, int x, int z, long window)
    {
        await using var take = Cmd(c, t, """
            INSERT INTO hosted_tool_yields(host,resource,cell,yield_bucket) VALUES($1,$2,$3,$4)
            ON CONFLICT(host,resource,cell) DO UPDATE SET yield_bucket=excluded.yield_bucket
            WHERE hosted_tool_yields.yield_bucket<excluded.yield_bucket
            """, host, item, z * Town.Width + x, window);
        if (await take.ExecuteNonQueryAsync() != 1) throw new GameError(409, "tool-yield-not-ready");
    }

    static async Task<bool> SpawnHostedFinds(NpgsqlConnection c,NpgsqlTransaction t,Guid host,GameState world,int day)
    {
        await using(var mark=Cmd(c,t,"UPDATE hosted_towns SET ground_day=$2 WHERE host=$1 AND ground_day<$2",host,day))
            if(await mark.ExecuteNonQueryAsync()==0)return false;
        // Use positions separate from the archived card's daily spawns, so a
        // server-generated find can coexist with independent offline activity.
        bool changed=false;
        foreach(var (item,x,z) in new[]{(16,8+day%20,44),(12,55+day%15,43)})
        {
            if(world.AnyGardenContains(x,z)||world.Town.At(x,z)!=(int)Terrain.Grass||!world.CanWalk(x+.5f,z+.5f,0)||
                !world.Town.AddHostedFind(item,x,z,1))continue;
            await MarkHostedGroundChange(c,t,host,x,z);changed=true;
        }
        return changed;
    }
}
