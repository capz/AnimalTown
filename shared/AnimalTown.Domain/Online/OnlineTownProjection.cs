namespace AnimalTown.Online;

// The public world has its own allowlisted format. It is intentionally not a
// SaveCodec payload: credentials, other inventories, mail, balances, job ledgers
// and lost-and-found custody never enter these bytes.
public static class OnlineTownProjection
{
    public const int MaximumBytes = 96 * 1024;
    const int NamedMagic = 0x3557544f;
    const int OvernightMagic = 0x3457544f;
    const int Magic = 0x3357544f;
    const int PreviousMagic = 0x3257544f;
    public static int Write(GameState state, byte[] bytes) => Write(state, bytes, sceneryOnly: false);

    // Postcard recipients need outdoor scenery, not personal names, indoor
    // belongings, resident activity or shop state.
    public static int WritePostcardScene(GameState state, byte[] bytes) => Write(state, bytes, sceneryOnly: true);

    private static int Write(GameState state, byte[] bytes, bool sceneryOnly)
    {
        var w = new OnlinePacketWriter(bytes); var town = state.Town;
        byte overnight = sceneryOnly ? (byte)0 : (byte)state.HostedOvernightResidents;
        bool expanded = !sceneryOnly && (overnight != 0 || state.NpcVisitor(Town.LocalResidentCount) is SavedVisitor first &&
            state.NpcVisitor(Town.LocalResidentCount + 1)?.TownId == first.TownId);
        bool named = !sceneryOnly && town.ChosenName.Length != 0;
        w.Int(named ? NamedMagic : expanded ? OvernightMagic : Magic); w.Int(town.Seed); w.Long(unchecked((long)town.Jobs.TownId));
        w.Int(town.Day); w.Int(town.Month); w.Int(town.DaylightLocation);
        w.Int(town.Koban.X); w.Int(town.Koban.Z);
        w.Bytes(town.Tiles, 0, Town.Cells); w.Bytes(town.Elevation, 0, Town.Cells);
        w.Bytes(town.Paths.Packed, 0, TownPaths.PackedBytes);
        w.Bytes(town.Traffic.Visits, 0, town.Traffic.Visits.Length);
        state.CaptureProfile();
        for (int i = 0; i < GameState.ProfileCount; i++)
        {
            var p = state.Profiles[i]; w.Byte(p.Created ? (byte)1 : (byte)0); w.Text(sceneryOnly ? "" : p.Name, 32);
            var resident=sceneryOnly ? default : town.Jobs.Player(i);w.Long(unchecked((long)resident.Town));w.Long(unchecked((long)resident.Serial));
            w.Int(p.HousePlaced ? 1 : 0); w.Int(p.HouseX); w.Int(p.HouseZ); w.Int(p.HouseTier);
            w.Int(p.GardenTier); w.Int(p.Roof); w.Int(p.Wall); w.Int(p.Fence); w.Int(p.Mailbox); w.Int(p.Exterior);
        }
        for (int i = 0; i < BuildingWorld.Count; i++) w.Int(state.BuildingTypes[i]);
        for (int i = 0; i < Town.SavedVillagerCount; i++)
        {
            var v = town.Residents[i];
            var id = sceneryOnly ? new Jobs.JobIdentity(town.Jobs.TownId, (ulong)(i + 1)) : town.Jobs.Npc(i);
            w.Long(unchecked((long)id.Town)); w.Long(unchecked((long)id.Serial));
            w.Text(sceneryOnly ? "" : v.Name, 32); w.Text(sceneryOnly ? "" : v.Phrase, 64);
            w.Int(sceneryOnly ? 0 : town.Jobs.Species(i)); w.Int(sceneryOnly ? 0 : town.Jobs.Outfit(i));
            w.Int(v.HomeX); w.Int(v.HomeZ); w.Int(sceneryOnly ? 0 : v.Space);
            w.Int((int)((sceneryOnly ? v.HomeX : v.PosX) * 65536));
            w.Int((int)((sceneryOnly ? v.HomeZ : v.PosZ) * 65536));
            w.Int(sceneryOnly ? 0 : (int)(v.Yaw * 65536));
        }
        int visibleGround = 0;
        for (int i = 0; i < town.GroundCount; i++) if (town.Ground[i].Kind != 4) visibleGround++;
        w.Int(visibleGround);
        for (int i = 0; i < town.GroundCount; i++)
        {
            var g = town.Ground[i];
            if (g.Kind == 4) continue;
            // Custody is private. Ordinary visible ground objects are public.
            w.Int(g.Item); w.Int(g.X); w.Int(g.Z); w.Int(g.PackedKind);
        }
        int visiblePlacements = 0;
        for (int i = 0; i < town.PlacedCount; i++)
            if (!sceneryOnly || town.Placed[i].Room == 0) visiblePlacements++;
        w.Int(visiblePlacements);
        for (int i = 0; i < town.PlacedCount; i++)
        {
            var p = town.Placed[i];
            if (sceneryOnly && p.Room != 0) continue;
            w.Int(p.Item); w.Int(p.X); w.Int(p.Z); w.Int(p.TransformWord); w.Int(p.Room); w.Int(p.Owner);
        }
        w.Int(sceneryOnly ? 0 : town.StockCount); w.Int(sceneryOnly ? 0 : town.Shop.Revision);
        if (!sceneryOnly) for (int i = 0; i < town.StockCount; i++) w.Int(town.Stock[i]);
        for (int i = 0; i < TownShop.StoredSaleCount; i++)
        {
            w.Int(sceneryOnly ? 0 : town.Shop.SaleItems[i]); w.Int(sceneryOnly ? 0 : town.Shop.SalePrices[i]);
            w.Int(sceneryOnly ? 0 : town.Shop.SaleOwners[i]);
        }
        if (sceneryOnly)
        {
            w.Byte(0); w.Long(0); w.Long(0); w.Byte(0);
            return w.Count;
        }
        w.Byte(town.LegacyResidentPresent ? (byte)1 : (byte)0);
        w.Long(unchecked((long)state.HostedNpcAway.Town)); w.Long(unchecked((long)state.HostedNpcAway.Serial));
        int guests = 0;
        for (int slot = Town.LocalResidentCount; slot < Town.NpcActorCount; slot++)
            if (state.NpcVisitor(slot).HasValue) guests++;
        w.Byte((byte)guests);
        for (int slot = Town.LocalResidentCount; slot < Town.NpcActorCount; slot++)
        {
            if (state.NpcVisitor(slot) is not SavedVisitor guest) continue;
            var actor = town.NpcAt(slot);
            w.Long(unchecked((long)guest.TownId)); w.Byte((byte)guest.Slot);
            w.Long(unchecked((long)guest.Identity.Town)); w.Long(unchecked((long)guest.Identity.Serial));
            w.Text(guest.Name, 32); w.Text(guest.Catchphrase, 64); w.Int(guest.Species); w.Int(guest.Outfit);
            w.Int(actor.Space); w.Int((int)(actor.PosX * 65536)); w.Int((int)(actor.PosZ * 65536)); w.Int((int)(actor.Yaw * 65536));
        }
        if (expanded || named) w.Byte(overnight);
        if (named) w.Text(town.ChosenName, 16);
        if (w.Count > MaximumBytes) throw new InvalidOperationException("Public town exceeds its bound.");
        return w.Count;
    }

