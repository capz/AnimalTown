#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Storage;

internal static class OnlinePostcardCard
{
    internal static TravelPostcard[] Load(GameState home)
    {
        if (!SaveCards.Enabled || !home.Town.Jobs.Initialized) return new TravelPostcard[0];
        using var card = SaveCards.Mount();
        var storage = Open(home, card);
        string name = TravelPostcards.RecordName(home.ActiveProfile);
        foreach (string file in storage.Names())
            if (file == name) return TravelPostcards.Decode(home.Town.Jobs.Player(home.ActiveProfile), storage.Read(name));
        return new TravelPostcard[0];
    }

    internal static void Save(GameState home, TravelPostcard[] postcards)
    {
        using var card = SaveCards.Mount();
        var storage = Open(home, card);
        string name = TravelPostcards.RecordName(home.ActiveProfile);
        var bytes = TravelPostcards.Encode(home.Town.Jobs.Player(home.ActiveProfile), postcards);
        storage.Write(name, bytes);
        if (!storage.Matches(name, bytes, -1, bytes.Length, 0, false))
            throw new IOException("Travel postcards could not be verified on the memory card.");
    }

    private static CardSaveStorage Open(GameState home, MemoryCard card)
    {
        if (home.Visiting || home.IsOnlineProjection ||
            home.Town.CardContainerId != 0 && card.ReadContainerSerial() != home.Town.CardContainerId)
            throw new IOException("Reinsert your home town card to check travel postcards.");
        var storage = new CardSaveStorage(card, new byte[0], new byte[0], SaveCards.Device,
            preserveVillagerLayout: true, initializeArchive: false);
        if (new SaveRepository(storage).ReadTravelPreview().TownId != home.Town.Jobs.TownId)
            throw new IOException("The home town card changed.");
        return storage;
    }
}
#endif
