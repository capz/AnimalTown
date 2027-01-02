# MEM1 lifetime and peak qualification

> Historical experiment. The current game has no profiling recorder or export.
> See the [current memory policy](../../game-memory.md) for verification.

**Host evidence only.** Standard disc and Depot builds enable MEM1
optimizations by default. There is no physical MEM1, latency, pacing or image comparison yet.
Keep AO and packing gated on measured net headroom, correctness and owner review.

## What was measured

The [paired fixture output](static-peak.csv) covers the 28 draw parts and
their vertex-color variants. Each row starts with an empty model cache and
the same DNMD bytes. The first path reads an ordinary package and retains
the compact mesh. The second reads directly into the retained mesh, metadata
and pending texture allocation. Both create an instance, test residency
restrictions and release all owners. Peaks are high-water marks of the
**host model allocator**. They exclude other subsystems, libc overhead, program
size and the stack. Each row is an independent load. Do not sum peak columns.

| Cold file | Legacy peak, bytes | Candidate peak, bytes | Legacy / candidate read calls |
|---|---:|---:|---:|
| tent-exterior-tex128.dndmodel | 172,544 | 87,040 | 22 / 22 |
| shop-exterior-tex128.dndmodel | 143,104 | 72,320 | 18 / 18 |
| cottage-door-tex128.dndmodel | 21,632 | 11,584 | 3 / 3 |

All 56 peaks decreased. The largest cold part saved 85,504 host allocator
bytes (49.6%). The first prototype split reads at section boundaries and
increased mock read calls from 330 to 564. The revised path consumes one
aligned 4 KiB page per step and distributes each page after reacquiring the
service gate. Both paths now read 1,257,728 bytes in 330 calls. This says
nothing about actual disc or SD latency.

There is a code cost. Standalone PowerPC GCC 16.1 `-O3` objects with
diagnostics gained 7,393 bytes in model text/rodata, 646 in storage and four
bytes of initialized data, with unchanged BSS, before LTO. The stack report for the candidate read
path was 32 + 4,184 + 40 bytes versus 16 + 40 + 4,168 on the original path.
Validation runs after the page frame returns. Recheck final linked section
sizes and stack depth on the actual build.

The fragmented allocator fixture reproduces a 65,560-byte refusal with
124,928 bytes of ordinary payload across holes, a 63,488-byte largest hole
and the entire 1,703,936-byte protected payload still free. It tests recovery,
post-GC coalescing, invalid list links and save isolation. It is a synthetic
allocator case. It does not establish a present-day backpack failure.

### Reproduce on Linux

The comparison uses AnimalTown base `dfcd7f17e1492c70bfcb127ee64d4bced476ba79`,
DolphinDotNet GameCube/Core/SDK `0.1.0-preview.441.1`, Hypercube
`0.1.0-preview.58.1` and the existing paired cook. These SHA-256 values
identify the inputs and output of the host run.

| Input | SHA-256 |
|---|---|
| game/AnimalTown.GameCube/packages.lock.json | `ed75bdb75cbd12ab577036bc5b025e33c8543884fc0245de6e92001e89e98ace` |
| building-memory.bin | `c811cee8907d0332884674760179bc6bfb4a43403f93bc4ce45f23fb356f7dfa` |
| 56 DNMD contents concatenated in CSV row order | `d9bebe388c10061218f693330d4a89d8493003e8362ec6845960ec5944f7b464` |
| static-peak.csv | `b0f0050b21452d510c691c526b7008ca3816161b2ab4c8450d7664464b42cd6b` |

Run from the repository root with the usual locked SDK and validation inputs.

```sh
pwsh -NoProfile -File tools/restore-validation.ps1
dotnet restore game/AnimalTown.GameCube --locked-mode
bash tools/test-mem1.sh
dotnet run -c Release --project tools/AnimalTown.Tools -p:MemoryDiagnostics=true -- model-memory-check .
dotnet run -c Release --project tests/AnimalTown.Checks -- --qualification-packets out/profile-qualification-packets.json
python3 tools/test-mem1-profile.py out/profile-qualification-packets.json
```

