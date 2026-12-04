# Snow indents from the shadow map

![Raised white snow and its textured openings rendered in Dolphin](raised-layer.png)

Regular winter grass gets a slightly darker snow layer with a white horizon rim
about 20 cm above the original tile. That includes level grass on upper
terraces. Roads, water, white building pads, ramps, cliff lips and interiors
use their usual surfaces. Select **Winter** in **Season preview** to see the
effect year-round in a console build.

At boundaries with uncovered ground, a matching snow ramp tapers from the raised
snow to the original ground over 25 cm on the snowy side. This includes
object footprints, visible paths and authored clear-ground patches, including
patches whose collision tile remains grass. Adjacent ramps meet at corners.
Only selected terrain pages hold ramp meshes; unchanged pages reuse their
indexed buffers. The existing depth mask clips the raised cap above each ramp.

The default body reflectance is 227/255. A camera-dependent grazing band restores white
at the cylinder horizon, before daylight, shadows and lamps. Its projection
meets the lower and upper terrace horizons and follows fractional scrolling.
Only existing snow batches whose 8 m page can intersect the band bind the
shared 32x4 I8 lookup and add one TEV stage/sample. Foreground batches skip it.
The full-view diagnostic ground ring conservatively retains that single stage.
The ramp meshes use the same snow treatment through their own receiver scope.

There are no new geometry, normal streams, draw calls, scene collection passes,
depth-mask pixels or per-frame allocations. GX derives the grazing coordinate
from existing indexed positions and their world matrix. Eight scalar camera, tuning and
cylinder values publish once per winter outdoor preparation; the basis changes
only when camera height or cylinder parameters change. Storage is one immutable
128-byte lookup, a 60-byte view and a four-byte publication flag, plus linker
alignment and code. The lookup is flushed once; walking does not upload it.
This narrow cylinder approximation does not add view-dependent footprint normals.

The renderer draws the textured floor and then reuses the indexed grass
mesh for the white layer. Tile entries use the same movement path as road
traffic. The first visit makes a small dent and the second widens it while
keeping the surface white. The third visit exposes a small patch of ground
at the center, the fourth widens the opening, and the fifth clears the tile
up to its shaded rim. Standing and movement within a tile add no visits.
While snow falls outdoors, each dent refills to the first indentation
level over seven minutes of active snowfall after its latest visit. The
ground closes over and the shallow white track stays visible until the
player re-enters town from the title screen or another town. Turning off
snowfall or previewing rain pauses recovery. Outdoor snow continues
refilling while the player is inside. Path coverage and visit history
follow their existing rules.

Smooth snow transitions are always enabled: footprints ease in over 300 ms
and the finer stages of snowfall recovery appear near the player. The renderer
updates the existing mask up to ten times per second. Under memory pressure it
temporarily releases the smoothing workspace, then restores it automatically
when headroom returns. The underlying wear and save data keep the same rules.

The depth field is a demand-allocated I8 texture with four texels per metre.
In normal outdoor views, a 512×256 strip spans the submitted terrain from
north to south. The renderer retains overlapping rows and rebuilds the
incoming rows from the town's wear data. The strip includes extra samples
for filtering and rim shading. Views that exceed its capacity use the
full 512×512 mask. A tile entry updates the GX blocks it touches and the
blocks affected by its rim. Snow receives the same IA4 shadow and lamp
textures as ordinary ground. The raised winter pass adds one visible grass
submission and one depth binding on worn snow or pages with boundary ramps. Ground collision continues
to use the original surface.

The game can release the derived depth mask indoors and while writing a save.
Town-wide wear, snowfall recovery, and weather continue independently. The
renderer prepares the mask again before drawing the outdoor scene.

Outside winter the town has no snow controller or wear/recovery arrays, and
movement and simulation skip snow updates. Leaving winter releases native
snapshots, masks and smoothing buffers, derived coverage and visibility caches,
ramp meshes, snow transforms and outstanding snow memory reservations. The
shared precipitation renderer also retires a previously prepared snow stream.
The season-change boundary collects the retired managed buffers immediately.
Returning to winter creates fresh snow state. Saved winter checkpoints remain
readable in all supported save formats.

