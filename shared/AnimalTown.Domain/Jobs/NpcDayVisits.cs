namespace AnimalTown.Jobs;

// The home record reserves the belongings. The destination's copy owns the
// simulated changes until home acknowledges their return.
public sealed class NpcDayVisit
{
    public JobIdentity Id { get; internal set; }
    public ulong Destination { get; internal set; }
    public SavedVisitor Guest { get; internal set; }
    public JobPersonality Personality { get; internal set; }
    public long Departure { get; internal set; }
    public long ReturnAt { get; internal set; }
    public int Bells { get; internal set; }
    public int ItemCount { get; internal set; }
    internal readonly int[] Items = new int[TownShop.NpcCapacity];
    internal bool Bought, GaveGift, ReceivedGift;
    internal JobIdentity GiftRecipient;
    internal int GiftItem;
    internal int DisplaySlot = -1, DisplayItem;
    internal bool Active(long now) => now >= Departure && now < ReturnAt;
    public int Item(int slot) => (uint)slot < ItemCount ? Items[slot] : 0;
}

public sealed partial class OfflineJobLedger
{
    private const int VisitDecisionCapacity = 8;
    private const int SecondsPerDay = 86400;
    private const int RolloverSeconds = TownClock.DayRolloverMinute * 60;
    private int visitDecisionDay = -1;
    private readonly ulong[] visitDecisions = new ulong[VisitDecisionCapacity];
    private readonly int[] lastVisitDay = new int[Town.LocalResidentCount];
    private readonly ulong[] visitFriend = new ulong[Town.LocalResidentCount];
    private readonly NpcDayVisit?[] inboundVisits = new NpcDayVisit[Town.VisitorCount];
    public NpcDayVisit? OutboundVisit { get; private set; }
    public bool HasUnsettledNpcVisits
    {
        get { if (OutboundVisit != null) return true; foreach (var visit in inboundVisits) if (visit != null) return true; return false; }
    }
    public bool HasExpiredIncomingNpcVisit(long now)
    {foreach(var visit in inboundVisits)if(visit!=null&&now>=visit.ReturnAt)return true;return false;}

    public NpcDayVisit? IncomingVisit(ulong home)
    {
        foreach (var visit in inboundVisits)
            if (visit?.Guest.TownId == home) return visit;
        return null;
    }

    public bool ClearExpiredOrphanNpcVisit(SavedNpcVisitGrant source,long now)
    {
        var visit=IncomingVisit(source.TownId);
        if(visit==null||visit.Destination!=TownId||now<visit.ReturnAt||source.OutboundId==visit.Id)return false;
        ClearVisit(visit);return true;
    }

    internal NpcDayVisit? ActiveVisit(JobIdentity resident, long now)
    {
        foreach (var visit in inboundVisits)
            if (visit?.Guest.Identity == resident && visit.Active(now)) return visit;
        return null;
    }

    internal int ActiveVisitCount(long now)
    {
        int count = 0;
        foreach (var visit in inboundVisits)
            if (visit != null && visit.Active(now)) count++;
        return count;
    }

    internal SavedVisitor[] ActiveVisitors(long now)
    {
        var result = new SavedVisitor[ActiveVisitCount(now)];
        int at = 0;
        foreach (var visit in inboundVisits)
            if (visit != null && visit.Active(now)) result[at++] = visit.Guest;
        return result;
    }

    internal bool AwayOnVisit(int npc, long now) => OutboundVisit?.Guest.Slot == npc && OutboundVisit.Active(now);
    internal bool VisitBelongingsReserved(int npc) => OutboundVisit?.Guest.Slot == npc;
    private static int VisitDay(long now) => (int)((now - RolloverSeconds) / SecondsPerDay);
    private static bool DepartureWindow(long now) => now % SecondsPerDay >= 8 * 3600 && now % SecondsPerDay < 16 * 3600;

