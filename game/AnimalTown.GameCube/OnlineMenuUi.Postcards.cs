#if ANIMALTOWN_ONLINE_PLAY
using System;
using System.IO;
using AnimalTown;
using AnimalTown.Online;
using Dolphin.Diagnostics;
using Dolphin.Graphics;
using Dolphin.Graphics.Raw;
using Dolphin.Timing;

internal sealed partial class OnlineMenuUi
{
    private static readonly Color32 PostcardGold = new Color32(235, 169, 69);
    private static readonly Color32 PostcardSage = new Color32(143, 166, 112);
    private TravelPostcard[]? postcards;
    private readonly TextPages postcardLines = new TextPages(27);
    private Texture2D? postcardTexture;
    private Texture2D? postcardPaper;
    private NativeBuffer? postcardCapture;
    private bool postcardCaptured, postcardCanVisit;
    private string postcardStatus = "", postcardAge = "", postcardMessage = "";
    private float postcardMessageScale;

    internal void SetPostcards(TravelPostcard[] cards, int index, string status, bool canVisit)
    {
        Set("", "", "");
        if (cards.Length == 0) ClearPostcards();
        postcards = cards;
        postcardStatus = status;
        postcardCanVisit = canVisit;
        if (cards.Length != 0)
        {
            // A failed save or blocked route returns to this same menu between frames.
            postcardTexture ??= Texture2D.CreateNative(TravelPostcards.Width, TravelPostcards.Height, NativeTextureFormat.Rgb565);
            if (postcardPaper == null)
            {
                postcardPaper = TextureCache.UploadPixels(ItemIconSheet.Edge, ItemIconSheet.Edge, ItemIconSheet.Format, ReadPostcardPaper());
                AnimalTown.GameCube.NativeTexturePages.Collect();
            }
            SelectPostcard(index);
        }
        DebugOverlay.WriteLine("ANIMALTOWN POSTCARDS READY " + cards.Length);
    }

    private static byte[] ReadPostcardPaper()
    {
        using var stream = File.OpenRead(ContentPaths.Asset("item-icons.dndtex"));
        var sheet = new ItemIconSheet(stream, ItemIconSheet.Mask(Catalog.WritingPaper));
        return sheet.Next(out _) ?? throw new IOException("Missing writing paper icon.");
    }

    private void SelectPostcard(int index)
    {
        selected = index;
        var card = postcards![index];
        postcardTexture!.ReplaceNative(card.Screenshot);
        postcardLines.Set(card.Text);
        postcardMessage = postcardLines.Window(0, postcardLines.Lines);
        postcardMessageScale = Math.Min(.84f, 3.9f / postcardLines.Lines);
        long age = Math.Max(0, OnlinePlay.PostcardUnixTime() / 86400 - card.SentAt / 86400);
        postcardAge = age == 0 ? "Today" : age == 1 ? "Yesterday" : age + " days ago";
    }

    internal int BrowsePostcards(Action<int> read)
    {
        int count = postcards!.Length;
        if (count != 0) read(selected);
        while (true)
        {
            var pad = Present();
            if (pad.B.WasPressed) return -1;
            if (postcardCanVisit && count > 0 && pad.A.WasPressed) return selected;
            int direction = navigation.Read("travel-postcards", 0, pad.Stick.X, 0,
                (int)pad.PressedButtons, Clock.Timestamp, count > 1);
            if (count <= 1 || direction != MenuNavigation.Left && direction != MenuNavigation.Right) continue;
            SelectPostcard((selected + count + (direction == MenuNavigation.Left ? -1 : 1)) % count);
            read(selected);
        }
    }