The smoke fixture runs the managed assertions and the pinned compiler's
generated C on the host with the staged allocator, both normally and under
forced GC. It also checks native pressure, frame buffer boundaries and GC
timing. After the usual asset cook has populated `out/building-assets.json`
and `out/disc`, run `bash tools/test-mem1.sh --buildings` to regenerate
`out/mem1-static-peak.csv`. The console build with `-RunNativeTests` also
runs the comparison against the full staged model code. Use the same host
ABI when comparing byte counts. The hardware build must use the unmodified
locked compiler. A local accelerated dependency-discovery build was used
only to check full-game staging and PowerPC translation units.

## Controls and rollback

Press **Z** three times without other input. In the title's **Debug configuration**
or in-game **Testing** tab, change **MEM1 optimizations** with A or Left/Right.
Close the menu to save it to the separate debug record. Both missing and
older records default to On. Off selects the ordinary loader for subsequent
building loads, skips managed mip preflight and limits new profiling captures
to the standard 242 packets. No restart is required. Existing models, reads,
recordings and frozen replays retain the format they started with. The switch
does not start a recording or turn on an overlay.

The lifetime allocation ledger and GC counters stay active across runtime
changes so freeing objects allocated while Off remains correctly accounted
for. To remove that instrumentation from the binary, build with
`-MemoryDiagnostics:$false`. Keep the debug setting On for the build
comparisons below. A build flag set to false excludes that feature even
when the debug setting is On. Record the runtime setting with each run.

Use clean worktrees at the same PR head. Preserve each output and its full
content identity and SHA-256 before building another. Keep the same runtime
profile and cooked files. Each switch affects both disc and Depot identities
and native object caches. Start with `pwsh -File tools/build-game.ps1 -RunNativeTests`
and repeat with the options below.

| Pair | Options | Purpose |
|---|---|---|
| A | `-MemoryDiagnostics:$false -StaticRetainCandidate:$false -ManagedMipAdmission:$false` | Ordinary loading and qualification |
| B | `-StaticRetainCandidate:$false -ManagedMipAdmission:$false` | Measure diagnostic overhead against A |
| C | `-ManagedMipAdmission:$false` | Isolate the static loader against B |
| D | `-MemoryDiagnostics:$false -ManagedMipAdmission:$false` | Check C with tracing off against A |
| E | `-StaticRetainCandidate:$false` | Isolate managed preflight against B |
| F | `-MemoryDiagnostics:$false -StaticRetainCandidate:$false` | Check E with tracing off against A |
| G | none | Standard build with all three features |
| H | `-MemoryDiagnostics:$false` | Check G with tracing off against A |

Run the commands from PowerShell so `$false` is a Boolean. A malformed candidate
asset fails the load. There is no second loader attempt. The manifest covers
only cooked, unanimated building draw parts. Closed comparison composites,
the player and pageable villagers stay on their original paths. The
candidate checks length, section bounds, counts, section and package hashes
and the existing parser. It adopts a new atlas into the shared cache or drops
the pending copy after a cache hit. The compact token cannot export or page
source data. Existing cooker peak reservations remain conservative.

Managed preflight consults the allocator's ordinary free list and tail only
for a visible fine mip's exact byte array, including the 24-byte PPC header
and eight-byte rounding. A failed preflight defers optional detail before
issuing a ticket. The executor can still race another allocation. Keep
the normal failure handling, base texture, shared one-millisecond grant,
doorway pins, reclamation and post-publication sampling. No change was made
to collector placement, mesh staging pool sizes, icon decoding, audio,
the six-MiB managed heap or the 256 KiB safety reserve.

## Record and decode

