using AnimalTown.Jobs;

namespace AnimalTown.Online;

public static class OnlineJobPolicy
{
    public static bool IsPresentLocalResident(GameState town, int npc) =>
        town.ResidentPresent(npc) && town.NpcVisitor(npc) is null && town.Town.Jobs.Npc(npc).IsValid;

    public static int QuietTargets(GameState town, int issuer, int except, int previous, Span<int> candidates)
    {
        if (!IsPresentLocalResident(town, issuer)) return 0;
        var sender = town.Town.Residents[issuer];
        int count = 0, quietest = int.MaxValue;
        for (int npc = 0; npc < Town.SavedVillagerCount; npc++)
        {
            if (npc == except || npc == previous || !IsPresentLocalResident(town, npc)) continue;
            var resident = town.Town.Residents[npc];
            if (resident.HomeX / Town.ScreenTileSize == sender.HomeX / Town.ScreenTileSize &&
                resident.HomeZ / Town.ScreenTileSize == sender.HomeZ / Town.ScreenTileSize) continue;
            int nearby = VillagerNavigation.NearbyActors(town, npc, resident.Space,
                resident.PosX, resident.PosZ, VillagerNavigation.CrowdRadius);
            if (nearby > quietest) continue;
            if (nearby < quietest) { quietest = nearby; count = 0; }
            candidates[count++] = npc;
        }
        return count;
    }

    public static bool Supported(JobTemplate template) => template is JobTemplate.DeliveryClothing or
        JobTemplate.DeliveryProperty or JobTemplate.RetrievalBorrowed or JobTemplate.FavorFruit or JobTemplate.FavorLetter;
    public static bool CanOffer(GameState town, GameState participant, int npc, JobTemplate template, long now)
    {
        if (!Supported(template) || !IsPresentLocalResident(town, npc) ||
            !JobCalendar.Season(template, now, true)) return false;
        if (template == JobTemplate.FavorFruit)
        {
            for (int i = 0; i < participant.Capacity; i++)
                if (!participant.IsJobItem(i) && participant.Pockets[i] != town.Town.Jobs.NativeFruit && Catalog.Has(participant.Pockets[i], ItemFlags.Fruit)) return true;
            return false;
        }
        return true;
    }
}