Once both edge-sharing tiles expose ground, the mask extends the shallower
cutout's cross-section between their centers. The existing rounded ends
remain at the ends of the track. Both axes can join at bends, and a fully
connected 2×2 patch fills its inner corner. Joins require level grass on
the same terrace. As snowfall refills the shallower tile, the strip
narrows and closes with it. The original mask, local dirty blocks and
raised snow draw also handle joined cutouts.

The image is from the earlier standalone raised-layer experiment. Its
fixed impressions demonstrate the same cutout and shading used by the
interactive layer.

The original [flat relief comparison](comparison.png) predates the raised
layer and shows both page resolutions. Its CPU preview can be regenerated
with `python3 docs/concepts/snow-indents/preview.py` from the repository root
with Pillow installed.

## CPU mask updates

The renderer keeps the same I8 mask, TEV relief, alpha cutouts, raised snow
and boundary ramps. Its CPU update path uses two optimizations:

1. `SnowWear` records changed packed-byte offsets in a lazy `ushort[256]`
   journal. An offset identifies both tile nibbles in that byte; duplicate
   offsets are allowed, so recording a step needs no search or deduplication
   bitmap. Ordinary footsteps and recovery batches accumulate until the
   renderer successfully publishes them. The journal adds 512 payload bytes
   while native snow residency is active.
2. The native rasterizer reads a 312-byte constant table of floating-point
   visit-profile endpoints. Nine rows cover the relevant texel positions and
   four cover track-join cross-sections. Recovery interpolates these endpoints
   before I8 rounding. Neighbors that cannot contribute positive depth are
   skipped: each texel reads one to four neighbors instead of nine, averaging
   2.25 over a tile. No extra normal map or per-frame allocation is introduced.

### Change publication contract

`NativeShadows.Snow` passes five arrays (wear, terrain, coverage levels,
optional recovery stamps, optional changed offsets), followed by revision,
terrain revision, winter flag, focus, elapsed milliseconds, snowfall ticks,
minimum and maximum submitted rows, journal base revision and journal count.
`tools/patch-native.ps1` patches this exact fifteen-argument bridge.

The native fast path requires a previous snapshot and a journal whose base
revision matches that snapshot. It compares and copies only the listed wear
bytes. The previous snapshot remains intact until smoothing, dirty-block
rasterization and texture publication finish. A successful call is then
acknowledged in managed code; denial, failure and retry backoff retain the
pending changes. Offscreen changes still update the snapshot even if they
produce no texture upload in the current strip.

Count `-1` requests a full resynchronization. Missing history, overflow, a
checkpoint restore, town-entry reset or native retirement must use the full
path. A mismatched base revision also falls back. Full resynchronization
refreshes the visual sample even when the gameplay revision is unchanged.
Changing `SnowWear` owners retires the previous native snapshot and invalidates
the managed storage-demand cache, because two owners can have equal revisions.
Successful retirement and winter exit release the journal. Save formats and
authoritative wear/recovery rules are unchanged.

The ordinary sparse path also checks the changed offsets for wear presence,
avoiding the old whole-town presence scan. Clearing a nonzero byte triggers a
conservative presence scan; normal recovery leaves a shallow dent and does not
need this fallback. Terrain changes retain the broader existing dirty pass.

### Validation and diagnostics

`NativeShadows.Stats(19)`, `(20)` and `(21)` report the last snow call's packed
bytes compared, snapshot bytes copied, and wear-presence bytes read. One normal
journal entry needs one compare and one copy instead of 7,680 of each. These
are work counts, not elapsed times or an FPS claim.

Native fixtures compare table output against the original stamp formulas for
all byte-valued wear samples, including fused arithmetic, joins, borders and
mixed fields. Journal fixtures compare sparse updates with the full-diff path,
including smoothing, strip movement, failures and reconstruction. Managed
fixtures cover journal overflow, acknowledgement, retirement and owner changes.
Run the selected checks with `tools/test-changes.ps1 -BaseRef origin/main`;
use `-NativeInProcess` inside the configured Linux toolchain. GameCube frame
timings and physical-hardware appearance still require hardware qualification.

## What the renderer supports today

[The shadow cache](../../../tools/native-shadow-union.h) packs 4-bit cast
shadow coverage into intensity and 4-bit baked lamp strength into alpha.
[The GX hook](../../../tools/native-shadow-union-gx.inc) reads both. The
independent model point-light path can still light objects when a receiver
forgoes the baked lamp pool. Detailed pages have 30 interior texels across
8 m, or one texel every 27 cm, with a one-texel gutter at each edge. The
outdoor fallback field runs at 1 texel per metre. The detailed cache is
allocated around shadow casters, so snow away from those casters needs
explicit residency within the existing page budget.

