using System;
using AnimalTown;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    private const float PinboardWidth = 1.08f;
    private static readonly Color32 PinboardFrame = new Color32(127, 85, 58);
    private static readonly Color32 PinboardCork = new Color32(183, 135, 80);
    private static readonly Color32 PinboardPaper = new Color32(246, 236, 203);

    private bool PlayerHouseMainRoom => BuildingWorld.PersonalRoom(room) == 1;
    private float PinboardCenter => BuildingWorld.Size(state, room) * .8f;

    private bool PostcardPinboardInReach()
    {
#if ANIMALTOWN_ONLINE_PLAY
        if (!PlayerHouseMainRoom || state.Visiting || villagers.Doors.Busy(0)) return false;
        var online = session.Online;
        if (online != null && !online.Owner) return false;
        int profile = online?.Profile ?? state.ActiveProfile;
        return BuildingWorld.RoomProfile(room) == profile && state.Z < 2f && Math.Cos(facingYaw) < -.35 &&
            Math.Abs(state.X - PinboardCenter) < .85f;
#else
        return false;
#endif
    }

    private bool TryOpenPostcardPinboard()
    {
#if ANIMALTOWN_ONLINE_PLAY
        if (!PostcardPinboardInReach()) return false;
        if (!SaveCards.Enabled || !session.Loaded)
        {
            Say("Travel postcards", "Open a saved town to receive travel postcards.");
            return true;
        }

        // The session handoff disposes the room and any retained outdoor
        // resources before the viewer reads postcard pixels from the card.
        card?.Dispose();
        card = null;
        session.PostcardPosition = new ActorLocation(room, state.X, state.Z, facingYaw);
        session.PostcardsRequested = true;
        if (session.Online is { } online) online.ReturnRequested = true;
        else OnlinePairingRequested = true;
        return true;
#else
        return false;
#endif
    }

    private void DrawPostcardPinboard()
    {
        if (!PlayerHouseMainRoom || !indoorCamera.WallVisible(0)) return;
        float x = PinboardCenter - PinboardWidth / 2;
        Box(x, 1.12f, .085f, PinboardWidth, .77f, .066f, PinboardFrame);
        Box(x + .055f, 1.175f, .152f, PinboardWidth - .11f, .66f, .018f, PinboardCork);
        DrawPinnedCard(x + .13f, 1.51f, new Color32(126, 179, 176));
        DrawPinnedCard(x + .57f, 1.29f, new Color32(138, 161, 111));
    }

    private void DrawPinnedCard(float x, float y, Color32 picture)
    {
        Box(x, y, .173f, .34f, .23f, .018f, PinboardPaper);
        Box(x + .03f, y + .028f, .194f, .28f, .145f, .006f, picture);
        Box(x + .153f, y + .19f, .197f, .042f, .043f, .019f, new Color32(228, 172, 70));
    }
}