    public bool HasVisitReturn(ulong otherTown, long now) =>
        IncomingVisit(otherTown) is { } incoming && now >= incoming.ReturnAt ||
        OutboundVisit is { } outgoing && outgoing.Destination == otherTown && now >= outgoing.ReturnAt;

    private bool CanConsider(ulong otherTown, long now)
    {
        if (!DepartureWindow(now) || NpcMove.Pending) return false;
        int day = VisitDay(now);
        if (day < visitDecisionDay) return false;
        return day > visitDecisionDay || Array.IndexOf(visitDecisions, otherTown) < 0 && visitDecisions[^1] == 0;
    }

    internal bool ConsiderVisit(GameState home, GameState destination, long now)
    {
        var host = destination.Town.Jobs;
        if (HostedNpcAuthorityId.Length != 0 || !RecordVisitOpportunity(home, host, now)) return false;
        if (destination.NpcVisitSeatLimit(now) <= 0 || Array.IndexOf(host.inboundVisits, null) < 0 || !CanAllocate(1)) return true;
        var visit = PlanVisit(home, destination, now);
        if (visit == null) return true;
        int selected = visit.Guest.Slot;
        var shop = home.Town.Shop;
        visit.Bells = shop.NpcWallet[selected]; visit.ItemCount = shop.NpcCount[selected];
        Array.Copy(shop.NpcItems, selected * TownShop.NpcCapacity, visit.Items, 0, visit.ItemCount);
        OutboundVisit = visit;
        return true;
    }

    // The same calendar and resident choice drive both modes. The hosted
    // adapter persists the returned itinerary and owns its shared seat.
    public bool ConsiderHostedSightseeing(GameState home, GameState destination, long now, int busyResidents, out NpcDayVisit? visit)
    {
        visit = null;
        if (HostedNpcAuthorityId.Length == 0 || !RecordVisitOpportunity(home, destination.Town.Jobs, now)) return false;
        visit = PlanVisit(home, destination, now, hosted: true, busyResidents: busyResidents);
        return true;
    }

    private bool RecordVisitOpportunity(GameState home, OfflineJobLedger host, long now)
    {
        if (home.Town.Jobs != this || !Initialized || !host.Initialized || host.TownId == TownId ||
            OutboundVisit != null || host.NpcMove.Pending || !CanConsider(host.TownId, now)) return false;
        foreach (var profile in home.Profiles)
            if (profile.Created && profile.Tutorial < 7) return false;
        int day = VisitDay(now);
        if (day != visitDecisionDay)
        {
            Array.Clear(visitDecisions, 0, visitDecisions.Length);
            visitDecisionDay = day;
        }
        visitDecisions[Array.IndexOf(visitDecisions, 0UL)] = host.TownId;
        return true;
    }

