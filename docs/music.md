# Importing town music

Give the agent a recording and the name you want for it. The agent runs
the .NET companion app with FFmpeg on the import machine. Only the resulting
`assets/music/*.atm` files belong in Git. Keep originals outside the checkout
or in ignored scratch space. Without markers, playback repeats the entire
track. With markers, the intro plays once and the chosen region repeats.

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

## Importing a loop

The converter reads embedded ADX v3/v4 loops without a sidecar. For other
recordings, place an SDK loop file beside the input as `recording.flac.loops.json`,
or pass `--loops` with an Audacity label export or SDK JSON file. In Audacity,
select a **region** and add a name. Point labels have no duration and are ignored.

```sh
dotnet music/AnimalTown.Music.dll theme.adx theme.atm
dotnet music/AnimalTown.Music.dll town.wav town.atm --loops labels.txt --loop morning
```

For example, this SDK file plays the first two seconds once and then
repeats the next twelve seconds.

```json
{
  "version": 1,
  "defaultLoop": "morning",
  "loops": [
    { "name": "morning", "startSeconds": 2, "endSeconds": 14 }
  ]
}
```

`--loop` takes precedence over `defaultLoop`. A single region is selected
automatically. For multiple regions without a default, specify the name.
To override an embedded ADX loop, pass the original region definitions with
`--loops`. Prefer the original recording and its markers when available to
avoid encoding compressed audio twice.

The importer reports the selected interval in frames per channel at the
output rate. The start is inclusive and the end exclusive. It stores just
the intro, the region and its restart position in one `.atm` file. The
unused outro takes no ARAM. Keep source audio and label files out of Git.
The game still accepts older whole-track ATM1 files.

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
