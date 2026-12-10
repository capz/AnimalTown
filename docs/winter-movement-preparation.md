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
