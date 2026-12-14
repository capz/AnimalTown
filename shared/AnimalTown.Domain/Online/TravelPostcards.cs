using AnimalTown.Jobs;

namespace AnimalTown.Online;

public sealed class TravelPostcard(string id, string town, string villager, string villagerId, string text, long sentAt, long? readAt, byte[] screenshot)
{
    public readonly string Id = id, Town = town, Villager = villager, VillagerId = villagerId, Text = text;
    public readonly long SentAt = sentAt;
    public readonly long? ReadAt = readAt;
    public readonly byte[] Screenshot = screenshot;

    public TravelPostcard Read(long now) => ReadAt.HasValue ? this :
        new TravelPostcard(Id, Town, Villager, VillagerId, Text, SentAt, now, Screenshot);
}

// This record is independent from letters and checkpoint uploads. Screenshots
// are bounded, ready-to-upload GX RGB565 pixels of the town photographed.
public static class TravelPostcards
{
    public const int Capacity = 4;
    public const int Width = 128, Height = 96, ScreenshotBytes = Width * Height * 2;
    public const int SceneChunkBytes = 8192;
    private const int Magic = 0x31504341;
    private const int MaximumRecordBytes = 32 + Capacity * (ScreenshotBytes + 768);
    private const string Prefix = "travel-postcards-";

    public static string RecordName(int profile) => Prefix + profile;
    public static bool IsRecord(string name) => name.Length == Prefix.Length + 1 &&
        name.StartsWith(Prefix, StringComparison.Ordinal) && name[Prefix.Length] >= '0' && name[Prefix.Length] < '0' + GameState.ProfileCount;

    public static byte[] Encode(JobIdentity owner, TravelPostcard[] cards)
    {
        if (!owner.IsValid || cards.Length > Capacity) throw new InvalidOperationException("Invalid postcard collection.");
        var buffer = new byte[MaximumRecordBytes];
        var writer = new OnlinePacketWriter(buffer);
        writer.Int(Magic);
        writer.Id(new OnlineId(owner.Town, owner.Serial));
        writer.Byte((byte)cards.Length);
        for (int i = 0; i < cards.Length; i++)
        {
            var card = cards[i];
            Validate(cards, i);
            writer.Text(card.Id, 36);
            writer.Text(card.Town, 32);
            writer.Text(card.Villager, 24);
            writer.Text(card.VillagerId, 33);
            writer.Text(card.Text, 200);
            writer.Long(card.SentAt);
            writer.Long(card.ReadAt ?? 0);
            writer.Bytes(card.Screenshot, 0, ScreenshotBytes);
        }
        var result = new byte[writer.Count];
        Array.Copy(buffer, result, result.Length);
        return result;
    }

    public static TravelPostcard[] Decode(JobIdentity owner, byte[] bytes)
    {
        if (bytes.Length > MaximumRecordBytes) throw new InvalidOperationException("Postcard record is too large.");
        var reader = new OnlinePacketReader(bytes, 0, bytes.Length);
        if (reader.Int() != Magic) throw new InvalidOperationException("Invalid postcard record.");
        var saved = reader.Id();
        if (saved.First != owner.Town || saved.Second != owner.Serial) return new TravelPostcard[0];
        int count = reader.Byte();
        if (count > Capacity) throw new InvalidOperationException("Too many saved postcards.");
        var cards = new TravelPostcard[count];
        for (int i = 0; i < count; i++)
        {
            string id = reader.Text(36), town = reader.Text(32), villager = reader.Text(24);
            string villagerId = reader.Text(33), text = reader.Text(200);
            long sent = reader.Long(), read = reader.Long();
            var screenshot = new byte[ScreenshotBytes];
            reader.Bytes(screenshot, 0, screenshot.Length);
            cards[i] = new TravelPostcard(id, town, villager, villagerId, text, sent, read == 0 ? null : read, screenshot);
            Validate(cards, i);
        }
        reader.End();
        return cards;
    }

    private static void Validate(TravelPostcard[] cards, int index)
    {
        var card = cards[index];
        if (card.Id.Length != 36 || OnlineIdentifiers.Parse(card.Id).IsEmpty || card.VillagerId.Length != 33 ||
            card.Town.Length == 0 || card.Villager.Length == 0 || card.Text.Length == 0 || card.SentAt <= 0 ||
            card.ReadAt is <= 0 || card.Screenshot.Length != ScreenshotBytes)
            throw new InvalidOperationException("Invalid travel postcard.");
        if (index > 0 && cards[index - 1].SentAt < card.SentAt)
            throw new InvalidOperationException("Travel postcards are out of order.");
        for (int earlier = 0; earlier < index; earlier++)
            if (cards[earlier].Id == card.Id) throw new InvalidOperationException("Duplicate travel postcard.");
    }
}
