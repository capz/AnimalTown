# Cliff-batch visibility: technical design for review

Status: approved by the owner on 2026-12-18; Phase 1 implementation in PR #268.
Implementation and validation scope: see [cliff-batch-visibility-evidence.md](cliff-batch-visibility-evidence.md).
Target: physical GameCube. Interim evidence: Dolphin image comparisons, geometry
oracles and CI; ship only low-risk changes in this cycle. Physical hardware
measurement is a follow-up requirement for default-enabling complex splits.

## Existing behavior / constraints

- `TerrainWalls` builds only exposed soil faces, plus ground-textured caps and
  lips. The same baked vertices undergo cylinder row interpolation and the
  runtime `ScrollTransform`. Straight and diagonal walls, river-bank joints,
  and multiple terrace levels share the renderer.
- The classic rolling terrain cache uses 8x4m sections; the regional archive
  combines two such sections into 8x8m pages. The existing camera/horizon
  selector is deliberately conservative, including player height 0..4m and
  sub-cell motion. Retain all of its streaming, readiness, repair and guard
  guarantees. A cliff cull is a submission optimization, not cache admission,
  geometry deletion, collision, navmesh, shadow caster or save-data change.
- Soil is already one material batch per section, while caps and lips share
  ground batches. Splitting all eight directions or duplicating material meshes
  would increase draw calls, mesh descriptors, native allocations and possibly
  the number of texture/binding changes. The first experiment must not do that.

## Phase 1 — zero-extra-draw-call directional rejection and tight bounds

### Directional test

During geometry baking, compute outward-oriented planes from the *actual*
three bent vertices of each nondegenerate soil or lip triangle. Match existing GX
front-face winding using an explicit orientation fixture; do not infer facing
from compass direction, player heading, or unbent tile normals. Set aside
unknown/degenerate planes; they may not be used to eliminate a batch.

Choose a local origin O near the batch center. For each normalized plane
`n[i]`, compute `d[i] = -dot(n[i], v0[i] - O)`. Store component-wise minima and
maxima of normals and a maximum signed plane offset dmax. At submission,
transform the actual rendering camera eye into the baked reference frame once,
then calculate `s = eye - O` and the conservative upper bound:

```
U = dmax
  + (s.x >= 0 ? nmax.x : nmin.x) * s.x
  + (s.y >= 0 ? nmax.y : nmin.y) * s.y
  + (s.z >= 0 ? nmax.z : nmin.z) * s.z
```

Only reject when **every** triangle is proven back-facing (`U < -epsilon`,
with winding verified and a numerical guard). Otherwise submit the entire
existing batch to GX, including grazing angles, opposite-facing river-bank
joins and mixed-direction sections. There is no per-triangle scan every frame,
no geometry rewrite, no new draw call and no additional directional mesh.
Aggregate metadata using the same origin when the archive merges the two
8x4m halves; merging with incompatible origins must rebase the intervals or
fall back to visible. Geometry changes invalidate metadata atomically with the
mesh. If archive metadata cannot be published coherently, leave archive culling
on the old path until separately proven.

### Independent tight wall bounds

Accumulate a real AABB from submitted soil and lip vertices (separately) at bake time (including
all cliff heights, river bank geometry, and cylinder chord points). Retain
it with the same mesh lifetime and revision. At submission, transform its
eight corners using the exact scroll transform and test the enclosing world
AABB against the actual camera frustum. Equivalently transform the frustum into
the baked coordinate system if this is cheaper and can be verified. Use the
existing 0.025m frustum guard or a larger proven numerical margin. Do not rely
on `RenderView.Box`'s current height-1m convenience overload for a raised camera.
Only reject completely outside bounds; crossing the edge or near plane is
retained. Test actual eye height, aspect ratio and camera pose. Unknown camera,
unsupported inspection mode, stale or invalid metadata and preview geometry
must default to drawing unchanged geometry.

Compute this independently of ground visibility; the parent terrain section
can remain visible while its soil or lip batch is not. Keep cap geometry independent of wall-lip
visibility and preserve its rendering. Preserve ground, snow, water, shadows
and receiver scopes. For lips, classify the wall-lip part at construction
separately from each material's upper/lower caps. The owner explicitly allows
separate lip mesh draws immediately: first build a separate lip batch per
existing ground material, reuse the material and avoid redundant binds by
submitting adjacent to its cap batch. Preserve original UVs, winding, receiver
alpha and shadow sampling semantics. Track the incremental draws, material
binds, allocation and triangles and compare to baseline. Then optimize the
lip split with a safe same-material index/range submission if available;
do not assume the SDK can draw arbitrary ranges. A measured regression or
visual mismatch means retaining the old path or leaving the experiment off. The initial prototype
should measure both tests independently and in combination. Prefer whichever
cheap rejection test saves most work first if the evidence supports it.

