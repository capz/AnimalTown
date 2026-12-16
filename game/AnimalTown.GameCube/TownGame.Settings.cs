using System;
using AnimalTown.Online;
using Dolphin.Graphics;
using Dolphin.Input;

internal sealed partial class TownGame
{
    private static readonly string[] SettingsLabels = { "Save Now", "Save & Quit", "Daylight location" };
    private const int DaylightSettingsRow = 2;
    private int GroundTextureSettingsRow => state.IsOnlineProjection ? DaylightSettingsRow : DaylightSettingsRow + 1;
    private int SettingsCount => GroundTextureSettingsRow + 1 + (!state.IsOnlineProjection && DebugMenuSettings.Visible ? 1 : 0);
    private bool SettingsOpen => screen == "menu" && menuTab == SettingsTab;

    private void OpenSettings()
    {
        screen = "menu";
        menuTab = SettingsTab;
        selected = 0;
        if (state.IsOnlineProjection) saveStatus = "Your progress is saved online as you play.";
    }

    private void SettingsAction()
    {
        if (selected == 1)
        {
            screen = "save-quit";
            selected = 0;
            return;
        }
        if (selected == GroundTextureSettingsRow)
        {
            var options = UserOptionsStorage.Current;
            options.GroundTexture64 = !options.GroundTexture64;
            saveIndicator.Run(() => UserOptionsStorage.Save(options), Draw);
            terrain.GroundTexture64 = options.GroundTexture64;
            saveStatus = UserOptionsStorage.Status;
            return;
        }
#if ANIMALTOWN_ONLINE_PLAY
        if (session.Online != null)
        {
            // Hosted actions are committed before their receipts arrive.
            // Check the saved player revision without writing a public town.
            saveStatus = OnlineSend(new OnlineCommand { Kind = OnlineCommandKind.Inventory })
                ? "Checking your online save…" : "Please wait a moment and try again.";
            return;
        }
#endif
        if (selected == 0) SaveFromMenu();
        else if (selected == DaylightSettingsRow)
        {
            daylightMenu.Open(state.Town.DaylightLocation);
            screen = DaylightLocationMenu.Screen;
        }
        else if (DebugMenuSettings.Visible)
        {
            menuTab = TestingTab;
            selected = 0;
        }
    }

    private void SaveQuitInput(ControllerState pad, int direction)
    {
        bool back = pad.B.WasPressed || pad.Start.WasPressed;
        if (direction == MenuNavigation.Up || direction == MenuNavigation.Down)
            selected = 1 - selected;
        if (!back && !Press(pad)) return;

        bool quit = !back && selected == 1;
        screen = "menu";
        selected = 1;
        if (!quit) return;

#if ANIMALTOWN_ONLINE_PLAY
        if (session.Online != null)
        {
            // Unwind the public scene. OnlinePlay settles the private home
            // and verifies its memory card before returning to the title.
            ExitToTitle = true;
            return;
        }
#endif
        if (!state.Visiting) { SaveFromMenu(quit: true); return; }
        SaveFromMenu(quit: true, afterTravelSave: () =>
        {
            session.QueueTravel(1, state.ActiveProfile, 0, 0, JobNow);
            TravelRestartRequested = true;
        });
    }

    private void SaveMenuButtons(float y, string cancel, string action = "Select")
    {
        ButtonGlyph("A", 245, y + 2);
        Text(action, 267, y, TitleArt.Ink, 1.1f);
        ButtonGlyph("B", 339, y + 2);
        Text(cancel, 361, y, TitleArt.Ink, 1.1f);
    }

    private void DrawSettings()
    {
        int rows = SettingsCount;
        float statusY = 205 + rows * 30;
        string status = saveStatusText.Get(saveStatus);
        float scale = Math.Min(1.05f, 304 / Math.Max(1, font.Measure(status, 1 / 1.5f)));
        float buttonsY = statusY + (status.IndexOf('\n') < 0 ? 39 : 56);
        Panel(152, 134, 336, buttonsY + 36 - 134);
        Heading(tabs[SettingsTab], 184, 146, TitleArt.Ink);
        string groundLabel = UserOptionsStorage.Current.GroundTexture64 ? "Ground texture: 64x64" : "Ground texture: 32x32";
        for (int i = 0; i < rows; i++)
        {
            float y = 188 + i * 30;
            string label = i < GroundTextureSettingsRow ? SettingsLabels[i] : i == GroundTextureSettingsRow ? groundLabel : "Debug / testing menu";
            if (i == selected)
            {
                Rounded(170, y, 300, 28, 14, new Color32(221, 231, 188));
                Strong(label, 191, y + 2, TitleArt.Ink, 1.3f);
            }
            else Text(label, 191, y + 2, TitleArt.Ink, 1.3f);
        }
        Text(status, 320 - font.Measure(status, scale / 1.5f) * .5f, statusY, TitleArt.Ink, scale);
        SaveMenuButtons(buttonsY, "Close", selected == GroundTextureSettingsRow ? "Change" : "Select");
    }
}
