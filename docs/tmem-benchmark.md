# Standalone GameCube texture-memory benchmark

The benchmark measures the cost of reserving part of the GameCube texture
cache for immutable images. Ordinary builds reserve **0 KiB**. A separate
opt-in gameplay build can use the same allocator once the budget has been
qualified on the target hardware.

## Run

Download the SD package from the Standalone TMEM benchmark workflow on the PR.
Extract it onto an SD card and launch apps/animaltown-tmem-benchmark/default.dol
with Swiss. The separate Game.dol artifact is the same executable; it requires
the matching cooked assets beside it (do not mix with the installed game).
The standalone app requires its configuration marker and cannot enter normal play.

Edit tmem-benchmark.cfg to exactly one line, and cold boot between runs:

| Mode | Configurations |
| --- | --- |
| Real outdoor world, fixed seed 7319 and summer noon | world 0 / world 128 / world 256 / world 512 |
| Real item icons, heading pages, water images and IPL font pages | texture 0 / texture 128 / texture 256 / texture 512 |

The world mode runs the actual renderer, loading and residency machinery but
not the gameplay input/simulation loop, online connection or saves. The texture
mode isolates draw-path texture binds from most world geometry. Both have 120
ready warm-up frames and 360 measured presentations. Do not mix emulator and
hardware reports; use the same video mode and console/emulator settings.
Check every run visually (including water and HUD); corrupt textures invalidate
the result. Capture screenshots or video separately, not during timed frames.

The CSV appears beside the DOL after timing (with a numbered suffix when needed).
If the storage path is read-only, gather the debug log instead. Each record
contains total wall-clock frame time, GX and retrace wait times, submissions,
triangles and texture binds. GX wait is **not** total GPU execution time. Frame
time includes presentation pacing; do not infer uncapped rendering FPS from it.

Compare all four files for a mode:
```sh
python3 tools/compare-tmem-benchmarks.py --platform gamecube tmem-benchmark-world-*.csv
python3 tools/compare-tmem-benchmarks.py --platform dolphin tmem-benchmark-texture-*.csv
```
The comparison reports p50/p95/p99/worst, free MEM1 differences vs control,
explicitly retired bytes, reserved regions and matched rendering counters.
A difference in workload, allocation failures or bad output is not proof of a
TMEM performance improvement. Repeat runs to assess variance.

## Experimental layout

Budget 0 uses the original SDK cache callback. The other configurations reserve
equal slices at the top of each 512 KiB bank, with disjoint regions for ordinary
texture maps. 128 KiB retains two 128 KiB and six 32 KiB cache regions per bank;
256 KiB retains one 128 KiB and seven 32 KiB; 512 KiB retains eight 32 KiB regions.
Consequently any timing difference includes the impact of the reduced normal
cache, not only the benefits of the preloaded textures.

Only explicitly offered immutable, single-level, power-of-two native formats
0–5 and CMPR qualify. Mip chains, RGBA8 and indexed images use the ordinary
cache. Before retiring a MEM1 allocation the loader copies the image to ARAM,
submits the GX preload and waits for completion. An unsupported image, missing
ARAM, failed transfer or exhausted slot leaves the original pixels usable.
The loader protects 4 MiB for cold models and 512 KiB of reserve. Each released
region becomes reusable for another image of the same size after a GX fence.

The benchmark reloads all live images from ARAM before measurement and fails
if recovery fails. CPU mutation and render-target capture are forbidden for
promoted resources. Region metadata consumes MEM1 and is included in the CSV.

## Test preloading in the game

Press Z three times to reveal the debug menus. Open **Debug configuration**
on the title screen, or press Start in town and select **Debug / testing menu**.
The **Texture preload** row follows **SDK performance overlay**. A and Right
advance through Off, Low (128 KiB), Medium (256 KiB) and High (512 KiB).
Left cycles backwards. Press B to save the debug configuration on the
memory card. Fully restart the game with that card. Returning to the title
or changing towns keeps the current GX layout.

Off is the default and uses the ordinary cache without allocating preload
slots. Older cards load as Off. A development build can still use
`tools/build-game.ps1 -TownTmemKiB 128` (also 256 or 512) to seed the choice
when no debug configuration exists. A saved choice always wins. The game
offers water and font pages after audio initialization. Requalify the layout
before introducing a mid-session GX reset or indexed texture resources.

With the debug menus visible, enter `/stats on` in town or enable **SDK
performance overlay**. The panel pauses while editing settings so the controls
remain visible. TMEM shows live image bytes in KiB against the active
reservation. A full reservation reduces space for the normal cache even if
some of it is unused. MISS/F is the average texture cache misses per frame.
TEXTURE STALLS is the share of GX clocks spent waiting on texture memory.
GX can count only one of these events alongside clocks. The game alternates
30-frame windows, sampling once after each full frame. Each result stays on
screen until its next window finishes. A dash means no valid sample yet,
including on emulators that report zero clocks. `/stats off` stops sampling
and clears both readings. The standalone benchmark owns its own counters.

## Hardware counters

The first 180 measured frames count GX texture memory stalls. The next 180
count texture cache misses. The CSV header records each event total and its
own GX clock total. The comparison tool prints these only for GameCube data
with nonzero clock windows. A zero or absent clock window means unavailable.
Stall clocks per GX clock and misses per million GX clocks describe these
two windows only. Neither measures overall GPU utilization.

Retain the zero budget until repeated console tests show the same pictures
and workload, improved free MEM1 after overhead, and no regression in frame
times or texture stalls. Repeat the test on both game distributions and
visit the title, outdoor and indoor scenes between sessions.

## Build locally

Use the existing pinned Linux builder, from a clean committed checkout:
```sh
docker compose -f build/compose.yml build builder
docker compose -f build/compose.yml run --rm --no-deps builder pwsh -NoLogo -NoProfile -File tools/build-linux.ps1 -Target game -TmemBenchmark
```
This also builds the normal verified console packages. The separate output
is out/native-tmem/Game.dol and out/AnimalTown-<version>-tmem-benchmark.zip.
The ZIP contains matching verified cooked payloads under a different app
directory and does not replace the ordinary Depot package. Normal releases
include the debug option and leave preloading off by default.
