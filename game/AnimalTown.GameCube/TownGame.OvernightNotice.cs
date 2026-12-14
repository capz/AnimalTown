using AnimalTown;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    private const string OvernightNoticeTitle = "Out of town";

    private void ShowOvernightNotice()
    {
        Say(OvernightNoticeTitle, "I'm visiting another town.\nI'll be back tomorrow!");
        typeAt = message.Length;
        dialogueVoice.Stop();
    }

    private bool TryReadOvernightNotice(int building)
    {
        if (room != 0 || !state.ResidentOnOvernightTrip(building - 1)) return false;
        ShowOvernightNotice();
        return true;
    }

    private void DrawOvernightNotices()
    {
        for (int npc = 0; npc < Town.LocalResidentCount; npc++)
        {
            if (!state.ResidentOnOvernightTrip(npc)) continue;
            int building = npc + 1;
            if (!buildings.ExteriorReady(state.BuildingTypes[building])) continue;
            BuildingWorld.Origin(state, building, out float originX, out float originZ);
            var geometry = BuildingWorld.Definition(state, building);
            float x = originX + geometry.DoorX - .21f;
            float z = originZ + geometry.HingeZ + .13f;
            Box(x, 1.28f, z, .42f, .34f, .025f, TitleArt.Cream);
            var ink = new Color32(184, 176, 142);
            for (int line = 0; line < 3; line++)
                Box(x + .07f, 1.36f + line * .057f, z + .026f, .27f, .021f, .004f, ink);
            Box(x + .18f, 1.576f, z + .027f, .06f, .055f, .021f, TitleArt.Leaf);
        }
    }
}