    private NpcDayVisit? PlanVisit(GameState home, GameState destination, long now, bool hosted = false, int busyResidents = 0)
    {
        var host = destination.Town.Jobs;
        int day = VisitDay(now);
        int selected = -1, best = -1;
        for (int npc = 0; npc < Town.LocalResidentCount; npc++)
        {
            var identity = Npc(npc);
            if ((busyResidents & (1 << npc)) != 0 || lastVisitDay[npc] != 0 && day - lastVisitDay[npc] < 3 || host.FindNpc(identity) >= 0 ||
                host.FindPlayer(identity) >= 0 || host.PermanentlyRemoved(identity) || HasVisitConflict(identity)) continue;
            int personality = (int)home.Town.JobState.Resident(npc).Personality;
            uint draw = VisitDraw(host.TownId, identity.Serial ^ identity.Town, day);
            // Peppy residents are likeliest to take an outing. Familiarity
            // contributes fewer points than personality or individual taste.
            int enthusiasm = personality switch { 1 => 42, 3 => 33, 5 => 31, 2 => 15, 4 => 18, _ => 26 };
            if (NativeFruit != host.NativeFruit && (personality == 0 || personality == 3)) enthusiasm += 6;
            if (visitFriend[npc] == host.TownId) enthusiasm += 4;
            if (Array.IndexOf(KnownNpcTowns, host.TownId) >= 0) enthusiasm += 2;
            int score = enthusiasm + (int)(draw % 18);
            if (score > best) { best = score; selected = npc; }
        }
        if (selected < 0 || VisitDraw(TownId, host.TownId, day) % 100 >= best) return null;

        var resident = home.Town.Residents[selected];
        var temperament = home.Town.JobState.Resident(selected).Personality;
        var id = hosted ? Npc(selected) : Allocate();
        long evening = (now / SecondsPerDay) * SecondsPerDay + 21 * 3600;
        uint itinerary = VisitDraw(host.TownId, id.Serial, day);
        long duration = (2 + itinerary % 4) * 3600L;
        if (temperament is JobPersonality.Peppy or JobPersonality.Normal) duration += 2 * 3600;
        var visit = new NpcDayVisit
        {
            Id = id, Destination = host.TownId, Departure = now, ReturnAt = itinerary % 3 == 0 ? evening : Math.Min(evening, now + duration),
            Guest = new SavedVisitor(TownId, selected, Npc(selected), resident.Name, resident.Phrase, Species(selected), Outfit(selected)),
            Personality = temperament
        };
        lastVisitDay[selected] = day;
        return visit;
    }

    internal void MergeHostedVisitCooldowns(OfflineJobLedger hosted)
    {
        for (int slot = 0; slot < lastVisitDay.Length; slot++)
        {
            int remote = hosted.FindNpc(Npc(slot));
            if ((uint)remote >= hosted.lastVisitDay.Length || hosted.lastVisitDay[remote] < lastVisitDay[slot]) continue;
            lastVisitDay[slot] = hosted.lastVisitDay[remote];
            if (hosted.visitFriend[remote] != 0) visitFriend[slot] = hosted.visitFriend[remote];
        }
    }

    internal void RememberVisitFriend(int npc, ulong town) => visitFriend[npc] = town;

    private bool HasVisitConflict(JobIdentity identity)
    {
        foreach (var job in Jobs)
            if (job.Status is >= JobStatus.Active and <= JobStatus.ReadyToReport &&
                (job.Requester == identity || job.Target == identity || job.NextBorrower == identity)) return true;
        foreach (var reward in Rewards)
            if (reward.State == JobRewardState.Owed && reward.Giver == identity) return true;
        return false;
    }

    internal static uint VisitDraw(ulong a, ulong b, int day)
    {
        unchecked
        {
            ulong x = a ^ (b * 0x9e3779b97f4a7c15UL) ^ ((uint)day * 0x94d049bb133111ebUL);
            x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9UL;
            return (uint)(x ^ (x >> 27) ^ (x >> 32));
        }
    }

    internal bool AdmitVisit(NpcDayVisit grant)
    {
        if (grant.Destination != TownId || IncomingVisit(grant.Guest.TownId) != null ||
            FindNpc(grant.Guest.Identity) >= 0 || FindPlayer(grant.Guest.Identity) >= 0 || PermanentlyRemoved(grant.Guest.Identity)) return false;
        int slot = Array.IndexOf(inboundVisits, null);
        if (slot < 0) return false;
        var visit = new NpcDayVisit
        {
            Id = grant.Id, Destination = TownId, Guest = grant.Guest, Personality = grant.Personality,
            Departure = grant.Departure, ReturnAt = grant.ReturnAt, Bells = grant.Bells, ItemCount = grant.ItemCount
        };
        Array.Copy(grant.Items, visit.Items, visit.ItemCount);
        inboundVisits[slot] = visit;
        return true;
    }

