# Cliff-batch visibility: implementation and evidence

Owner-approved design: [cliff-batch-visibility-design.md](cliff-batch-visibility-design.md).
The active neutral/classic floor pack uses the streamed 8x4m sections and shared ground ring.
Older, non-classic floor archives retain their existing cliff submissions: archive soil and
cap/lip material parts are native 8x8m regional payloads, with no atomically published
per-part metadata spanning both source sections. Do not infer metadata from a stale
staging section or change region admission/DMA just to avoid a draw.

## Implemented scope

* Bake an AABB and normalized clockwise-facing plane interval from actual bent mesh
  triangles. Transform the camera into the baked frame; test the world enclosing box
  against the actual camera frustum/eye height, then reject only a wholly back-facing
  batch. Mixed direction, degenerate/unknown plane, near/grazing or ambiguous results
  retain geometry. No directional mesh duplication or frame-time triangle scans.
* Soil submits as before whenever not rejected. Pure wall-lip material slots reuse
  their original mesh. Caps remain independent; mixed cap/lip slots may split only
  when source order and native shadow-anchor sampling are provably preserved. The
  split is conservatively limited to safe staging; otherwise draw the original batch.
* Existing page bounds, horizon, cache admissions, shadow casters, collision, saves,
  native archive layout and snow-path handling are unchanged by the cliff tests.
  Preview/debug/alternate camera modes do not reject cliff geometry.
* The experimental **Debug / testing → Cliff culling** setting is available in
  the normal build and defaults to Off. It writes the existing memory-card dev
  configuration (older records decode as Off); if saving fails or is disabled the
  change applies to the session only. Changing the effective mode invalidates
  and rebuilds the streamed terrain before drawing it again, including restoring
  the original unsplit batches when switched Off. Archived terrain does not use
  the candidate. Use the same executable and assets for matched On/Off comparisons,
  allowing terrain streaming to settle after each switch. Do not enable the
  additional cliff culls and lip separation by default until actual Dolphin image
  validation satisfies the owner-approved regression gate. The conservative snow
  and ground-ring changes do not depend on this switch.
* Ground-ring and snow work is described separately in the snow follow-up design.
  The opacity proof requires current published receiver coverage; all openings,
  level transitions, mixed materials, world edges and uncertain coverage keep the base.

## Automated tests and measurement

`dotnet run --project tools/AnimalTown.Tools -c Release -- terrain-check "$PWD"`
invokes the deterministic geometry oracle and the existing terrain checks. The oracle
compares each rejected batch with independent per-triangle CW winding and polygon
clipping using the actual cylinder transform, including all orientations, tiers,
ramps, river joins, near/far/edge cases, mixed directions, aspect ratios, invalid data,
recycled metadata and seeded camera sweeps. CI selects the terrain tool when these
sources change. The terrain suite also checks the debug configuration's default,
round-trip and legacy compatibility and rejects malformed records. The external
Validation payload tests strict snow coverage and its
invalidation rather than the previous no-material-proof API assumption.

The native ground-ring C host fixture passed locally. The .NET and Dolphin executables
are not installed in the editing environment; the managed oracle and full GameCube
build must be run by CI. There are no Dolphin image captures or physical GameCube
measurements from this environment.

The oracle additionally reports synthetic submission counts for fixed pre-admitted
cliff pages and an identical camera route. The hypothetical eight-direction grouping
is an analytical counterfactual, **not shipped code**. On a separate Python translation
of the geometry math, the mixed fixture estimated 38,592 submitted wall/lip triangles
and 804 draws for intact batches versus 20,706 triangles and 3,451 draws for grouped
batches (46.3% fewer triangles, 2,647 extra draws). A uniform-direction fixture
estimated the same 12,960 triangles and 270 draws for either strategy. These are
synthetic estimates, not measured console or emulator results; they exclude material
and cap costs, parent selection, allocation, upload and GPU/CPU timing. Confirm the
managed harness's actual counts in CI. A large draw increase in this extreme model
and lack of matched captured evidence mean directional splitting is **not retained**.
The 20% matched cliff-heavy capture threshold and hardware gate remain requirements
for reconsidering any extra directional draws.

## Real-capture follow-up

Use the existing FrameProfile Counters mode for separate soil/lip candidate, rejected
bounds and rejected facing counts; `split_extra` is the number of submitted lip meshes
with a cap counterpart. The console logs `ANIMALTOWN CLIFF CULL soil <candidate batches
logical triangles bounds batches logical triangles facing batches logical triangles> lip <same fields>
split_extra <count>` every 120 rendered outdoor frames in Counters mode only.
Capture mode continues to report actual GX draw/triangle counts; sparse diagnostics do
not contaminate timed captures. Use the same town, save, season, camera path, aspect,
source, sky/time and texture settings for baseline and candidate. Toggle Cliff culling
Off for baseline and On for the candidate in Debug / testing. Inspect lower/upper
terraces, all wall orientations, rivers, ramps, near screen edges, winter openings,
continuous travel and debug previews. Compare Dolphin screenshots and geometry; on
a real GameCube separately compare submission time, frame p50/p95/max, peak/resident
MEM1 and ARAM, texture binds, draws, uploads and repair/build spikes. There is no
measured hardware speedup or allocation delta asserted here.