### Data and ownership

Store only compact POD scalar metadata (six bounds floats, six directional
interval extrema, one plane offset, local origin/validity as required);
no additional resident per-triangle arrays. Separating caps and lips may require new bounded mesh descriptors and buffers; report the actual memory delta (including empty slots, pooling/reuse and cache residency). Ordinary legacy streaming owns
metadata alongside `TerrainSection.Walls`. For archived terrain, explicitly
associate metadata with the soil part (kind 106), lip part identity/material,
and region revision. Never interpret a combined cap/lip ground material part
as lip-only. In the
absence of a proven archive-native integration, remain conservative and do not
alter archive lifetime, selection, DMA or residency. Gallery/debug geometry
is unchanged unless a supported real camera is explicitly verified.

## Phase 2 — measured directional grouping, not default

If Phase 1 rejects too few mixed-direction soil batches, prototype grouping
by cardinal or diagonal orientation *only within a high-triangle-count batch*.
Retain actual bent-plane rejection per group. Compare two options:

- Separate native meshes by material and direction. Simple but may add GX
  draws and memory; retain existing coalescing for small or mixed batches.
- Reusable compact index selection for all visible directions within one
  material submission, if the pinned SDK has a safe and efficient API. Do not
  duplicate the vertex mesh or trigger per-frame full native uploads. Preserve
  the material/receiver shader's original anchor independently of index order.

Use a proposed 20% reduction in submitted wall/lip triangles in matched
cliff-heavy scenarios as the minimum reason to retain a complex prototype,
not as proof of hardware speed. Record the actual measurements and reject
extra-draw default enablement until physical GameCube profiling justifies it.
Do not invent a triangle or draw-call gain. Discard both alternatives if added
CPU preparation, GX overhead or memory costs outweigh savings. Actual terrain occlusion, global
height-envelope changes, per-triangle CPU culling and general LOD are not part
of this proposal.

## Validation and release gate

1. Unit and geometry tests: all cardinal/diagonal orientations; river-bank joins
   with opposite winding; clipping at page edges; both elevated tiers, ramps,
   cylindrical curvature and fractional position; near/grazing/far views;
   widescreen and 4:3. Compare metadata decisions against a per-triangle oracle:
   zero false rejections. Compare visible cliff silhouettes, caps/lips and snow
   cutouts with identical input. Confirm geometry/shadow data are unchanged.
2. Integration: no extra draw calls for the directional-test metadata path; lip separation may add a draw, as accepted in the interview; count rejected soil and lip batches and
   triangle submissions with separate direction and bounds reasons (each batch
   counted once), compare base/snow pass counts, material bindings, CPU submit
   time, frame-time p50/p95/max, resident/peak MEM1/ARAM, mesh/index uploads and
   terrain stream repairs. Validate metadata on recycle, season changes and
   town reset. Unknown/invalid camera and debug views must conservatively draw.
3. Evidence: capture identical seed, memory card, weather, camera route, build
   provenance, winter with openings, summer, lower/upper-tier routes, ramps,
   dense diagonal cliff corners, offscreen and back-facing walls. Capture idle
   and continuous travel using current Capture mode/decoder and report emulator
   and physical GameCube separately. CI and screenshot/oracle checks precede
   enabling low-risk defaults. Until then, the candidate is only available as a
   default-Off, memory-card-persisted Debug / testing switch. Use the same executable
   for matched On/Off captures; wait for any streamed terrain rebuild to settle. Physical benchmarks can follow for the no-extra-
   draw-call path; the more complex directional split remains conditional on
   measured GameCube results. Never treat a lower submitted triangle count as
   proof of faster hardware execution. Keep or discard complex options based on
   real measurements and visual equivalence; report any unavailable hardware
   evidence honestly.

Sources: `TerrainWalls.cs`, `TerrainSection.cs`, `TerrainRenderer.cs`,
`TerrainArchive.cs`, `TerrainArchiveView.cs`, `TerrainSectionBounds.cs`,
`CylinderWorld.cs`, `RenderView.cs`, `Program.cs`. Related snow experiment:
[snow-base-culling-follow-up.md](snow-base-culling-follow-up.md).
