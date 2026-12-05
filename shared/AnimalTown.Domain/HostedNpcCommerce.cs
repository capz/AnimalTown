using AnimalTown.Jobs;

namespace AnimalTown;

// The hosted writer holds both town locks throughout the simulation batch.
// The private home archive and destination changes commit together, with the
// visit record retaining which activities already happened on this trip.
public sealed class HostedNpcCommerce
{
    private readonly GameState home;
    private readonly int slot;
    private readonly int startingActivities;
    internal NpcDayVisit Visit { get; }
    private int Activities => (Visit.Bought ? 1 : 0) | (Visit.GaveGift ? 2 : 0) | (Visit.ReceivedGift ? 4 : 0);

    public HostedNpcCommerce(GameState home, ulong destination, SavedVisitor guest, long departure, int[]? progress)
    {
        this.home = home;
        slot = guest.Slot;
        if (guest.TownId != home.Town.Jobs.TownId || (uint)slot >= Town.LocalResidentCount ||
            home.Town.Jobs.Npc(slot) != guest.Identity)
            throw new InvalidOperationException("The visiting villager's home has changed.");
        var shop = home.Town.Shop;
        Visit = new NpcDayVisit
        {
            Id = new JobIdentity(guest.TownId, (ulong)departure), Destination = destination, Guest = guest,
            Personality = home.Town.JobState.Resident(slot).Personality, Bells = shop.NpcWallet[slot], ItemCount = shop.NpcCount[slot]
        };
        Array.Copy(shop.NpcItems, slot * TownShop.NpcCapacity, Visit.Items, 0, Visit.ItemCount);
        if (progress is { Length: 8 })
        {
            startingActivities = progress[0];
            Visit.Bought = (startingActivities & 1) != 0;
            Visit.GaveGift = (startingActivities & 2) != 0;
            Visit.ReceivedGift = (startingActivities & 4) != 0;
            Visit.GiftRecipient = new JobIdentity(Combine(progress[1], progress[2]), Combine(progress[3], progress[4]));
            Visit.GiftItem = progress[5];
            Visit.DisplaySlot = progress[6];
            Visit.DisplayItem = progress[7];
        }
    }

    public int[] Progress() =>
    [
        Activities, (int)Visit.GiftRecipient.Town, (int)(Visit.GiftRecipient.Town >> 32),
        (int)Visit.GiftRecipient.Serial, (int)(Visit.GiftRecipient.Serial >> 32), Visit.GiftItem,
        Visit.DisplaySlot, Visit.DisplayItem
    ];

    public bool ApplyToHome()
    {
        if (Activities == startingActivities) return false;
        var shop = home.Town.Shop;
        shop.NpcWallet[slot] = Visit.Bells;
        shop.NpcCount[slot] = Visit.ItemCount;
        Array.Copy(Visit.Items, 0, shop.NpcItems, slot * TownShop.NpcCapacity, TownShop.NpcCapacity);
        if (Visit.GaveGift || Visit.ReceivedGift) home.Town.Jobs.RememberVisitFriend(slot, Visit.Destination);
        return true;
    }

    private static ulong Combine(int low, int high) => (uint)low | (ulong)(uint)high << 32;
}
