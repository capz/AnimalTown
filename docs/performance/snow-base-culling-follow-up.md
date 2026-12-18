# Follow-up: finer-grained snow base-surface culling

**Status:** proposed experiment; not enabled by this change. The conservative
renderer must continue drawing the underlying terrain wherever snow coverage
cannot be proved opaque. Performance and image-quality gains are unmeasured.

## Opportunity

AnimalTown draws its original terrain and then draws an eligible grass surface
again, lifted radially by `SnowVisibility.Height` (0.10 m). The native GX snow
receiver uses the I8 depth/relief mask to shade indents and cut openings out of
the raised surface. Paths, bare patches, cliffs, ramps, and snow-edge transition
meshes require the original ground wherever it could show through. This is not
an extra plane at the bottom of a cliff.

The conservative test in `SnowVisibility.CoveredGround` treats an entire region
and its one-cell halo as a unit: level pristine grass, no paths and no wear.
This deliberately leaves some base geometry in the draw when only one small
area might be exposed. A densely travelled terrain page may mostly contain
opaque snow, and an isolated shallow dent may not actually cut an opening.
Level grass on a raised terrace may also be fully covered away from its edge.
A smaller-grained classification could avoid submitting more base triangles
without reducing the snow surface, shadow, path, or edge draws.

## Proposed aggressive variant

1. Classify **base pass** ground coverage independently of the snow pass. Begin
   with short horizontal strips or 2x2 m blocks of already-snow-eligible level
   terrain. Consider the actual material and receiver tags, not only collision
   terrain (a building pad can share the grass tint).
2. Use the **published** native snow snapshot and coverage field, including
   path opacity, edge-ramp coverage, the actual I8 alpha-cutout threshold, and
   the filter footprint of the GX texture. A small block can skip its base
   triangles only if the entire projected base footprint is occluded by an
   opaque snow surface. Expand the test for the radial displacement, row
   chords, camera envelope, texture filtering, smoothing, rim and joined tracks.
   Keep the entire snow cap draw; never infer that hidden ground implies hidden
   snow. Do not remove the soil, lips, diagonal caps, ramps or snow-edge mesh.
3. Experiment with including shallow white dents that preserve opaque snow in
   the proof. Only extend to level upper terraces when the entire halo is on
   the same tier and the actual snow mesh covers it. Never assume that a grass
   tile at a given elevation receives snow; check the same eligibility used
   by the rendering path.
4. Store a compact per-region or per-ring-slot base index selection. Recompute
   only changed slots and their dependency halo when the published mask,
   coverage, path, terrain, material, season or view changes. Reuse fixed
   vertex buffers; prefer contiguous ranges or compact index lists over a new
   draw per cell. Do not allocate an additional full terrain mesh merely to
   avoid some base triangles. Compare against the existing streamed and
   regional archive paths separately.
5. Couple base omission to the successful native-mask publication. A newly
   opened hole must have its base restored before the opening can be drawn;
   a recovering hole may be omitted only after the actual displayed mask
   has closed, not when authoritative wear first reaches a shallow state.
   During initialization, retirement, failed uploads, stale/unknown masks,
   view changes without a validated guard, suppressed snow, or diagnostic
   modes, fall back to the full required base terrain. No culling state is
   saved in town data.

### Optional approximation (explicit opt-in only)

For a performance experiment, classify small regions using a conservative
sample grid of the cutout mask instead of proving coverage over every triangle
and filter footprint. A shallow-dent threshold and a wider safety halo can
make this cheaper than exact coverage, but **a sample-based test cannot prove
that all pixels are hidden**. Thin mask openings, smooth recovery, steep view
angles, or filtering at a snow/ground boundary could expose an incorrect void,
background or depth discontinuity. Keep this variant behind a development-only
switch until captured images prove an acceptable error budget. The default must
remain visually identical; any visible artifact rejects promotion to default.

## Validation and decision gate

- Compare conservative versus experimental captures with identical camera,
  aspect ratio, build, seed, season, lighting and mask revision. Include both
  tiers, cliff edges and diagonal corners, dry grass borders, ramps, shorelines,
  mixed-material pads, dirt and painted paths, each of the five wear stages,
  connected tracks, smoothing in both directions, snowfall recovery, moving
  viewers and incomplete native-mask publication. Repeat after season toggles,
  cache eviction/reload, save/resume and indoors/outdoors transitions.
- Include night lighting, lamps, cast/cloud shadows and ground-mip diagnostics.
  Verify unchanged geometry and depth/colour at all exposed ground openings and
  snow edges (including single pixels at mask/filter boundaries). Camera and
  cylinder scroll changes must never reveal an empty base region.
- Record per-pass base and snow triangles, draw/binding counts, index-list
  rebuilds, upload bytes, CPU preparation time, GPU frame time, and peak
  MEM1/ARAM occupancy. Test idle, continuous movement and repeated footprints;
  use the same Capture mode and matched Dolphin/physical GameCube scenarios.
  A reduction in submitted triangles alone is not proof of a performance win.
- Adopt only if it preserves the agreed visual result and improves the actual
  hardware frame budget without unacceptable memory, upload or frame-time
  spikes. If the exact test is too expensive or the approximation leaks pixels,
  retain the conservative path.

Relevant source: `shared/AnimalTown.Domain/SnowVisibility.cs`,
`game/AnimalTown.GameCube/TerrainRenderer.cs`, `GroundRingRenderer.cs`,
`SnowEdgeRenderer.cs`, `tools/native-shadow-union-gx.inc`, and
[existing snow-mask design and publication contract](../concepts/snow-indents/README.md).
