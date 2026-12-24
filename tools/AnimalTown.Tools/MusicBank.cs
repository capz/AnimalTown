using System.Buffers.Binary;

// Disc and SD contain the same direct-play PCM payloads. The whole bank must
// coexist in ARAM with gameplay caches, including tracks that are not playing.
internal static class MusicBank
{
    internal const string Name = "town-music.bin";

    private static byte[] ResidentTrack(byte[] track, int remaining, string path)
    {
        MusicTrack.Validate(track);
        int frames = BinaryPrimitives.ReadInt32BigEndian(track.AsSpan(16));
        int channels = BinaryPrimitives.ReadInt32BigEndian(track.AsSpan(12));
        int bytes = MusicTrack.Size(MusicTrack.Direct, frames, channels);
        if (bytes > remaining)
            throw new InvalidDataException($"The 7 MiB music bank has {remaining:N0} ARAM bytes left. " +
                $"{path} needs {bytes:N0}. Reimport at a lower rate, in mono or with a shorter loop.");
        if (BinaryPrimitives.ReadInt32BigEndian(track.AsSpan(4)) == MusicTrack.Direct) return track;
        var pcm = new byte[MusicTrack.Header + bytes];
        track.AsSpan(0, MusicTrack.Header).CopyTo(pcm);
        BinaryPrimitives.WriteInt32BigEndian(pcm.AsSpan(4), MusicTrack.Direct);
        BinaryPrimitives.WriteInt32BigEndian(pcm.AsSpan(20), bytes);
        DspAdpcm.Decode(track.AsSpan(MusicTrack.Header), pcm.AsSpan(MusicTrack.Header, frames * 4));
        BinaryPrimitives.WriteUInt32BigEndian(pcm.AsSpan(24), MusicTrack.Checksum(pcm));
        return pcm;
    }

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
        int total = 0;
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
                    byte[] track = ResidentTrack(File.ReadAllBytes(tracks[i]), MusicTrack.Limit - total, tracks[i]);
                    total += track.Length - MusicTrack.Header;
                    Write(8 + i * 8, bank.Position);
                    Write(12 + i * 8, track.Length);
                    bank.Write(track);
                }
                bank.Position = 0;
                bank.Write(table);
            }
            File.Move(temp, output, true);
            Console.WriteLine($"Music: {tracks.Length} direct DSP track(s), {total:N0} of {MusicTrack.Limit:N0} ARAM bytes.");
        }
        finally { File.Delete(temp); }
    }
}