## A. Bake directional relief into IA4 alpha

Rasterize a world-space depression profile wherever snow is compressed.
On the CPU, sample its slope in the chosen light direction and pack the
signed brightness change into the existing alpha nibble, with code 8
representing flat snow. Leave the shadow intensity nibble unchanged. In
the winter snow receiver, decode alpha around that exact neutral value
and apply the signed brightness before the cast-shadow tint. Use a
neutral-alpha texel for an empty snow page.

This keeps the existing one-byte texel and uses a single relief sample.
A snow receiver using this encoding gives up the baked lamp pool. Because
snow and adjacent ground can share a page, the cheap design uses the
snow interpretation for the entire eligible winter page. Draw snow
relief only on snowy surfaces, and suppress baked lamp reads on all draws
bound to those pages unless a separate lamp source is added. Keep the
existing encoding for interiors and other ordinary pages. Rebuild the
snow channel when marks or the baked light direction change. Fast light
direction changes would create page update work, so use a fixed direction
for the first test.

## B. Store depth in RGB565 and derive relief in GX

Pack cast shadow in red (5 bits), snow depth in green (6 bits, zero is
flat), and the baked lamp pool in blue (5 bits). Read red and blue via
TEV texture swaps. Sample green on either side of the pixel along the
world-space light direction, subtract the samples and use the signed
difference to brighten one wall and shade the opposite wall before
compositing cast shadows and lamps.

Two offset texgens can share the same texture binding. Keep each offset
component within half a texel so bilinear filtering at page edges stays
within the existing gutter. Generate gutter texels from the same
world-space marks as the interior. A future version can move the light direction with the time of
day. Replacing the published IA4 copies would reduce the additional storage to
192 KiB, with corresponding changes to the other shadow receivers.

## What to verify in game

- Gate the effect to snow-covered outdoor ground using the same season
  selection as the floor. Check roads, water, cliff faces, interiors and
  non-winter seasons. Verify that an opening exposes the original height.
- Keep the snow field independent of cloud and actor composition so
  moving shadows do not erase marks. Test a mark spanning a page edge,
  eviction and reload, and a transition between detailed and fallback
  pages. Account for displaced shadow pages if snow requests compete
  for slots.
- Test broad indentations first. The preview shows softened, stylized
  footprints at 27 cm per texel. A crisp tread would require finer
  coverage. Check overlap under cast shadows and near a streetlamp,
  then measure upload and TEV costs in Dolphin and on hardware.

## Whole-town memory test

The [native lifecycle fixture](../../../tests/native-shadow-lifecycle.c)
checks the individual wear levels, sparse uploads and every cell in a fully
travelled 128×120 town. The rolling I8 mask uses 128 KiB. The ordinary shadow
cache uses 439,296 bytes. Its CPU copy of static coverage stores two texels
per byte and expands them before composition into the original IA4 pages.
Together the shadow cache and rolling mask charge 570,368 bytes to the native
allocator, 208 KiB less than the earlier full-mask layout with one byte per
static texel. The full-mask fallback charges 701,440 bytes with the shared
shadow cache. These totals cover the two graphics allocations. A winter-only
native snapshot holds 7,680 packed depth bytes and a 30-byte page bitset. The
town allocates its 7,680-byte managed wear array only in winter. Active recovery
uses sparse chunks; its optional 30 KiB renderer view is released indoors or
under memory pressure. Winter coverage uses two one-byte-per-tile arrays.
Boundary geometry is bounded by the selected terrain pages and admitted through
the shared memory policy. None of these snow working buffers or their
reservations survive winter exit.

Snow tuning is available in Debug / testing: darkness 0-50% (1% steps,
default 11%) and rim strength 0-500% (25% steps, default 100%). Left/Right
updates the next frame, A resets the selected value, and B saves and closes.
The title debug menu exposes the same saved controls. The 44-byte settings
record is unchanged in size; older records receive the defaults. Zero rim
strength skips its texture binding and TEV stage. Tuning changes constants,
without regenerating or uploading the fixed 128-byte mask.