    public static GameState Read(byte[] bytes, int count)
    {
        if (count > MaximumBytes) throw new InvalidOperationException("Public town exceeds its bound.");
        var r = new OnlinePacketReader(bytes, 0, count);
        int Range(int minimum, int maximum) { int value = r.Int(); if (value < minimum || value > maximum) throw new InvalidOperationException("Invalid public town field."); return value; }
        int Item(bool empty = true) => Range(empty ? 0 : 1, Catalog.Items.Length - 1);
        int format = r.Int();
        if (format is not (NamedMagic or OvernightMagic or Magic or PreviousMagic)) throw new InvalidOperationException("Unsupported public town.");
        int seed = r.Int(); ulong identity = unchecked((ulong)r.Long());
        if (identity == 0) throw new InvalidOperationException("Public town identity is missing.");
        var state = new GameState(seed,generateTown:false) { IsOnlineProjection = true }; var town = state.Town;
        town.Jobs.Initialize(identity); town.Day = r.Int(); town.Month = r.Int(); town.DaylightLocation = Range(0, DaylightLocations.Count);
        int kobanX = r.Int(), kobanZ = r.Int(); town.Koban.Restore(kobanX, kobanZ);
        r.Bytes(town.Tiles, 0, Town.Cells); r.Bytes(town.Elevation, 0, Town.Cells);
        for (int i = 0; i < Town.Cells; i++) if (town.Tiles[i] > (byte)Terrain.CoastWest) throw new InvalidOperationException("Invalid public terrain.");
        r.Bytes(town.Paths.Packed, 0, TownPaths.PackedBytes); town.Paths.Validate();
        r.Bytes(town.Traffic.Visits, 0, town.Traffic.Visits.Length);
        state.OnlineResidents=new Jobs.JobIdentity[GameState.ProfileCount];
        for (int i = 0; i < GameState.ProfileCount; i++)
        {
            var p = state.Profiles[i]; int created = r.Byte(); if (created > 1) throw new InvalidOperationException("Invalid public resident.");
            p.Created = created == 1; p.Name = r.Text(32);
            state.OnlineResidents[i]=new Jobs.JobIdentity(unchecked((ulong)r.Long()),unchecked((ulong)r.Long()));
            p.HousePlaced = Range(0, 1) == 1;
            p.HouseX = Range(0, Town.Width - 1); p.HouseZ = Range(0, Town.Height - 1); p.HouseTier = Range(0, 5);
            p.GardenTier = Range(0, 4); p.Roof = Range(0, 255); p.Wall = Range(0, 255); p.Fence = Range(0, 255);
            p.Mailbox = Range(0, 255); p.Exterior = Range(0, 255);
            Array.Clear(p.Pockets, 0, p.Pockets.Length); Array.Clear(p.Mail, 0, p.Mail.Length); Array.Clear(p.Owned, 0, p.Owned.Length);
        }
        for (int i = 0; i < BuildingWorld.Count; i++) state.BuildingTypes[i] = (byte)Range(0, BuildingCatalog.Count - 1);
        for (int i = 0; i < Town.SavedVillagerCount; i++)
        {
            var id = new Jobs.JobIdentity(unchecked((ulong)r.Long()), unchecked((ulong)r.Long()));
            if (!id.IsValid) throw new InvalidOperationException("Invalid public resident identity.");
            town.Jobs.SetNpcIdentity(i, id); var v = town.Residents[i]; v.Name = r.Text(32); v.Phrase = r.Text(64);
            town.Jobs.NpcSpecies[i] = Range(0, ModelResidencyDemand.SpeciesCount - 1); town.Jobs.SetOutfit(i, Item());
            v.HomeX = Range(0, Town.Width - 1); v.HomeZ = Range(0, Town.Height - 1); v.Space = r.Int();
            if (!BuildingWorld.ValidSpace(v.Space)) throw new InvalidOperationException("Invalid public room.");
            v.PosX = Range(0, Town.Width * 65536 - 1) / 65536f; v.PosZ = Range(0, Town.Height * 65536 - 1) / 65536f;
            v.X = (int)v.PosX; v.Z = (int)v.PosZ; v.Yaw = r.Int() / 65536f;
        }
        town.GroundCount = Range(0, town.Ground.Length);
        for (int i = 0; i < town.GroundCount; i++)
        { var g = town.Ground[i]; g.Item = Item(); g.X = Range(0, Town.Width - 1); g.Z = Range(0, Town.Height - 1); g.RestoreKind(Range(0, 12)); }
        town.PlacedCount = Range(0, town.Placed.Length);
        for (int i = 0; i < town.PlacedCount; i++)
        { var p = town.Placed[i]; p.Item = Item(false); p.X = Range(0, Town.Width - 1); p.Z = Range(0, Town.Height - 1); p.TransformWord = r.Int(); p.Room = r.Int(); p.Owner = Range(0, GameState.SharedPlacementOwner); if (!BuildingWorld.ValidSpace(p.Room)||p.Owner==GameState.SharedPlacementOwner&&p.Room!=0) throw new InvalidOperationException("Invalid public room."); }
        town.StockCount = Range(0, town.Stock.Length); town.Shop.Revision = Range(0, int.MaxValue);
        for (int i = 0; i < town.StockCount; i++) town.Stock[i] = Item();
        for (int i = 0; i < TownShop.StoredSaleCount; i++) { town.Shop.SaleItems[i] = Item(); town.Shop.SalePrices[i] = Range(0, GameState.WalletLimit); town.Shop.SaleOwners[i] = Range(0, GameState.ProfileCount - 1); }
        if (format is NamedMagic or OvernightMagic or Magic)
        {
            int legacy = r.Byte();
            var away = new Jobs.JobIdentity(unchecked((ulong)r.Long()), unchecked((ulong)r.Long()));
            int guests = r.Byte();
            if (legacy > 1 || guests + legacy > Town.VisitorCount ||
                (!away.IsEmpty && (!away.IsValid || town.Jobs.FindNpc(away) < 0)))
                throw new InvalidOperationException("Invalid public visitor roster.");
            var records = new SavedVisitor[guests];
            var poses = new ActorLocation[guests];
            for (int i = 0; i < guests; i++)
            {
                ulong homeTown = unchecked((ulong)r.Long()); int npc = r.Byte();
                var visitor = new Jobs.JobIdentity(unchecked((ulong)r.Long()), unchecked((ulong)r.Long()));
                string name = r.Text(32), phrase = r.Text(64);
                int species = Range(0, ModelResidencyDemand.SpeciesCount - 1), outfit = Item();
                int room = r.Int(); float x = Range(0, Town.Width * 65536 - 1) / 65536f;
                float z = Range(0, Town.Height * 65536 - 1) / 65536f, yaw = r.Int() / 65536f;
                if (homeTown == 0 || homeTown == identity || npc >= Town.LocalResidentCount || !visitor.IsValid ||
                    name.Length == 0 || !BuildingWorld.CanVisitPublicSpace(room) || town.Jobs.FindNpc(visitor) >= 0 ||
                    i > 0 && (records[i - 1].Identity == visitor || records[i - 1].TownId == homeTown &&
                        (format != OvernightMagic && format != NamedMagic || records[i - 1].Slot == npc)))
                    throw new InvalidOperationException("Invalid public visitor.");
                records[i] = new SavedVisitor(homeTown, npc, visitor, name, phrase, species, outfit);
                poses[i] = new ActorLocation(room, x, z, yaw);
            }
            int overnight = format is NamedMagic or OvernightMagic ? r.Byte() : 0;
            if (overnight >= 1 << Town.LocalResidentCount)
                throw new InvalidOperationException("Invalid overnight resident roster.");
            state.SetHostedNpcVisitors(records, away, 0, legacy == 1, overnight);
            for (int i = 0; i < guests; i++)
            {
                int slot = Town.LocalResidentCount + legacy + i;
                if (state.NpcVisitor(slot)?.Identity != records[i].Identity)
                    throw new InvalidOperationException("Public visitor did not fit its seat.");
                var actor = town.NpcAt(slot); var pose = poses[i];
                actor.Space = pose.Space.Value; actor.PosX = pose.X; actor.PosZ = pose.Z; actor.Yaw = pose.Yaw;
                actor.X = (int)actor.PosX; actor.Z = (int)actor.PosZ;
            }
        }
        if (format == NamedMagic) town.RestoreName(r.Text(16));
        r.End();
        // Public house fields are independent of the recipient's private self.
        var owner = state.Profiles[0]; state.HousePlaced = owner.HousePlaced; state.HouseTier = owner.HouseTier; state.GardenTier = owner.GardenTier;
        town.HouseX = owner.HouseX; town.HouseZ = owner.HouseZ;
        state.Roof = owner.Roof; state.Wall = owner.Wall; state.Fence = owner.Fence; state.Mailbox = owner.Mailbox; state.Exterior = owner.Exterior;
        state.Wallet = 0; state.Savings = 0; state.Debt = 0; state.MailCount = 0;
        Array.Clear(state.Pockets, 0, state.Pockets.Length); Array.Clear(state.Mail, 0, state.Mail.Length); Array.Clear(state.Owned, 0, state.Owned.Length);
        town.NotifyTerrainChanged(); town.NotifyObjectsChanged(); return state;
    }

