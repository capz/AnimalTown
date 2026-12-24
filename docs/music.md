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

## Fitting the bank in audio memory

The **whole bank** shares 7 MiB of ARAM. The packer checks the total after
expanding compressed imports, including 32-byte alignment per track. A bank
can contain up to 256 songs. These are approximate combined durations.

| Rate | Stereo PCM16 | Mono PCM16 |
| --- | ---: | ---: |
| 32 kHz (default) | 57 s | 114 s |
| 24 kHz | 76 s | 152 s |
| 16 kHz | 114 s | 229 s |

Use `--mono`, `--rate 24000`, `--rate 16000` or shorter loops to save space.
Both `--mode auto` and `--mode direct` write big-endian PCM16. Existing
compressed ATM1/ATM2 imports and `--mode buffered` remain supported. The
packer decodes these into PCM16 on the build machine, preserving the loop
start. Compression only saves space in the source repository. If the combined
tracks exceed the budget, packing fails and leaves the previous bank intact.

## Playback in town

Before gameplay, AnimalTown reads every track through one temporary 4 KiB
buffer, checks each checksum and uploads all PCM to one ARAM allocation.
The file closes before playback. The DSP reads selected ranges directly from
ARAM. A small track index stays in main memory. The game selects tracks in
ordinal filename order by town day and switches at 06:00 without reopening
the bank. Exiting town stops the voice before releasing the allocation.

The loader leaves room for 4 MiB of model data and 512 KiB of headroom.
If the bank is absent, damaged or cannot fit, gameplay continues without
background music. The 512-byte dialogue sound has its own ARAM allocation
with 32 bytes of trailing silence and a separate DSP voice. A failed sound
upload leaves dialogue text usable. No sample data needs to stay in main
memory after loading. Voice state and the mixer's working buffers still do.

## Validation

On Linux, run `pwsh -File tools/resolve-packages.ps1` then
`python3 tools/AnimalTown.Music/checks/test.py` with FFmpeg, .NET and a C
compiler installed. The checks generate temporary audio, compare both
formats using the SDK decoder, exercise size and corruption checks, and
verify that an empty import directory removes a stale bank. Use DSP LLE in
Dolphin to check actual mixer output. Some HLE versions produce silence.
