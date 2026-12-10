# Winter movement preparation

Traffic classification previously dispatched `TownPaths.Set` for every town
cell every ninety dirty simulation ticks. Classification now reads existing
packed styles and publishes only changed cells. The same histogram, ranking,
tie retention, visit threshold and publication interval remain authoritative.
Differential fixtures compare against the original algorithm, including dense
towns, service-building overlays and legacy selected paths.

Snow edges use a separate coverage revision. A path becoming visible still
changes its snow border; an already visible path becoming more opaque only
updates the existing I4 path mask. This avoids repeating the full-town snow
coverage scan for positive opacity changes. The extra revision is one runtime
integer, with no new save fields or buffers.

Native snow blocks inspect their twelve-cell effective stamp neighborhood.
Empty neighborhoods rasterize the exact integer border pattern directly;
stamped neighborhoods retain the original depth, joins and recovery raster.
Byte-level differential fixtures cover border neighborhoods, every stored wear
stage, visual recovery, joins, cutouts and the streamed town boundaries. The
same strip, preview buffers, sampling, cache publication and GX layout remain.

Required terrain preparation reconciles pending physical-memory observations
after resource adoption. Completed reservations remain charged until a
successful allocator sample; in-flight reservations and the safety margin stay
intact. Warm preparation boundaries add no clock reads or allocator queries.
Tests cover the recorded completed-hamster/snow-page contention, failed reads
and real insufficient-memory rejection.

These changes remove redundant work without adding texture files, render
passes or persistent rasters. Classification and dense snow rasterization are
still synchronous; emulator movement captures must verify their actual cost.
Physical GameCube frame-time qualification is separate.

Actual drawable actors remain separate from imminent model package demand.
The existing actor visibility pass also publishes expanded 12/24 metre masks,
including conservative occlusion bounds. Pressure reduces the guard and an
essential headroom wait suppresses it. Foreground restores take precedence;
lookahead packages cannot hold scene or required LOD readiness. Never-loaded
cold lookahead pauses under memory pressure and never requests reclamation.
This avoids repeated package reads and cancellation while an in-flight guard
reservation competes with essential snow allocations. Sliced ARAM restoration
and bounded warm-instance preparation retain their separate headroom checks.

Building exteriors use a separate four-metre guard for shell and door parts.
It never requests an interior or changes the actual drawing/occlusion mask.
Guard starts fit the existing component cap and physical safety reservation;
essential pending work wins. Already completed guard loads drain normally so
their reservation cannot block foreground work.
The exterior opportunity precedes model restoration within the same shared
grant, so an indivisible NPC step cannot consume all of its remaining credit.

When required terrain overtakes speculative preparation, the current
unpublished guard bake cancels before the next stage. Its existing phase field
retains the cancellation latch across asynchronous drains and camera reversals.
The builder then selects missing visible terrain first, with the same scratch,
cache size and per-opportunity budget.

Profiler-only scene-state markers distinguish generic model/building loading
from missing landscape. They add no per-frame clock reads or formatting in
normal play and keep the existing pixel telemetry protocol unchanged.

Imminent actors can prepare one existing skin-instance slot before reveal.
A cold package includes at most one extra imminent instance in its reserved
peak; resident packages prepare at most one optional instance per grant.
Current actors win, outer guards never speculate on skins, and an essential
headroom wait suppresses this work.

The after-draw outdoor residency opportunity runs region generation before
DMA selection, while the before-draw opportunity retains DMA-first ordering.
Both consume the same original deadlines and shared credit. Snow allocations
can reconcile completed ownership immediately before admission, including
between published edge pages, through one coordinator callback. In-flight
reservations remain charged and failed physical observations release nothing.

Outdoor presentation waits for the player, terrain and required building
parts. Ordinary outdoor NPC restores continue behind the live world; unready
actors use the existing render omission and appear after their model and skin
instance publish. Simulation and collision keep their authoritative state.
Background NPC package admission leaves room for its full physical overlap,
its still-charged peak reservation and 64 KiB of entering scenery. The normal
ticket remains the package's original peak; this adds no resident allocation.
Visible NPC demand can request reclamation for that headroom, while speculative
demand skips it without raising an essential wait. Player and portal work keep
their original admission, and already active restores drain normally.
Initial startup, rooms, portal readiness and explicit model inspection keep
their strict gates. This avoids spending additional resident memory to make
every view transition wait-free; a villager can appear after the scenery.

Generated-code size policy keeps the small Koban footprint getters/containment
test and live path queries eligible for normal gameplay optimization. They run
inside town tile, collision, traffic and AI queries. Save, migration, custody,
path routing and tessellation retain their compact policy; compiler flags and
resource budgets stay unchanged. A fixture and generated-source assertions
check the exact hot-method exclusions, including similarly named cold methods.

Cold DNMD model reads previously held the managed executor gate during each
blocking 4 KiB file read. The next gameplay safepoint therefore waited for disc
I/O, even when the visible scene did not need that model. The game-owned native
patch releases that gate only around the existing bounded native read. The
package destination remains privately owned until the pending task drains.
Existing storage exclusion protects close, seek, unmount and shutdown; error
handling, model validation and publication run after gate reacquisition.
Application-thread, manual-scheduler and class-initialization calls keep their
original synchronous path. No new read buffer, file handle or persistent owner
is introduced. A native concurrency fixture exercises the actual patched read,
scheduler predicate and exclusion loop, including blocked reads, cancellation,
short reads, interrupted reads, EOF, failures and shutdown.

The December 10 follow-up log identified terrain misses separately from NPC
readiness. Its repeated 128/256 KiB mask replacements crossed the old strip's
63-row capacity. Current normal-view samples need up to 66 guarded logical
rows. A 272-row native texture holds 67 logical rows, including the reserved
publication row, for 136 KiB: 8 KiB above the old strip and 120 KiB below the
full fallback. It reuses the same allocation while crossing the sampled page
boundaries. The 256 KiB fallback remains available for genuinely wider demand.
Clamped textures without mipmaps permit these dimensions; see the
[libogc texture initialization contract](https://github.com/devkitPro/libogc/blob/master/gc/ogc/gx.h).

Terrain preparation uses the remaining existing scenery deadline to finish
its movement margin. Prepared required geometry gets transfer priority over
speculative construction. Publishing a required region returns any remaining
grant to binding immediately, without a fresh deadline. The region, ARAM,
MEM1 and view limits stay fixed. Late-selection diagnostics distinguish missing
construction from missing binding, and count completed guard cancellations;
the existing selection/publication loops supply these values.

Host scheduling fixtures exercise delayed transfers and variable indivisible
stage costs. They verify ordering, admission and deadlines, rather than claim
console throughput. Manual winter gameplay timing remains a separate check.
