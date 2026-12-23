using System.Buffers.Binary;
using System.Diagnostics;
using DolphinDotNet.Assets;
using static MusicTrack;

const string Usage = "AnimalTown.Music INPUT OUTPUT.atm [--loops PATH] [--loop NAME] [--mode auto|direct|buffered] [--rate 32000|24000|16000] [--mono] [--replace]";
try
{
    if (args is ["--help"]) { Console.WriteLine(Usage); return 0; }
    if (args.Length < 2) throw new ArgumentException(Usage);
    string input = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
    int mode = 0, rate = 32000, channels = 2;
    bool replace = false;
    string? sidecar = null, selection = null;
    for (int i = 2; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--mono": channels = 1; break;
            case "--replace": replace = true; break;
            case "--loops" when i + 1 < args.Length && sidecar == null: sidecar = Path.GetFullPath(args[++i]); break;
            case "--loop" when i + 1 < args.Length && selection == null: selection = args[++i]; break;
            case "--mode" when i + 1 < args.Length:
                mode = args[++i] switch { "auto" => 0, "direct" => Direct, "buffered" => Buffered,
                    _ => throw new ArgumentException(Usage) };
                break;
            case "--rate" when i + 1 < args.Length && int.TryParse(args[++i], out rate)
                && rate is 16000 or 24000 or 32000: break;
            default: throw new ArgumentException(Usage);
        }
    }
    if (!File.Exists(input) || input.Equals(output, StringComparison.OrdinalIgnoreCase) ||
        output.Equals(sidecar, StringComparison.OrdinalIgnoreCase) ||
        !output.EndsWith(".atm", StringComparison.Ordinal)) throw new ArgumentException(Usage);
    if (!replace && File.Exists(output)) throw new IOException("Track exists. Use --replace to replace it.");
    if (channels == 1 && mode == Buffered) throw new ArgumentException("Buffered music requires stereo.");

    int maxFrames = mode == Direct || channels == 1 ? Limit / (2 * channels) : Limit / 16 * 14;
    byte[] pcm = Decode(input, rate, channels, maxFrames);
    int frames = pcm.Length / (channels * 2);
    var loop = SelectLoop(input, sidecar, selection, rate, frames);
    // Nothing beyond the exclusive end is audible. Omit it before choosing
    // the playback mode so an unused outro cannot force buffered playback.
    frames = loop?.EndSample ?? frames;
    if (frames < 1024 || frames > pcm.Length / (channels * 2))
        throw new InvalidDataException("Loop end must be at least 1024 frames and within the decoded source.");
    if (frames > maxFrames)
        throw new InvalidDataException("Track exceeds 7 MiB in ARAM. Use a lower rate, shorter loop or buffered stereo.");
    Array.Resize(ref pcm, frames * channels * 2);
    if (mode == 0) mode = pcm.Length <= Limit ? Direct : Buffered;
    byte[] track = Encode(pcm, frames, rate, channels, mode, loop?.StartSample ?? 0);
    Validate(track);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    string temp = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        File.WriteAllBytes(temp, track);
        File.Move(temp, output, replace);
    }
    finally { File.Delete(temp); }
    Console.WriteLine($"{Path.GetFileName(output)}  {(mode == Direct ? "direct PCM16" : "buffered DSP ADPCM")}  " +
                      $"{rate} Hz  {channels} ch  {(double)frames / rate:F2} s  {track.Length - Header:N0} ARAM bytes");
    if (loop != null) Console.WriteLine($"Loop {loop.Name}  [{loop.StartSample}, {loop.EndSample}) frames");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static ResolvedAudioLoop? SelectLoop(string input, string? sidecar, string? selection, int rate, int frames)
{
    // A converted ADX's companion JSON contains resolved sample indices.
    // Its embedded range is self-contained, even when that JSON is absent.
    if (sidecar == null && input.EndsWith(".adx", StringComparison.OrdinalIgnoreCase))
    {
        if (selection != null) throw new ArgumentException("Supply --loops with the original named regions to override ADX.");
        return AudioConverter.ReadAdxLoop(input, rate);
    }
    if (sidecar == null && File.Exists(input + ".loops.json")) sidecar = input + ".loops.json";
    if (sidecar == null)
    {
        if (selection != null) throw new ArgumentException("Missing loop definitions for --loop.");
        return null;
    }
    var definitions = AudioConverter.ReadSidecar(sidecar);
    var ranges = AudioConverter.Resolve(definitions, rate, frames);
    string? name = selection ?? definitions.DefaultLoop;
    if (name == null && ranges.Length == 1) return ranges[0];
    if (name == null) throw new InvalidDataException("Select one named region with --loop or defaultLoop.");
    return ranges.SingleOrDefault(x => x.Name == name) ?? throw new InvalidDataException("Unknown loop " + name);
}

static byte[] Decode(string input, int rate, int channels, int maxFrames)
{
    var info = new ProcessStartInfo("ffmpeg")
    {
        UseShellExecute = false, RedirectStandardOutput = true,
        ArgumentList = { "-nostdin", "-v", "error", "-xerror", "-protocol_whitelist", "file,pipe",
            "-i", input, "-map", "0:a:0", "-vn", "-ar", rate.ToString(), "-ac", channels.ToString(),
            "-t", (maxFrames / rate + 1).ToString(), "-f", "s16be", "pipe:1" }
    };
    using var process = Process.Start(info) ?? throw new IOException("Install ffmpeg to import music.");
    using var audio = new MemoryStream();
    process.StandardOutput.BaseStream.CopyTo(audio);
    process.WaitForExit();
    if (process.ExitCode != 0 || audio.Length < 1024 * channels * 2 || audio.Length % (2 * channels) != 0)
        throw new InvalidDataException("Expected decodable audio with at least 1024 sample frames.");
    return audio.ToArray();
}

static byte[] Encode(byte[] pcm, int frames, int rate, int channels, int mode, int loopStart)
{
    byte[] track = new byte[Header + Size(mode, frames, channels)];
    void Write(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(track.AsSpan(offset), value);
    "ATM2"u8.CopyTo(track);
    Write(4, (uint)mode);
    Write(8, (uint)rate);
    Write(12, (uint)channels);
    Write(16, (uint)frames);
    Write(20, (uint)(track.Length - Header));
    if (mode == Direct) pcm.CopyTo(track, Header);
    else DspAdpcm.Encode(pcm, track.AsSpan(Header));
    Write(28, (uint)loopStart);
    Write(24, Checksum(track));
    return track;
}