With debug controls visible, leave **MEM1 optimizations** On for the extension.
Use **L+R+X** to start a fresh capture and
**L+R+Right** to freeze. Save one session per log or video. Keep the frozen
band visible for at least 832 presentations (about 28 seconds at 30 Hz),
preferably two cycles. Dismiss with **L+R+Left**. Use lossless 640 × 480
video with the entire band at y=368. Preserve the ordinary FrameProfile
report for A, D, F and H. For B, C, E and G run either command below.

```sh
python3 tools/mem1_profile.py capture.log > memory.csv
python3 tools/mem1_profile.py --video capture.mkv > memory.csv
```

The extension follows the 242 ordinary qualification packets with 174
version-1 packets (magic `4148`, three 32-bit words and a CRC per packet).
The reader checks missing, mixed, corrupt and conflicting records. A complete
matching schema-2 export adds source identity, frame histogram bounds, worst
interval and missed retraces. A standalone MEM1 stream is useful for fixture
tests only. Reject performance evidence if either export is invalid, an
identity mismatches or the run contains no paired qualification stream.

- A fixed trace keeps five simultaneous observations at start, lowest system
  free, smallest ordinary block, highest outstanding ticket charge and end.
  Sampling occurs at checkpoints, changes of scene or waiting state, new
  reservation highs and approximately every 250 ms. The time below reserve
  holds the previous observation until the next sample. Short dips can be
  missed. Use the peak counters too. Blank scene charges mean setup has no
  town context yet.
- System free counts libc free and unclaimed Arena1 once. General native
  contiguous capacity stays blank. The terrain pool and ARAM report their
  own largest spans. ARAM tracks occupied slots, pending broker requests,
  pending bytes and cancellations. DMA waits cover synchronous terrain reads.
- The managed columns distinguish occupied bytes, extent, free payload,
  immediately available ordinary payload, unexposed tail, free-list count,
  protected free payload and largest save-eligible payload. Save requests
  may also use ordinary holes. The GC total saturates at UINT32_MAX µs.
  The request high-water mark covers fulfilled, non-save-sized allocations.
  Preserve any managed OOM log including its failed request.
- Native owner charges count instrumented libc requests with caller padding.
  Internal allocator overhead and unwrapped library allocations are outside
  the ledger. The top ten describe one simultaneous lifetime request peak
  since boot. Start fresh for each route. Individual owner maxima occur at
  different times. Texture and building charges are logical and can overlap
  physical allocations. Denials distinguish budget, slots, overflow, backoff
  and managed fragmentation from real allocator refusals.
- The 2,048-entry PPC ledger uses 16,560 bytes. The 522-word trace and expanded
  sample add 2,496 bytes of array payload outside the existing capture lease,
  plus object headers, fields and code. Measure overhead with A/B, including
  frame timing. Invalid bits 1, 2, 4 and 8 flag bad observations, incomplete
  ledger attribution, a changed heap epoch and counter/clock ambiguity.
  Ledger saturation invalidates evidence without influencing admission.

## Outstanding qualification

Record the exact commit, changes, asset and build hashes, save copy/path,
seed, camera, refresh settings, loader version, card and adapter. Collect
at least five paired repetitions per route and medium where practical.
Separate GC Loader, SD adapter and optical compatibility runs. Use Dolphin
for matched images and deterministic behavior. No emulator or stock
console route was run for this report.

Cover dense summer turns, winter holes and cliff edges, edited terrain
and props, indoor cold starts, shop/home door reversals and late cancels,
water previews followed by first backpack, menus, failed postcards,
normal save/quit and motion with heavy audio. Compare readiness, draw
output, collision, saves and live-owner drift across cycles. Report sample
counts, median and variability along with p95, p99, worst stalls, missed
refreshes, time below reserve and failed essential requests. Start a new
run after switching modes to avoid mixing old and new loads.

Require zero essential failures and no regressions in correctness. Seek
at least 256 KiB more minimum physical free MEM1 or a 20% lower additional
peak on the dominant transition with physical system evidence. Verify
ordinary contiguity at essential requests. Investigate every reserve dip,
p95 regression over 5% or extra missed refresh beyond repeat noise. Review
the results and require green CI before merging.