    public static void Update(GameState target,GameState source)
    {
        if(!target.IsOnlineProjection||!source.IsOnlineProjection||target.Town.Jobs.TownId!=source.Town.Jobs.TownId||target.Town.Seed!=source.Town.Seed)
            throw new InvalidOperationException("The live town changed identity.");
        var a=target.Town;var b=source.Town;bool terrainChanged=false;
        if(b.ChosenName.Length!=0&&a.ChosenName!=b.ChosenName)a.RestoreName(b.ChosenName);
        for(int i=0;i<Town.Cells;i++)if(a.Tiles[i]!=b.Tiles[i]||a.Elevation[i]!=b.Elevation[i]){terrainChanged=true;break;}
        Array.Copy(b.Tiles,a.Tiles,Town.Cells);Array.Copy(b.Elevation,a.Elevation,Town.Cells);
        bool pathsChanged=false;for(int i=0;i<TownPaths.PackedBytes;i++)if(a.Paths.Packed[i]!=b.Paths.Packed[i]){pathsChanged=true;break;}
        if(pathsChanged){a.Paths.Clear();Array.Copy(b.Paths.Packed,a.Paths.Packed,TownPaths.PackedBytes);}
        Array.Copy(b.Traffic.Visits,a.Traffic.Visits,a.Traffic.Visits.Length);
        a.CalendarZone=b.CalendarZone;
        Array.Copy(b.EventReceipts,a.EventReceipts,TownEventCalendar.EventCount);
        a.Day=b.Day;a.Month=b.Month;a.DaylightLocation=b.DaylightLocation;a.Koban.Restore(b.Koban.X,b.Koban.Z);
        for(int i=0;i<GameState.ProfileCount;i++)
        {
            var p=target.Profiles[i];var q=source.Profiles[i];p.Created=q.Created;p.Name=q.Name;p.HousePlaced=q.HousePlaced;p.HouseX=q.HouseX;p.HouseZ=q.HouseZ;
            p.HouseTier=q.HouseTier;p.GardenTier=q.GardenTier;p.Roof=q.Roof;p.Wall=q.Wall;p.Fence=q.Fence;p.Mailbox=q.Mailbox;p.Exterior=q.Exterior;
            target.OnlineResidents![i]=source.OnlineResidents![i];
        }
        target.HousePlaced=source.HousePlaced;target.HouseTier=source.HouseTier;target.GardenTier=source.GardenTier;
        a.HouseX=b.HouseX;a.HouseZ=b.HouseZ;target.Roof=source.Roof;target.Wall=source.Wall;target.Fence=source.Fence;target.Mailbox=source.Mailbox;target.Exterior=source.Exterior;
        Array.Copy(source.BuildingTypes,target.BuildingTypes,source.BuildingTypes.Length);
        for(int i=0;i<Town.SavedVillagerCount;i++)
        {
            var p=a.Residents[i];var q=b.Residents[i];a.Jobs.SetNpcIdentity(i,b.Jobs.Npc(i));a.Jobs.NpcSpecies[i]=b.Jobs.Species(i);a.Jobs.SetOutfit(i,b.Jobs.Outfit(i));
            p.Name=q.Name;p.Phrase=q.Phrase;p.HomeX=q.HomeX;p.HomeZ=q.HomeZ;p.Space=q.Space;p.PosX=q.PosX;p.PosZ=q.PosZ;p.X=q.X;p.Z=q.Z;p.Yaw=q.Yaw;
        }
        a.GroundCount=b.GroundCount;
        for(int i=0;i<b.GroundCount;i++){var p=a.Ground[i];var q=b.Ground[i];p.Item=q.Item;p.X=q.X;p.Z=q.Z;p.Kind=q.Kind;p.Wrapped=q.Wrapped;}
        a.PlacedCount=b.PlacedCount;
        for(int i=0;i<b.PlacedCount;i++)a.Placed[i].Copy(b.Placed[i]);
        a.StockCount=b.StockCount;Array.Copy(b.Stock,a.Stock,b.Stock.Length);a.Shop.Revision=b.Shop.Revision;
        Array.Copy(b.Shop.SaleItems,a.Shop.SaleItems,TownShop.StoredSaleCount);Array.Copy(b.Shop.SalePrices,a.Shop.SalePrices,TownShop.StoredSaleCount);Array.Copy(b.Shop.SaleOwners,a.Shop.SaleOwners,TownShop.StoredSaleCount);
        var visitors = new SavedVisitor[Town.VisitorCount];
        int guestCount = 0;
        for (int slot = Town.LocalResidentCount; slot < Town.NpcActorCount; slot++)
            if (source.NpcVisitor(slot) is SavedVisitor visitor) visitors[guestCount++] = visitor;
        if (guestCount != visitors.Length) Array.Resize(ref visitors, guestCount);
        target.SetHostedNpcVisitors(visitors, source.HostedNpcAway, 0, b.LegacyResidentPresent, source.HostedOvernightResidents);
        for (int slot = Town.LocalResidentCount; slot < Town.NpcActorCount; slot++)
        {
            if (!target.NpcVisitor(slot).HasValue) continue;
            var actor = a.NpcAt(slot); var pose = b.NpcAt(slot);
            actor.Space = pose.Space; actor.PosX = pose.PosX; actor.PosZ = pose.PosZ; actor.Yaw = pose.Yaw;
            actor.X = pose.X; actor.Z = pose.Z;
        }
        if(terrainChanged)a.NotifyTerrainChanged();a.NotifyObjectsChanged();a.NotifyCastersChanged();
    }
}
