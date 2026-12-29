# Visual work and memory

World simulation and collision do not depend on visual residency. Reclamation
runs between completed GPU frames and keeps current scenes and both ends of
the player's doorway pinned.
Waiting for visual restoration does not consume the doorway's traffic timeout;
crowding and stale-location checks still cancel invalid crossings.

## Building memory recovery

The cooker writes package lengths and peak bytes for both versions of each
building part to `building-memory.bin`. The peak includes a second package
charge to cover the temporary geometry copy during retention. A blocked part
reports its own peak. Background villager estimates can request eviction
without appearing as foreground memory requirements.

While a building waits, the terrain cache can return one unused 256 KiB
growth chunk per pass, down to 512 KiB. Active transfers and published
aliases prevent release. After 1.5 seconds the loader can use the smaller
vertex-color version for that part until eviction. After six seconds an
uncommitted doorway is cancelled. If the current view still cannot load,
retries continue and B offers an exit with an unsaved-progress warning.

## System memory admission

The [MEM1 qualification guide](performance/mem1-lifetime-and-peak/README.md)
covers memory diagnostics, the static building loader and fine-mip
admission. **MEM1 optimizations** defaults to On in Debug configuration
and the in-game Testing tab. Profiling remains separately controlled.

The [extended play measurements](performance/2026-12-18-memory-pressure/README.md)
show how free MEM1 and the largest managed allocation change independently
during menu transitions, doorway crossings and saves.

`NativeMemory` samples free libc storage plus the unclaimed MEM1 arena without
adding overlapping model/texture owner charges. It also records failed native
allocation requests. It does not claim to measure the largest contiguous block.

`VisualMemoryPressure` uses a 256 KiB safety reserve, pressure below 1.5 MiB,
recovery above 2.5 MiB for three seconds, and a one-second failure backoff.
An essential request can trigger reclamation before reaching the low threshold.
Fixed-size admission tickets reserve overlapping asynchronous allocation peaks;
completed allocations stay charged until a fresh physical sample includes them.
Required restoration can proceed under pressure when its reservation fits.
Ordinary pressure keeps an optional species warm for at least one second after
it leaves required demand and preserves the three-second grace after a restore.
An actual waiting essential request can bypass those timers for an optional
species outside demand; current scene, doorway and player pins remain intact.
Model package demand follows the final draw mask, including conservative opaque
occlusion. Only demanded actor instances are created; the selected player stays
pinned. An obsolete read cancels and drains before its reservation is returned.
Under outdoor pressure, eligible species beyond the lookahead area retire first.
Within each group, the oldest unused package goes first.

The coordinator retires one unused owner per grant. Candidates include released
texture leases, unused dropped-item buffers, outdoor tree resources and unused
room floors/walls. Outdoor terrain cache and floor leases suspend indoors;
optional UI geometry caching and full ground-texture upgrades yield to pressure.
Resource owners clear borrowed bindings before freeing their native storage.
Reservations outlive asynchronous work and are cancelled only after cleanup.

Demand/readiness preparation and physical sampling finish before the shared
one-millisecond executable residency grant starts. Required building parts run
before optional reclamation scans. Before/after-draw opportunities spend only
the same unused CPU credit; drawing does not replenish it. Preparation telemetry
still counts the entire demand, sampling and work cost.

Building shells/doors follow their draw mask. Current-room drawn parts and
explicit player crossings request interiors; proximity and offscreen NPC
journeys do not. Closed composites remain comparison assets. Indoor saves defer
outdoor region/cache preparation until an explicit exit.

Villager startup keeps the selected player first, then prepares species outside
the initial view before the required cohort. Each unused package reaches ARAM
before another load starts. A dense saved view therefore cannot consume the
temporary load headroom needed to prepare an unused final species.

## Menu and travel assets

The icon sheet streams one 4 KiB block row at a time. Each selected column
uses an 8 KiB tile that can serve another band. The source hash covers the
entire original package. The first requested band is decoded during hashing.
The backpack can cache all 32 tiles in ARAM while keeping only visible icons
in MEM1. Postcards request one writing paper tile and reuse that tile and the
24 KiB screenshot across failed departures until the menu releases both.

