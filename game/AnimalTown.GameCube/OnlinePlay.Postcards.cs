#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Diagnostics;

internal sealed partial class OnlinePlay
{
    bool ShowPostcards()
    {
        journal = OnlineTravelCard.Load(home);
        auditRequired = OnlineAuditCard.Pending(home);
        if (HasPendingReturn || auditRequired) return Show(recoveryOnly: true);

        var cards = OnlinePostcardCard.Load(home);
        string status = "";
        bool connected = false;
        int selection = 0;
        string path = "/v1/online/postcards/" + home.ActiveProfile;
        try
        {
            if (OfflineOnSelectedCard() || OnlineCredentialCard.Load(home) == null)
                status = "Link your town to receive travel postcards.";
            else
            {
                EnsureAccess();
                connected = true;
                var incoming = ReadPostcards(path, cards);
                if (incoming != cards)
                {
                    Ui.Save(()=>OnlinePostcardCard.Save(home, incoming));
                    cards = incoming;
                }
            }
        }
        catch (OperationCanceledException) { status = "Postcard check cancelled."; }
        catch (Exception error)
        {
            if (!IsServiceFailure(error) && error is not InvalidOperationException) throw;
            DebugOverlay.WriteLine("ANIMALTOWN POSTCARDS REFRESH " + FailureKind(error));
            status = "Couldn't check for new postcards.";
        }

        bool readChanged = false;
        while (true)
        {
            Ui.SetPostcards(cards, selection, status, connected);
            int choice = Ui.BrowsePostcards(index =>
            {
                if (cards[index].ReadAt.HasValue) return;
                cards[index] = cards[index].Read(PostcardUnixTime());
                readChanged = true;
            });
            if (choice >= 0)
            {
                selection = choice;
                bool saved=false;
                Ui.Save(()=>saved=SavePostcardDeparture());
                if (!saved)
                {
                    status = "Couldn't save your town. Try again before leaving.";
                    continue;
                }
            }
            if (readChanged)
            {
                Ui.Save(()=>OnlinePostcardCard.Save(home, cards));
                readChanged = false;
            }
            if (choice < 0) return true;

            var departure = HelipadDeparture.Plan(home);
            if (departure == null || !AnimatePostcardDeparture(departure))
            {
                status = "Couldn't reach the helicopter. Check the path outside.";
                continue;
            }

            if (!PrepareOnlineCard()) return !toTitle;
            SaveCardBinding();
            if (!Sync()) return false;
            auditIntroductionPending = false;
            OnlineJson admission;
            try
            {
                admission = Request("POST", path + "/" + cards[choice].Id + "/visit", "{}",
                    "Travelling", "Checking the postcard and reserving your place…");
            }
            catch (IOException error)
            {
                if (error.Message != "town-full" && error.Message != "postcard-unavailable" &&
                    error.Message != "postcard-destination-unavailable") throw;
                status = error.Message == "town-full" ? "This town is full. Try again later." :
                    "Check both friendly town lists and the gate.";
                continue;
            }
            return TravelTo(admission.Field("host").Text, admission.Field("id").Text);
        }
    }

    bool SavePostcardDeparture()
    {
        var savedPosition = BuildingWorld.Location(home, 0);
        try
        {
            BuildingWorld.SetLocation(home, 0, session.PostcardPosition);
            using (var card = SaveCards.Mount())
            {
                var storage = new CardSaveStorage(card, new byte[0], new byte[0], SaveCards.Device,
                    home, preserveVillagerLayout: true);
                CardSaveStorage.SaveTravelCheckpoint(new SaveRepository(storage), home);
            }
            DebugOverlay.WriteLine("ANIMALTOWN POSTCARD DEPARTURE SAVED");
            return true;
        }
        catch (Exception error)
        {
            BuildingWorld.SetLocation(home, 0, savedPosition);
            DebugOverlay.WriteLine("ANIMALTOWN POSTCARD SAVE FAILED " + FailureKind(error));
            return false;
        }
    }

    bool AnimatePostcardDeparture(HelipadDeparture departure)
    {
        var savedPosition = BuildingWorld.Location(home, 0);
        ReleaseUi();
        session.PostcardDeparture = departure;
        try
        {
            return Program.RunSession(config, session) == TownGame.TravelRestart &&
                session.Flight.Phase == FlightPhase.Cruise;
        }
        finally
        {
            session.PostcardDeparture = null;
            session.Flight.Cancel();
            BuildingWorld.SetLocation(home, 0, savedPosition);
        }
    }

    TravelPostcard[] ReadPostcards(string path, TravelPostcard[] saved)
    {
        var incoming = Request("GET", path, title: "Travel postcards", detail: "Checking for postcards…").Field("postcards").Children;
        if (incoming.Count > TravelPostcards.Capacity) throw new FormatException("Too many travel postcards.");
        var postcards = new TravelPostcard[incoming.Count];
        bool changed = saved.Length != postcards.Length;
        for (int i = 0; i < postcards.Length; i++)
        {
            var card = incoming[i];
            string id = card.Field("id").Text;
            if (OnlineIdentifiers.Parse(id).IsEmpty) throw new FormatException("Invalid postcard identity.");
            TravelPostcard? cached = null;
            foreach (var existing in saved)
                if (existing.Id == id) { cached = existing; break; }
            if (cached != null) postcards[i] = cached;
            else
            {
                string town = card.Field("town").Text;
                byte[] screenshot = ReadPostcardPicture(path + "/" + id + "/scene", card.Field("sceneBytes").Int32);
                postcards[i] = new TravelPostcard(id, town, card.Field("villager").Text, card.Field("villagerId").Text,
                    card.Field("text").Text, card.Field("sent").Number, null, screenshot);
            }
            changed |= i >= saved.Length || saved[i] != postcards[i];
        }
        return changed ? postcards : saved;
    }

    byte[] ReadPostcardPicture(string path, int length)
    {
        if (length <= 0 || length > OnlineTownProjection.MaximumBytes) throw new FormatException("Invalid postcard scene.");
        var projection = new byte[length];
        for (int offset = 0; offset < length; offset += TravelPostcards.SceneChunkBytes)
        {
            EnsureAccess();
            byte[] chunk = Await(api.Send("GET", path + "?offset=" + offset, null, null, stopping.Token),
                "Travel postcards", "Receiving a picture from your neighbour…");
            if (chunk.Length != Math.Min(TravelPostcards.SceneChunkBytes, length - offset))
                throw new FormatException("Incomplete postcard scene.");
            Array.Copy(chunk, 0, projection, offset, chunk.Length);
        }
        var scene = OnlineTownProjection.Read(projection, projection.Length);
        return Ui.TakePostcardPicture(scene, config);
    }

    internal static long PostcardUnixTime()
    {
        var clock = new TownClock();
        int packed = NativeCalendar.ReadClock(), second = NativeCalendar.ReadSecond();
        int after = NativeCalendar.ReadClock();
        if (after != packed) second = NativeCalendar.ReadSecond();
        clock.Update(after);
        return (CalendarMath.EpochDay + (long)clock.CivilDay) * 86400 + clock.MinuteOfDay * 60 + second;
    }
}
#endif