    internal void SettleVisit(GameState home, NpcDayVisit? receipt)
    {
        var grant = OutboundVisit!;
        if (receipt != null)
        {
            int npc = grant.Guest.Slot, offset = npc * TownShop.NpcCapacity;
            var shop = home.Town.Shop;
            // Daily home allowances can accrue while the copied wallet is away.
            shop.NpcWallet[npc] = Math.Min(20000, receipt.Bells + Math.Max(0, shop.NpcWallet[npc] - grant.Bells));
            Array.Clear(shop.NpcItems, offset, TownShop.NpcCapacity);
            Array.Copy(receipt.Items, 0, shop.NpcItems, offset, receipt.ItemCount);
            shop.NpcCount[npc] = receipt.ItemCount;
            if (receipt.GaveGift || receipt.ReceivedGift) visitFriend[npc] = receipt.Destination;
        }
        OutboundVisit = null;
    }

    internal void ClearVisit(NpcDayVisit visit)
    {
        int slot = Array.IndexOf(inboundVisits, visit);
        if (slot >= 0) inboundVisits[slot] = null;
    }

    private void WriteVisits(JobWireWriter w)
    {
        w.Int(visitDecisionDay);
        foreach (ulong town in visitDecisions) w.ULong(town);
        for (int i = 0; i < lastVisitDay.Length; i++) { w.Int(lastVisitDay[i]); w.ULong(visitFriend[i]); }
        WriteVisit(w, OutboundVisit);
        foreach (var visit in inboundVisits) WriteVisit(w, visit);
    }

    private static void WriteVisit(JobWireWriter w, NpcDayVisit? visit)
    {
        w.Key(visit?.Id ?? default);
        if (visit == null) return;
        w.ULong(visit.Destination); w.Key(visit.Guest.Identity); w.Int(visit.Guest.Slot);
        w.Text(visit.Guest.Name); w.Text(visit.Guest.Catchphrase); w.Int(visit.Guest.Species); w.Int(visit.Guest.Outfit);
        w.Int((int)visit.Personality); w.Long(visit.Departure); w.Long(visit.ReturnAt);
        w.Int(visit.Bells); w.Int(visit.ItemCount);
        for (int i = 0; i < visit.ItemCount; i++) w.Int(visit.Items[i]);
        w.Int((visit.Bought ? 1 : 0) | (visit.GaveGift ? 2 : 0) | (visit.ReceivedGift ? 4 : 0));
        if (visit.GaveGift) { w.Key(visit.GiftRecipient); w.Int(visit.GiftItem); }
    }

    private void ReadVisits(JobWireReader r, int version)
    {
        OutboundVisit = null;
        visitDecisionDay = -1;
        Array.Clear(visitDecisions, 0, visitDecisions.Length);
        Array.Clear(lastVisitDay, 0, lastVisitDay.Length);
        Array.Clear(visitFriend, 0, visitFriend.Length);
        Array.Clear(inboundVisits, 0, inboundVisits.Length);
        if (version < 14) return;
        visitDecisionDay = r.Range(-1, int.MaxValue);
        for (int i = 0; i < visitDecisions.Length; i++) visitDecisions[i] = r.ULong();
        for (int i = 0; i < lastVisitDay.Length; i++) { lastVisitDay[i] = r.Range(0, int.MaxValue); visitFriend[i] = r.ULong(); }
        OutboundVisit = ReadVisit(r, true);
        for (int i = 0; i < inboundVisits.Length; i++)
        {
            var visit = ReadVisit(r, false);
            if (visit != null && IncomingVisit(visit.Guest.TownId) != null) throw new InvalidOperationException("Duplicate visitor source");
            inboundVisits[i] = visit;
        }
    }

