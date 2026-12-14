# Winter running with a single external framebuffer

## Full-resolution AA in Dolphin

**Keep two buffers for full-resolution AA.** With one buffer, the upper
portion of the screen repeatedly flashed solid sky color while the lower
portion continued to show the town. The title logo also disappeared. The
first attempt stopped at the title because that partial menu failed the
normal visual check. Both measured AA runs used the same log-based navigation
to reach the route. Recordings of the single-buffer run contain rapid flashes.

| 640×480, full AA | Two buffers | One buffer |
| --- | ---: | ---: |
| XFB storage in bytes | 1,228,800 | 614,400 |
| Minimum sampled free bytes | 1,102,408 | 1,522,376 |
| Ticks with displacement | 600 | 600 |
| Presentations with snow | 570 / 570 | 574 / 574 |
| Presentations per guest second | 28.50 | 28.70 |
| Longest presentation gap | 50 ms | 66.7 ms |
| Early clear copies | 570 | 574 |
| AA copy pairs spanning a retrace at submission | 124 | 88 |
| Low-contrast upper interior in AVI samples | 0 / 1,205 | 272 / 1,202 |

The single buffer saved 600 KiB of storage and increased the sampled minimum
by 419,968 bytes (410.125 KiB). As in the AA-off pair, only the one-buffer
run logged water optics mode 3 and the 256×256 ground upgrade. Each run
took 1,199 retraces. A difference of four presentations in one pair gives
little evidence of a speed advantage.

The visual failure is consistent with the early clear writing to the live
XFB. A wait before the second part alone would still leave that write exposed.
These results describe this implementation in Dolphin. The actual fraction
of affected refreshes on a console is unknown.

## AA off in Dolphin

Both runs finished 600 movement ticks in 1,199 retraces (about 20 seconds).
The single XFB saved 600 KiB of framebuffer storage. The minimum sampled
free space increased by 416,320 bytes (407 KiB rounded). Keep double
buffering as the default until hardware testing can check for tearing.

| 640×480, AA off | Two buffers | One buffer |
| --- | ---: | ---: |
| XFB storage in bytes | 1,228,800 | 614,400 |
| Minimum sampled free bytes | 1,102,504 | 1,518,824 |
| Ticks with displacement | 600 | 600 |
| Presentations with snow | 680 / 680 | 635 / 635 |
| Presentations per guest second | 33.99 | 31.74 |
| Longest presentation gap | 50 ms | 50 ms |
| Early clear copies | 0 | 0 |

Only the single-buffer run logged water optics mode 3 (169,984 native bytes)
and a ground texture change from 64×64 to 256×256. Resource residency differed
despite identical inputs. The 6.6% lower presentation rate is an observation
from this pair. It does not isolate a cost of single buffering. Neither run
measures the effect of switching AA on. Both use the native development
bundle from PR #225, before the later villager and clock changes.

## Method

All four disposable builds share the same managed code and assets. Each
control alternates between two external framebuffers (XFBs). Each experiment
allocates one XFB and points both slots at it. With AA off, it moves the normal
retrace wait to just before the final display copy, after GX finishes drawing.
This tests that particular synchronization strategy. It leaves the embedded
framebuffer, depth buffer, and early clear path alone. The wait changes when work
can overlap, so a timing difference cannot be attributed to allocation alone.

With full-resolution AA, both variants keep the stock end-of-frame wait.
GX copies the upper and lower portions separately. The early clear copy
also targets the active buffer in the single-XFB case. The hardware can
therefore read a partially updated image even if the simulation never stalls.
The probe samples the VI retrace counter just before each part copy command.
`split` counts presentations where the two readings differ. This is a CPU
submission metric. GPU completion and actual scanout can happen later.

The harness loads the same local player from copies of one January 15 town,
holds B, and supplies ten 60-tick stick directions at the outdoor movement call.
Collision, simulation, rendering and streaming still run. The winter weather
branch forces scheduled snow. Each presentation must include the snow mesh
submission. At least half the movement calls must change the player's position.
The test fails on timeout, early exit, incorrect display mode or missing AVI data.

## Reproduction

Use an isolated checkout of AnimalTown `ee6436556fd8a5767a69a744b2aece133f854267`
with its development BuildInfo and the pinned DolphinDotNet SDK. Keep this study
directory under docs/performance. Restore the validation helpers with
`pwsh -File tools/restore-validation.ps1`. The capture uses the Dolphin 2503
test image, Xvfb, OpenGL, DSP HLE and the validation runner's AVI frame dump.

1. Follow tools/build-game.ps1 through the disc compiler's `--bundle` and
   tools/patch-native.ps1 steps. Stop before adding the Os pragma, which
   prepare.py supplies. Use a disposable bundle and the usual native builder.
2. Obtain the compact ISO from release `v0.156.0+10a08d3c777d` for the cooked
   assets. The packer checks its digest, rebuilds the flat file table and
   substitutes the development content identifier. The resulting images are
   scratch inputs for Dolphin only.
3. For each buffer count, run the following from the repository root, using the
   builder for make and the Dolphin environment for capture. Use fresh output
   directories and copies of one disposable card with an existing local town
   in slot one. Avoid using a personal save. The same bundle can be prepared
   again with a different buffer count.

```sh
study=docs/performance/winter-xfb
for n in 2 1; do
    python3 "$study/prepare.py" out/native "$n"
    make -C out/native -j3 apploader
    python3 "$study/image.py" "$RELEASE" out/native "out/winter-$n.iso"
    mkdir "out/run-$n"
    cp "$CARD" "out/run-$n/MemoryCardA.USA.raw"
    python3 "$study/capture.py" "out/winter-$n.iso" "out/run-$n" "$n"
done
```

For full-resolution AA, add `--aa` to both the prepare.py and capture.py
commands. Use separate output paths for each run. Run
`python3 compare.py double-aa.json single-aa.json --aa` for the archived pair.

Each directory contains measurement.json, screenshots, logs and FFV1 video
under user/Dump/Frames. The AVI counts bracket the input and log polling,
with possible encoder delay. Use the guest VI counter for timing.

Use `python3 inspect_video.py <avi> <measurement.json>` with FFmpeg and NumPy
to inspect the 640×528 Dolphin dump at NTSC cadence. It counts low-contrast
halves (luma range under 10), the same check for rows 16–239 to exclude
a residual edge strip, unchanged holds, and changes confined to one
half outside a 16-row center band. A one-sided change alone cannot establish
tearing. Sky animation, for instance, can change independently of the ground.

Run `python3 compare.py double.json single.json` here to check the archived
counters, or substitute the two new measurement files in control-first order.
The test records one run per configuration. The route crosses snowy streets,
passes the plaza and loops past the house. It does not cover the entire map.

## Reading the counters

- `frames` counts calls to the presentation hook. `snow` counts presentations
  with a snow mesh submission. Neither counts individual flakes.
- `vi` measures elapsed NTSC retraces. `missed` sums extra retraces beyond
  one per presentation. This is a cadence measure, not a count of lost
  simulation ticks. `maxgap` is the longest observed interval in retraces.
- `minfree` is the lowest sample of arena space plus free libc blocks taken
  every 30 presentations. Fragmentation, allocation timing and asset
  residency affect this value. It is not a continuous low-water mark.
- `clears` counts early GX display copies for clearing. A positive value
  would mean another write to the live display buffer in the single case.
  Zero still leaves the final copy racing the display if it runs too long.

Dolphin frame dumps record the emulator output. They cannot establish
scanline safety on a physical console. Check real video output during
fast scrolling and display changes before considering a shipping change.
