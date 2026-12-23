using System.Buffers.Binary;

internal static class MusicTrack
{
    public const int Limit = 7 * 1024 * 1024, Header = 32;
    public const int Direct = 1, Buffered = 2;
    public static int Size(int mode, int frames, int channels) =>
        ((mode == Direct ? frames * channels * 2 : (frames + 13) / 14 * 16) + 31) & ~31;

    public static uint Checksum(ReadOnlySpan<byte> track)
    {
        uint hash = 2166136261;
        // ATM1 checked the payload alone. Protect ATM2's playback bounds too.
        if (track[3] == '2')
            foreach (byte value in track[..24]) hash = unchecked((hash ^ value) * 16777619);
        foreach (byte value in track[(track[3] == '2' ? 28 : Header)..])
            hash = unchecked((hash ^ value) * 16777619);
        return hash;
    }

    public static void Validate(byte[] track)
    {
        uint Read(int offset) => BinaryPrimitives.ReadUInt32BigEndian(track.AsSpan(offset));
        if (track.Length < Header || Read(0) is not (0x41544d31 or 0x41544d32))
            throw new InvalidDataException("Expected an AnimalTown music track.");
        int mode = (int)Read(4), channels = (int)Read(12), frames = (int)Read(16);
        var data = track.AsSpan(Header);
        if (mode is not (Direct or Buffered) || Read(8) is not (16000 or 24000 or 32000) ||
            (channels != 2 && !(channels == 1 && mode == Direct)) || frames is < 1024 or > Limit ||
            data.Length > Limit || data.Length != Read(20) || data.Length != Size(mode, frames, channels) ||
            Read(28) >= frames || (track[3] == '1' && Read(28) != 0) || Checksum(track) != Read(24))
            throw new InvalidDataException("Invalid music header, size or checksum.");
        if (mode == Buffered)
            for (int i = 0; i < data.Length; i += 8)
                if (data[i] >= 128) throw new InvalidDataException("Invalid DSP ADPCM predictor.");
    }
}
