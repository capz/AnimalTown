using AnimalTown.Jobs;

namespace AnimalTown;

public sealed partial class TownShop
{
    private static bool VisitGift(int item) => Sellable(item) && Catalog.Has(item, ItemFlags.Gift) &&
        !Catalog.Has(item, ItemFlags.Property);

    private static int VisitInterest(int item, JobPersonality personality)
    {
        var interest = personality switch
        {
            JobPersonality.Peppy or JobPersonality.Snooty => ItemFlags.Wear,
            JobPersonality.Lazy => ItemFlags.Eat,
            JobPersonality.Jock => ItemFlags.Outdoor,
            JobPersonality.Cranky => ItemFlags.Place,
            _ => ItemFlags.Plant
        };
        return Catalog.Has(item, interest) ? 2 : 1;
    }

    internal int ChooseVisitorDisplay(GameState town, NpcDayVisit visit)
    {
        if (visit.Bought || visit.ItemCount >= NpcCapacity ||
            OfflineJobLedger.VisitDraw(visit.Id.Town, visit.Id.Serial, 23) % 4 == 0) return -1;
        int best = -1, score = 0;
        for (int slot = 0; slot < Math.Min(3,TownShop.DailySlots(town)); slot++)
        {
            int item = Item(town, ShopSource.Display, slot), price = Price(town, ShopSource.Display, slot);
            if (!VisitGift(item) || price <= 0 || price > visit.Bells) continue;
            int preference = VisitInterest(item, visit.Personality);
            if (preference > score) { best = slot; score = preference; }
        }
        return best;
    }

    internal bool BuyVisitorDisplay(GameState town, NpcDayVisit visit, int slot, int expectedItem)
    {
        if (town.HostedCommerceLocked || town.IsOnlineProjection) return false;
        int item = Item(town, ShopSource.Display, slot), price = Price(town, ShopSource.Display, slot);
        if (visit.Bought || visit.ItemCount >= NpcCapacity || item != expectedItem || !VisitGift(item) ||
            price <= 0 || price > visit.Bells) return false;
        visit.Bells -= price;
        visit.Items[visit.ItemCount++] = item;
        visit.Bought = true;
        Complete(town, ShopSource.Display, slot, price);
        return true;
    }

    // Both pockets belong to this committed destination snapshot. The receipt
    // flags make each direction a one-time event for this visit.
    internal void ExchangeVisitGifts(GameState town, NpcDayVisit visit, int hostNpc)
    {
        if (town.HostedCommerceLocked || town.IsOnlineProjection) return;
        if (town.Town.Jobs.VisitBelongingsReserved(hostNpc)) return;
        var hostIdentity = town.Town.Jobs.Npc(hostNpc);
        int offset = hostNpc * NpcCapacity;
        if (!visit.GaveGift && NpcCount[hostNpc] < NpcCapacity &&
            OfflineJobLedger.VisitDraw(visit.Id.Town, visit.Id.Serial, 71) % 3 != 0)
        {
            int gift = FindGift(visit.Items, 0, visit.ItemCount, town.Town.JobState.Resident(hostNpc).Personality);
            if (gift >= 0)
            {
                int item = TakeGift(visit.Items, gift, --visit.ItemCount);
                NpcItems[offset + NpcCount[hostNpc]++] = item;
                visit.GiftRecipient = hostIdentity;
                visit.GiftItem = item;
                visit.GaveGift = true;
            }
        }
        if (!visit.ReceivedGift && visit.ItemCount < NpcCapacity &&
            OfflineJobLedger.VisitDraw(visit.Id.Town, visit.Id.Serial, 94) % 3 != 0)
        {
            int gift = FindGift(NpcItems, offset, NpcCount[hostNpc], visit.Personality,
                visit.GiftRecipient == hostIdentity ? visit.GiftItem : 0);
            if (gift >= 0)
            {
                visit.Items[visit.ItemCount++] = TakeGift(NpcItems, gift, offset + --NpcCount[hostNpc]);
                visit.ReceivedGift = true;
            }
        }
    }

    private static int FindGift(int[] items, int offset, int count, JobPersonality personality, int exclude = 0)
    {
        int best = -1, score = 0;
        for (int i = offset; i < offset + count; i++)
        {
            int item = items[i];
            if (item == exclude || !VisitGift(item)) continue;
            int preference = VisitInterest(item, personality);
            if (preference > score) { best = i; score = preference; }
        }
        return best;
    }

    private static int TakeGift(int[] items, int at, int last)
    {
        int item = items[at];
        Array.Copy(items, at + 1, items, at, last - at);
        items[last] = 0;
        return item;
    }
}
