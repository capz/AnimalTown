# Standalone GameCube texture-memory benchmark

This experiment asks whether immutable GX-native textures can retire their MEM1
pixel allocations without a performance penalty. It is not a production texture
residency policy. The native patch is compiled only into the benchmark DOL.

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

Only explicitly offered immutable, single-level, power-of-two, non-indexed
native formats 0–5 are eligible; RGBA8 and mip chains are excluded. The renderer
continues using GX cached textures otherwise. After flushing and completing the
preload, the native resource releases its original MEM1 pixel allocation, retains
the generation/token and region metadata, and binds through GX_LoadTexObjPreloaded.
This is no longer a recoverable CPU pixel buffer; mutating/capturing into it is
forbidden. The region allocator does not recycle space within a run. Region state
takes some MEM1 too, reported separately. No production eviction or ARAM backing
is implemented; any future runtime policy needs recovery after reset or cache
layout changes and physical hardware verification. No hardware performance or
correctness outcome is assumed.

## Build locally

Use the existing pinned Linux builder, from a clean committed checkout:
```sh
docker compose -f build/compose.yml build builder
docker compose -f build/compose.yml run --rm --no-deps builder pwsh -NoLogo -NoProfile -File tools/build-linux.ps1 -Target game -TmemBenchmark
```
This also builds the normal verified console packages. The separate output
is out/native-tmem/Game.dol and out/AnimalTown-<version>-tmem-benchmark.zip.
The ZIP contains matching verified cooked payloads under a different app
directory and does not replace the ordinary Depot package. A normal release
does not build or enable this experimental native path by default.
