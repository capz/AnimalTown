using System;
using System.IO;
using AnimalTown;
using Dolphin.Diagnostics;

internal sealed partial class TownSession
{
    private ulong requestedVisitPartner, checkedVisitPartner;
    private long visitCheckpointAt, checkedVisitDay = -1;
    internal bool NpcVisitCheckpointPending => visitCheckpointAt != 0;
    internal bool ResumeNpcVisitSaveMenu { get; set; }

    internal void NoteVisitRoute(OfflineTravelPreview route) => requestedVisitPartner = VisitPartner(route);

    private ulong VisitPartner(OfflineTravelPreview route) =>
        route.Home.TownId == State.Town.Jobs.TownId ? route.Destination.TownId : route.Home.TownId;

    internal void QueueNpcVisitCheckpoint(long now, byte[] banner, byte[] icon, bool quit)
    {
        if (!SaveCards.Enabled || !Loaded || Damaged || Draft != null || !State.Town.Jobs.Initialized || now <= 0) return;
        int other = SaveCards.Device == 4 ? 5 : 4;
        var info = SaveCards.Inspect(other);
        if (!info.CanSave || !info.HasArchive && !info.HasLooseTown) return;
        ulong partner;
        try { partner = VisitPartner(OfflineTravelCards.Preview(State, banner, icon)); }
        catch (Exception error) { DebugOverlay.WriteLine("ANIMALTOWN NPC VISIT ROUTE " + error.Message); return; }
        long day = (now - TownClock.DayRolloverMinute * 60) / 86400;
        if (checkedVisitPartner == partner && checkedVisitDay == day &&
            requestedVisitPartner != partner && !State.Town.Jobs.HasVisitReturn(partner, now)) return;
        visitCheckpointAt = now;
        ResumeNpcVisitSaveMenu = !quit;
    }

    internal void CommitNpcVisitCheckpoint()
    {
        long now = visitCheckpointAt;
        visitCheckpointAt = 0;
        LoadingScreen.Draw();
        TextureCache.TrimUnused(); AnimalTown.GameCube.NativeTexturePages.Collect();
        try
        {
            using var cards = new OfflineTravelCards(State, File.ReadAllBytes(ContentPaths.Asset("savebanner.rgb5a3")),
                File.ReadAllBytes(ContentPaths.Asset("saveicon.rgb5a3")));
            State = ReconcileNpcVisits(cards, State, now);
        }
        catch (Exception error) { DebugOverlay.WriteLine("ANIMALTOWN NPC VISIT CHECKPOINT " + error.Message); }
        finally { LoadingScreen.Finish(); }
    }

    private GameState ReconcileNpcVisits(OfflineTravelCards cards, GameState playing, long now)
    {
        ulong town = playing.Town.Jobs.TownId;
        try
        {
            if (cards.PendingTownDeletion) return playing;
            var updated = cards.Travel.ReconcileNpcVisits(town, now);
            checkedVisitPartner = cards.Home.Town.Jobs.TownId == town ? cards.Destination.Town.Jobs.TownId : cards.Home.Town.Jobs.TownId;
            if (requestedVisitPartner == checkedVisitPartner) requestedVisitPartner = 0;
            // A pre-opening checkpoint may finish an old visit. Let an
            // ordinary daytime save still consider today's departure.
            if (now % 86400 >= 8 * 3600) checkedVisitDay = (now - TownClock.DayRolloverMinute * 60) / 86400;
            return updated;
        }
        catch (Exception error)
        {
            checkedVisitDay = -1;
            DebugOverlay.WriteLine("ANIMALTOWN NPC VISIT RECOVERY " + error.Message);
            return cards.ReloadPlayingTown(playing);
        }
    }
}
