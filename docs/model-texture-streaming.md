# Coarse-first model textures

Runtime villager and building `-tex128` packages contain the smallest authored
mip only: 64px for 128px villager maps, 32px for 64px cottage maps, and 16px for
32px shop/koban maps. Rectangular maps retain their aspect ratio. One-level tiny
maps stay unchanged. Full geometry, skin, animation and material bytes are kept
once; changing texture detail never reloads a model or creates replacement actors.

The cooker writes only each missing base level to an optional AMIP companion,
bound by hashes to its exact coarse owner. Refinement never rereads coarse
pixels. Mesh LODs share their species' identical companions. A reserved DNMD
header marker/mask identifies progressive maps. Eight per-texture density
thresholds and a conservative fallback occupy the remaining reserved bytes.
Density is cooked from transformed bind geometry and UVs, including the 1.8m
villager scale. Rendering reuses its existing visibility/projection results;
there are no runtime geometry scans or additional visibility passes. A 25%
prefetch margin and hysteresis protect the mip transition as models move/animate.

The first actual draw always uses the coarse image. Only materials that have
been drawn can request detail. Invisible/occluded models have zero demand;
distant models remain coarse. Higher detail is optional and never participates
in loading screens, doorway readiness or simulation readiness. Shared model
demand uses the closest visible instance. Rooms refine only their drawn parts.

One cancellable read can be in flight. Its file length must exactly match the
admitted size before allocating a single result buffer. Reads use the SDK's
shared background executor and check cancellation every 4 KiB, without per-chunk
task/delegate allocation. Publication handles
one texture (at most 65,568 source bytes) between frames. The existing physical
memory controller reserves both the input and GPU allocation plus a 16 KiB guard.
Required terrain/model/building work prevents/cancels optional reads. Obsolete
results drain without native adoption; allocation failures back off, and an
immutable missing/corrupt companion remains coarse until its model is replaced.

Fine images assemble their original mip chain directly in the shared native
texture cache from the missing base and resident coarse mip. They keep the
original sampler. Canonical texture descriptors/packages never change.
Both ordinary disposal and sliced ARAM offload retire detail leases; every ARAM
restore therefore begins coarse again, without restoring higher-resolution bytes.
Building accounting includes detail and retains the 768 KiB component ceiling.

For a two-level RGBA8 chain, coarse pixel I/O/storage is 20% of the original
chain. At close range the independent full chain is also resident; its retained
coarse fallback adds at most 16 KiB per 128px map. Pageable models still retain
less texture storage overall because their canonical package is coarse. These
figures describe pixel payloads, excluding geometry, allocation headers and the
small fixed demand/native control tables. Host/emulator checks do not qualify
physical GameCube storage or frame times.

Incremental cooking reconstructs full inputs before geometry LOD preparation,
then splits runtime packages again before memory-plan/asset audits. Exact
round-trip and native reload tests bind each companion to its coarse owner.
Both disc and standalone payload whitelists include only the referenced pages.