    private void DrawPostcards()
    {
        var cards = postcards!;
        TitleArt.Panel(ui, 27, 19, 586, 444);
        string title = "Travel postcards";
        heading.Draw(ui, title, 320 - heading.Measure(title, 1.06f) / 2, 35, TitleArt.Ink, 1.06f);
        TitleArt.Rounded(ui, 279, 76, 82, 23, 11, new Color32(240, 223, 180));
        Text((cards.Length == 0 ? "0" : cards.Length.ToString()) + " / 4", 299, 77, .87f, 62, TitleArt.Ink);

        if (cards.Length > 0)
        {
            DrawPostcardFace(cards[selected]);
            for (int i = 0; i < TravelPostcards.Capacity; i++) DrawPostcardTab(cards, i);
        }
        else
        {
            Text("No travel postcards yet.", 91, 165, 1.06f, 456, TitleArt.Ink);
            Text("When a villager visits another town, they can send you a postcard.", 91, 203, .86f, 456, TitleArt.Ink);
        }

        ui.FillRectangle(new RectF(53, 390, 534, 1), PostcardSage);
        string hint = postcardStatus.Length == 0 ? "New postcards replace the oldest." : postcardStatus;
        Text(hint, 320 - Math.Min(532, font.Measure(hint, .82f)) / 2, 398, .82f, 532, TitleArt.Ink);
        TitleArt.Rounded(ui, 49, 427, 542, 28, 14, TitleArt.Leaf);
        if (cards.Length > 1)
        {
            TitleArt.ButtonGlyph(ui, font, "<", 84, 441);
            TitleArt.ButtonGlyph(ui, font, ">", 108, 441);
            Text("Browse", 125, 432, .76f, 79, TitleArt.Cream);
        }
        if (postcardCanVisit && cards.Length > 0)
        {
            TitleArt.ButtonGlyph(ui, font, "A", 245, 441);
            Text("Visit " + cards[selected].Town, 260, 431, .88f, 218, TitleArt.Cream);
        }
        TitleArt.ButtonGlyph(ui, font, "B", 511, 441);
        Text("Back", 527, 432, .76f, 54, TitleArt.Cream);
    }

    private void DrawPostcardFace(TravelPostcard card)
    {
        TitleArt.Rounded(ui, 51, 109, 542, 205, 15, new Color32(134, 139, 103, 140));
        TitleArt.Rounded(ui, 48, 105, 542, 204, 15, Color32.White);
        for (int i = 0; i < 16; i++)
        {
            float x = 60 + i * 32;
            var color = i % 2 == 0 ? PostcardGold : PostcardSage;
            PostcardStripe(x, 109, color);
            PostcardStripe(x, 298, color);
        }
        ui.DrawTexture(postcardTexture!, new RectF(59, 119, 235, 176), Color32.White);
        DrawPostcardStamp();
        heading.Draw(ui, card.Town, 331, 132, TitleArt.Ink, Math.Min(.82f, 172 / heading.Measure(card.Town)));
        Text(postcardAge, 332, 168, .78f, 172, TitleArt.Ink);
        ui.FillRectangle(new RectF(331, 192, 235, 1), PostcardSage);
        Text(postcardMessage, 331, 201, postcardMessageScale, 235, TitleArt.Ink);
        Text("From " + card.Villager, 331, 273, .81f, 235, TitleArt.Ink);
    }

    private void DrawPostcardStamp()
    {
        const float x = 513, y = 125, width = 53, height = 56;
        var ink = new Color32(85, 116, 76);
        ui.FillRectangle(new RectF(x + 3, y + 4, width - 3, height - 3), new Color32(58, 74, 57, 78));
        ui.FillRectangle(new RectF(x + 2, y + 2, width - 4, height - 4), TitleArt.Cream);
        for (int i = 0; i < 7; i++)
        {
            float offset = 4 + 7 * i;
            ui.FillRectangle(new RectF(x + offset, y, 4, height), TitleArt.Cream);
            ui.FillRectangle(new RectF(x, y + offset, width, 4), TitleArt.Cream);
        }

        ui.FillRectangle(new RectF(x + 7, y + 7, width - 14, height - 14), new Color32(164, 183, 131));
        TitleArt.Pine(ui, x + 18, y + 45, .39f, ink);
        TitleArt.Pine(ui, x + 35, y + 45, .27f, ink);
        TitleArt.Ellipse(ui, x + width * .5f, y + 44.5f, 19, 4.5f, ink);
    }

    private void PostcardStripe(float x, float y, Color32 color)
    {
        var a = new Vector2(x, y + 6);
        var b = new Vector2(x + 8, y);
        var c = new Vector2(x + 23, y);
        var d = new Vector2(x + 15, y + 6);
        ui.FillTriangle(a, b, c, color);
        ui.FillTriangle(a, c, d, color);
    }