The asset cooker packs all tab, map and Save & Quit headings onto the same
three pages (48 KiB). They share a single texture lease across tab switches.
Variable headings use all eight pages. Page selection is part of the texture
cache key. An ARAM snapshot, when available, covers the whole font so
changing tabs can restore any subset. While saving, the indicator uses the
system font and drops the menu heading. A normal save restores the Settings
heading before queuing card maintenance. Both jobs use the same background
worker, so reversing that order stalls the first frame after saving. The game
caches grid labels by town dimensions and refreshes backpack amounts when
their values change.

## Visibility and snow

Existing backface, camera-frustum and cylindrical-horizon culling remain.
Conservative opaque building and raised-terrain bounds can reject complete actor
bounds before animation and submission; partial silhouettes remain visible.
Eight-metre object bins share nearby candidates across tree, ground-marker and
placement selection. Final precise visibility tests still decide drawing.

Only fully snow-covered flat grass pages omit their hidden base ground. Buried
small objects require uninterrupted snow across their footprint and a halo;
paths, dents, terraces and edges preserve geometry. Tall item billboards remain.
Undented pages without snow boundaries use the simpler snow shader. Boundary
pages use the same streamed 128/256 KiB mask to clip the cap above a white
25 cm ramp to bare ground, including clear-ground patches. Ramp geometry is
cached per selected page and shares normal ground shadowing. Indoor retirement
releases derived snow masks and geometry. Snowfall preserves main
behavior by settling dents to one shallow visit; settled wear needs no active
recovery timestamps. Recovery scans only lazily allocated active chunks.

All snow ownership is seasonal. Outside winter there is no town snow owner,
wear/recovery storage, derived coverage/visibility cache, ramp mesh, native
snapshot, mask or smoothing workspace. Winter exit also retires the snow
particle stream and cancels outstanding snow memory reservations. Re-entering
winter creates fresh state; ordinary movement skips snow processing entirely
in other seasons.

## Threshold selection

Tests choose projected screen size rather than a universal player-distance
cutoff. Useful villager mesh variants enter at 24 pixels high and return to full
detail at 30 pixels. Qualified fox, bunny and giraffe assets remove about
14–22% of triangles with sampled normalized animation error below .05. The
worst sampled fox error projects to about 1.36 pixels at the 30-pixel upgrade
request threshold; an asynchronous upgrade completes when its resources are
ready. Separate 48/60-pixel hysteresis reduces distant pose updates
from 30 to 15 Hz. The selected player's shared species and indoor scenes retain
full geometry. Variants below 12.5% triangle reduction avoid replacement I/O. Shared NPC
cohorts restore and replace atomically, with all instances included in admission.

Terrain uses independently published 8x8 m regions. Only the current camera
window and a six-metre guard in two-metre buckets create construction demand.
Startup waits for this local window, not all 972 map/envelope regions. Nearby
work is prioritized at the entering edge; already prepared distant regions are
cached up to 2 MiB of ARAM and 192 region records, then reclaimed oldest first.
ARAM owners are acquired lazily in 256 KiB blocks, with independently recycled
1 KiB region ranges. At most eight owners avoid per-region broker and memory
sampling costs; empty blocks are returned. The cap includes alignment/slack.
Current/pending draw aliases and owned DMA transfers veto eviction.

One reusable CPU builder constructs two half-sections. Its arrays feed the same
SDK vertex conversion directly into private native staging, without temporary
GPU meshes or scratch uploads. Identical part classes are coalesced within their
original shadow page, preserving vertices, UVs, colors/receiver alpha and index
rebasing. Asynchronous writes publish the region only after every byte lands.
Neither writes nor the ordinary cache binds busy-wait during movement.

The [MEM1 draw cache](aram-terrain-cache.md) starts at 512 KiB and can grow to 1 MiB. Reusable native build workspace is about
272 KiB. Nearby DMA may use all otherwise idle aliases in the existing fixed
256-view pool; a separate 128-prefetch cap must not leave the margin incomplete.
The workspace is created only when construction is needed and released with the cache
indoors. First allocation reserves 384 KiB including metadata/guards; warm work
reserves only its 8 KiB metadata allowance and continues despite larger waiting
model demand. Cancellation retains workspace debt
until physical sampling. Region metadata and CPU arrays remain bounded.

