# Importing town music

Give the agent a recording and the name you want for it. The agent runs
the .NET companion app with FFmpeg on the import machine. Only the resulting
`assets/music/*.atm` files belong in Git. Keep originals outside the checkout
or in ignored scratch space. Use an already trimmed loop with no trailing
silence. Playback repeats the entire track.

With the compiled tools ZIP, install the .NET 8 runtime and FFmpeg, then
run this from the extracted tools directory.

```sh
dotnet music/AnimalTown.Music.dll "/path/to/recording.flac" morning-walk.atm
```

From the AnimalTown source root, run

```sh
dotnet run -c Release --project tools/AnimalTown.Music -- "/path/to/recording.flac" assets/music/morning-walk.atm
dotnet run -c Release --project tools/AnimalTown.Tools -- music .
```

The first command imports the first audio stream, drops source metadata, and
writes the validated track atomically. Use `--replace` for an intentional
replacement. The second command validates and packs all tracks into
`out/disc/town-music.bin`. The console build does this automatically, including
incremental builds. Disc and SD use identical banks. No FFmpeg installation
is needed to build or play previously imported music.

## Choosing a playback mode

| Option | Format | Approximate limit at 32 kHz |
| --- | --- | --- |
| `--mode auto` (default) | Direct stereo PCM16 when it fits, then buffered stereo DSP ADPCM | 200 seconds |
| `--mode direct` | Big-endian stereo PCM16, played by the DSP from ARAM | 57 seconds |
| `--mono` | Direct mono PCM16 | 114 seconds |
| `--mode buffered` | Stereo DSP ADPCM, decoded by the CPU in small blocks and mixed by the DSP | 200 seconds |

Use `--rate 24000` or `--rate 16000` to fit longer tracks at reduced bandwidth.
The default is 32000 Hz. Oversized tracks fail the import without truncation.
Each track has a 7 MiB ARAM budget. The bank holds up to 256 tracks, subject
to available disc and SD space.

At town entry the game selects one track by town day in ordinal filename
order. It checks free space, uploads it through a 4 KiB scratch buffer and
closes the file before gameplay. The SDK pins the loop until the session
ends. When the bank is absent, invalid or cannot fit, gameplay continues
without background music. Dialogue and other sounds keep their own voices.

## Validation

On Linux, run `pwsh -File tools/resolve-packages.ps1` then
`python3 tools/AnimalTown.Music/checks/test.py` with FFmpeg, .NET and a C
compiler installed. The checks generate temporary audio, compare both
formats using the SDK decoder, exercise size and corruption checks, and
verify that an empty import directory removes a stale bank. Use DSP LLE in
Dolphin to check actual mixer output. Some HLE versions produce silence.