    private void DrawPostcardTab(TravelPostcard[] cards, int index)
    {
        float x = 50 + index * 138;
        bool active = index == selected;
        var fill = active ? new Color32(255, 220, 143) : new Color32(241, 225, 188);
        if (active) TitleArt.Rounded(ui, x - 2, 327, 133, 52, 13, PostcardGold);
        TitleArt.Rounded(ui, x, 329, 129, 48, 11, fill);
        if (index >= cards.Length) return;
        ui.DrawTexture(postcardPaper!, new RectF(x + 4, 336, 25, 25), Color32.White);
        Text(cards[index].Town, x + 30, 337, .76f, 95, TitleArt.Ink);
        if (index == TravelPostcards.Capacity - 1) Text("Oldest", x + 30, 358, .58f, 87, TitleArt.Ink);
        else if (!cards[index].ReadAt.HasValue) Text("New", x + 30, 358, .58f, 87, TitleArt.Leaf);
    }

    internal void ClearPostcards()
    {
        postcards = null;
        postcardTexture?.Dispose();
        postcardTexture = null;
        postcardPaper?.Dispose();
        postcardPaper = null;
    }

    internal bool PhotographingPostcard => postcardCapture != null;

    internal byte[] TakePostcardPicture(GameState scene, DevConfig config)
    {
        var device = GraphicsDevice.Default;
        var display = device.Display;
        var original = new DisplayOptions { Resolution = display.Resolution, Scan = display.Scan,
            Widescreen = display.Widescreen, AntialiasingMode = display.AntialiasingMode };
        bool changeDisplay = display.Antialiasing || device.Width < 512;
        if (changeDisplay)
            device.ConfigureDisplay(new DisplayOptions { Resolution = GraphicsResolution.R640x480,
                Scan = original.Scan, Widescreen = original.Widescreen });

        var screenshot = new byte[TravelPostcards.ScreenshotBytes];
        try
        {
            using var buffer = NativeBuffer.Allocate(screenshot.Length);
            postcardCapture = buffer;
            postcardCaptured = false;
            ReviewScene(scene, config);
            PostcardView(scene.Town, out int x, out int z);
            ReviewFocus(0, x + .5f, z + .5f, "");
            long deadline = Clock.Timestamp + 30_000_000;
            while (!postcardCaptured)
            {
                if (reviewWorld!.ReviewSceneFailed || Clock.Timestamp >= deadline)
                    throw new IOException("Couldn't render the travel postcard.");
                if (Present().B.WasPressed) throw new OperationCanceledException();
            }
            buffer.Invalidate();
            buffer.Read(screenshot);
        }
        finally
        {
            postcardCapture = null;
            EndReview();
            if (changeDisplay) device.ConfigureDisplay(original);
        }
        return screenshot;
    }

    private static void PostcardView(Town town, out int x, out int z)
    {
        x = Town.Width / 2;
        z = Town.Height / 2;
        int best = int.MaxValue;
        // Look north from a walkable spot just south of water. Prefer a
        // central vantage point so the foreground and distance both load.
        for (int row = 10; row < Town.Height - 8; row++)
        for (int column = 8; column < Town.Width - 8; column++)
        {
            if (town.At(column, row) != (int)Terrain.Grass || !WaterSurface.IsWater(town, column, row - 4))
                continue;
            int score = Math.Abs(column - Town.Width / 2) + Math.Abs(row - Town.Height / 2);
            if (score >= best) continue;
            x = column;
            z = row;
            best = score;
        }
    }

    internal void CopyPostcardPicture(GraphicsDevice device)
    {
        const ushort width = TravelPostcards.Width * 2, height = TravelPostcards.Height * 2;
        const uint rgb565 = 4;
        // The scene is in the left half, before any UI. GX half-size copy
        // writes the exact tiled RGB565 format stored in the save record.
        ushort x = (ushort)((device.Width / 2 - width) / 2 & ~1);
        ushort y = (ushort)((device.Height - height) / 2 & ~1);
        device.BeginRaw();
        try
        {
            GX.GX_SetTexCopySrc(x, y, width, height);
            GX.GX_SetTexCopyDst(TravelPostcards.Width, TravelPostcards.Height, rgb565, 1);
            GX.GX_CopyTex(postcardCapture!.Address, 0);
            GX.GX_PixModeSync();
            GX.GX_DrawDone();
        }
        finally { device.EndRaw(); }
        postcardCaptured = true;
    }
}
#endif
