using System.Buffers.Binary;

// Keep the runtime lookup flat for disc and SD. Only the selected track is read.
internal static class MusicBank
{
    internal const string Name = "town-music.bin";

    internal static void Build(string root)
    {
        string source = Path.Combine(root, "assets/music");
        string output = Path.Combine(root, "out/disc", Name);
        string[] tracks = Directory.Exists(source)
            ? Directory.GetFiles(source, "*.atm").Order(StringComparer.Ordinal).ToArray() : [];
        if (tracks.Length == 0)
        {
            File.Delete(output);
            return;
        }
        if (tracks.Length > 256) throw new InvalidDataException("At most 256 music tracks can be installed.");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        string temp = output + ".tmp";
        try
        {
            using (var bank = File.Create(temp))
            {
                byte[] table = new byte[8 + 8 * tracks.Length];
                void Write(int offset, long value) => BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(offset), checked((uint)value));
                "ATB1"u8.CopyTo(table);
                Write(4, tracks.Length);
                bank.Position = table.Length;
                for (int i = 0; i < tracks.Length; i++)
                {
                    if (new FileInfo(tracks[i]).Length > MusicTrack.Limit + MusicTrack.Header)
                        throw new InvalidDataException("Music file too large: " + tracks[i]);
                    byte[] track = File.ReadAllBytes(tracks[i]);
                    MusicTrack.Validate(track);
                    Write(8 + i * 8, bank.Position);
                    Write(12 + i * 8, track.Length);
                    bank.Write(track);
                }
                bank.Position = 0;
                bank.Write(table);
            }
            File.Move(temp, output, true);
        }
        finally { File.Delete(temp); }
    }
}