    private NpcDayVisit? ReadVisit(JobWireReader r, bool outgoing)
    {
        var id = r.Key();
        if (id.IsEmpty) return null;
        ulong destination = r.ULong();
        var identity = r.Key(false);
        int npc = r.Range(0, Town.LocalResidentCount - 1);
        var guest = new SavedVisitor(id.Town, npc, identity, r.Text(24), r.Text(32),
            r.Range(0, ModelResidencyDemand.SpeciesCount - 1), r.Range(0, Catalog.Items.Length - 1));
        var visit = new NpcDayVisit
        {
            Id = id, Destination = destination, Guest = guest, Personality = (JobPersonality)r.Range(0, 5),
            Departure = r.Long(), ReturnAt = r.Long(), Bells = r.Range(0, 20000), ItemCount = r.Range(0, TownShop.NpcCapacity)
        };
        for (int i = 0; i < visit.ItemCount; i++) visit.Items[i] = r.Range(1, Catalog.Items.Length - 1);
        int flags = r.Range(0, outgoing ? 0 : 7);
        visit.Bought = (flags & 1) != 0; visit.GaveGift = (flags & 2) != 0; visit.ReceivedGift = (flags & 4) != 0;
        if (visit.GaveGift) { visit.GiftRecipient = r.Key(false); visit.GiftItem = r.Range(1, Catalog.Items.Length - 1); }
        if (destination == 0 || destination == id.Town || TownId != (outgoing ? id.Town : destination) ||
            (outgoing ? id.Serial >= nextSerial || Npc(npc) != identity : FindNpc(identity) >= 0 || FindPlayer(identity) >= 0) ||
            guest.Name.Length == 0 || visit.Departure < SecondsPerDay || visit.ReturnAt <= visit.Departure ||
            visit.ReturnAt - visit.Departure > SecondsPerDay)
            throw new InvalidOperationException("Invalid saved NPC visit");
        return visit;
    }
}

public sealed partial class OfflineTownTravel
{
    public GameState ReconcileNpcVisits(ulong playingTown, long now)
    {
        TakeSnapshots(out var a, out var b);
        if (playingTown != a.Town.Jobs.TownId && playingTown != b.Town.Jobs.TownId)
            throw new InvalidOperationException("The selected town card changed");
        now = Math.Max(now, Math.Max(a.Town.Jobs.Watermark, b.Town.Jobs.Watermark));
        if (now >= 86400)
        {
            a.AdvanceNpcVisitClock(now); b.AdvanceNpcVisitClock(now);
            ReconcileVisit(first, a, second, b, now);
            ReconcileVisit(second, b, first, a, now);
        }
        knownFirst = a; knownSecond = b;
        return playingTown == a.Town.Jobs.TownId ? a : b;
    }

    private static void ReconcileVisit(SaveRepository homeRepository, GameState home, SaveRepository hostRepository, GameState host, long now)
    {
        var source = home.Town.Jobs;
        var destination = host.Town.Jobs;
        var grant = source.OutboundVisit;
        var receipt = destination.IncomingVisit(source.TownId);
        if (grant?.Destination == destination.TownId && now >= grant.ReturnAt)
        {
            if (receipt?.Id == grant.Id && (receipt.Guest.Identity != grant.Guest.Identity || receipt.Guest.Slot != grant.Guest.Slot ||
                receipt.Departure != grant.Departure || receipt.ReturnAt != grant.ReturnAt))
                throw new InvalidOperationException("The saved NPC visit receipts disagree");
            source.SettleVisit(home, receipt?.Id == grant.Id ? receipt : null);
            SaveChecked(homeRepository, home);
            grant = null;
        }
        if (receipt != null && now >= receipt.ReturnAt && receipt.Id != grant?.Id)
        {
            destination.ClearVisit(receipt);
            SaveChecked(hostRepository, host);
            receipt = null;
        }
        if (grant == null && source.ConsiderVisit(home, host, now))
        {
            SaveChecked(homeRepository, home);
            grant = source.OutboundVisit;
        }
        if (grant?.Destination == destination.TownId && grant.Active(now) && receipt == null && !destination.NpcMove.Pending &&
            host.NpcGuestCapacity > destination.ActiveVisitCount(now) && destination.AdmitVisit(grant))
            SaveChecked(hostRepository, host);
    }
}
