# Cliff generation

![Four actual generated maps, showing ground and both cliff tiers](images/nh-cliff-generation.png)

## Why the old cliffs repeated

Generator version 5 called `TerrainElevation.Generate` after placing water and
service buildings. It searched acre-relative slots and stamped at most three
identical **12×12 m** platforms, clipped the same four **2×2 m** corners, and
added one south-side, north-facing ramp. Neither the dimensions nor the outline
depended on the seed. The seed mostly selected the starting slot. The **2×2 m**
section is the reusable mesh/collision unit, not a limit on platform size.

## New Horizons research

The public [NHSE terrain layer](https://github.com/kwsch/NHSE/blob/cb0745415945776f73375bf0a434a8babf059307/NHSE.Core/Structures/Map/Layers/LayerTerrain.cs)
describes a 7×6 acre grid with 16×16 terrain tiles per acre, plus a surrounding
deep-sea border. Base acres define fixed sea/beach appearances; interior terrain
has a separate tile layer. Each
[terrain tile](https://github.com/kwsch/NHSE/blob/cb0745415945776f73375bf0a434a8babf059307/NHSE.Core/Structures/Map/Terrain/TerrainTile.cs)
stores elevation, model, variation and rotation independently of its road overlay.
The [terrain model list](https://github.com/kwsch/NHSE/blob/cb0745415945776f73375bf0a434a8babf059307/NHSE.Core/Structures/Map/Terrain/TerrainUnitModel.cs)
contains many cliff and waterfall configurations. These structures support
continuous, shaped outlines and stacked levels across acre boundaries.

These are references for the saved terrain representation, **not evidence of
Nintendo's complete initial-island generation algorithm**. This implementation
does not claim to reproduce its random distribution, acre selection, templates,
rounded mesh silhouettes or waterfall placement. No Nintendo data or assets are
copied. The existing river/pond/coast generator remains the first stage.

## AnimalTown implementation

Generator version 6 grows connected patches on the existing two-metre section
grid, without restricting them to acre slots. Seeded growth of overlapping
section patches varies their area and outline. Enclosed lower-ground holes are
filled only when the enclosed cells are eligible. Convex outline corners select
the existing diagonal cliff pieces; other sections share block geometry.

Each accepted platform gets a natural ramp selected from clear edges in any of
the four directions. An eroded interior can grow another connected tier, leaving
a lower ledge and receiving its own ramp. Levels are **0, 2 and 4 m**. The town's
existing services, starter plot, rivers, ponds and shoreline keep a clearance;
trees avoid ramp approaches and height discontinuities. Growth, candidates and
scratch arrays have fixed town-sized bounds. A candidate without safe access is
discarded.

Elevation bytes retain legacy shapes 0–9; 10–19 use those shapes on a 2 m base.
Both save codecs retain the complete field. Existing saves load their original
terrain, including edits, rather than regenerating from the seed. Floor strip
keys, cliff material bindings, collision, scenery/cliff shadows, snow, paths and
section visibility bounds all distinguish the second tier. Shared soil/ground
textures and the existing cliff meshes are reused. There is no terraforming UI
or incline-kit mechanic.

Visibility covers the full four-metre camera range. Speculative residency can
use 160 handles from the same 256-handle pool and fixed native byte cache; the
eight-step per-frame transfer limit is unchanged. The asynchronous residency
checks cover 3,600 running/reversal frames with 2/8/16 polls per transfer.

The generation checks sweep normal, negative and extreme seeds, verify every
playable cell is reachable with tree collision, check varying cliff areas and
acre crossings, and round-trip generated elevation through saves. Terrain checks
cover corner collision and section bounds at both raised levels.