Movement uses the shared residency deadline and a dedicated 0.5 ms draw-time
construction grant, so selection cannot starve region jobs. Individual stages may exceed a remaining grant;
no additional stage is knowingly started after its deadline. Initial loads,
explicit distant view changes, edits and season resets may use the existing
loading screen. Ordinary movement/reversal checks inject slow construction and
2/8/16-poll read/write DMA; native fixtures cover exact payloads, hard limits,
protected eviction, cancellation, suspension and repeated region reuse.

Priority calculation reuses occupied row intervals collected with draw demand;
one exact nearest candidate per row replaces the all-page search.
Resident entry membership uses a fixed 2 KiB index instead of scanning all
256 aliases for each missing part or readiness check. Completed speculative
transfers do not republish unchanged drawable chains. Suspension, eviction and
reset remove the corresponding membership without per-frame allocation.

Derived snow edges reuse that nearby selection and its entering-edge priority.
An edge-presence map is filled by the existing coverage pass, so only the
nearest eight offscreen pages containing edges enter lookahead.
The same map omits current pages with no edges. A fixed 2 KiB page index finds
cached edge owners directly; retirement, sorting and drawing visit active pages
rather than the entire spare pool. Neither index enlarges geometry caches.
Only current pages draw; offscreen edge payloads are capped at 64 KiB, with at
most one guard mesh upload under a dedicated 0.2 ms grant that begins after
current-page preparation and bookkeeping, so an exhausted shared deadline cannot
starve snow lookahead. Coverage
counts/signatures are cached per revision, including deferred pages, so admission
retries do not recollect terrain. Unadmitted guards do not block the current
view; becoming visible reuses an already prepared mesh.

Host geometry and native allocation tests establish policy bounds, ownership
and failure behavior. They do not establish physical GameCube frame-rate gains.
Native cooked-asset memory/error reports and emulator acceptance supplement
these tests; hardware measurements remain a separate qualification.

Snow rim brightness follows the angle between the cylinder surface's upright
direction and the player's upright at the current focus. A projective GX
position lookup recovers the angle independently of terrace/snow height and
camera pose, increasing symmetrically to white at thirty degrees. It reuses
the 128-byte lookup and existing snow draw; no vertex normals, mesh rebuild,
additional collection pass or per-frame texture upload is needed. The live
darkness/strength controls and zero-strength stage bypass retain their record.

## Idle work and optional effects

Model-light points are projected and uploaded only when lighting is active and
their layout, terrain or cylinder focus changes. Gain changes still reach the
native renderer every frame. Exact building origins, existence and definitions
invalidate the cache; failed publication remains eligible for retry.

Cloud coverage reuses the exact repeating samples for the supported 32/64-metre
patterns, then combines each destination with its own terrain and lamp texel.
The fast path needs only a 64-byte stack row. It reduces bilinear samples from
16,640 to 1,024 normally or 4,096 in winter, with the original scalar path for
other scales or motion bounds. An independent scalar oracle checks 12,853
complete masks byte for byte. Host benchmarks show 52–64% lower mask-generation
CPU time; these are not GameCube frame-rate measurements.

Path demand follows requested drawable sections, including pages whose DMA is
pending. Speculative prefetch pages do not request path art or the native mask.
The result is reused until the town, path data, terrain or drawable selection
changes, so unchanged views perform no section scans or allocations.

Optional water optics reserve their complete native allocation peak before
initialization or resize. At 640×480 the two maps and refraction capture own
169,984 bytes, plus a 1 KiB admission guard. Required reservations take priority;
waiting essential demand, allocation backoff or less than 1 MiB of unreserved
headroom retires optics before essential residency pumps, even if the scene is
still loading. The small capture can remain warm during global pressure
hysteresis. A cold capture can recover after three seconds of stable headroom
when its full allocation peak still leaves that 1 MiB margin. This exception
does not clear global pressure or admit unrelated optional owners. Transparent
water remains available when optics are denied.
Short visibility gaps retain storage for three seconds without capture or draw
work; longer absence releases it. Allocation failures drain partial owners and
back off before retry, and completed reservations remain charged until sampled.
