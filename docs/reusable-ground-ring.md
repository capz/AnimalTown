# Reusable cylinder ground prototype

> The automated Dolphin capture commands in this document apply to the [archived source revision](https://github.com/capz/AnimalTown/tree/1a8c0b7dc9682544f0aae204a77c8fa7323941ae).

The common flat grass floor can use one persistent indexed mesh instead of many
streamed section meshes. The existing cylinder transform still moves the entire
landscape. A 64-column × 44-row toroidal allocation covers the visible flat
surface and a guard margin, rather than drawing a complete 360-degree cylinder.
Each logical cell retains its vertex slot while it remains in that window.

Fractional movement changes only the shared transform. Crossing a logical tile
boundary reassigns the entering row or column: positions and world-aligned UVs
are written into the existing vertex allocation. The renderer compacts the
index list when membership or proven snow coverage changes.
A stationary warm window uploads nothing. A teleport, edited terrain, loaded town
or seasonal/material change refills the window. The per-cell geometry retains
the existing shared row chords; no vertex-wave simulation is introduced.

The prototype handles the grass material's zero-height cells. Other material
assignments, beaches, water, raised terrain, ramps, cliff corners and coastal
halves retain their original streamed geometry. Ineligible ring cells are
excluded from the draw list, with no duplicate visible surface. The cliff gallery draws
its own meshes over the same ground ring. Unsupported legacy floor metadata
falls back to the archive renderer.
Collision, terrain IDs, save data and authored interior cameras are unchanged.

The ring borrows the original grass material, neutral repeat texture, seasonal
tint and cloud-shadow effect. Logical UVs preserve both texture detail and cloud
alignment. No texture atlas or reduced-detail ground texture is generated. The
pinned Hypercube/DolphinDotNet NuGet packages remain the engine/runtime source.

## Why start with one material

The SDK's indexed mesh path requires uniform vertex colour. Combining every
floor tint into one mesh would switch to the direct staging path. Keeping the
common material in one mesh retains indexed submission while providing a useful
comparison. Ground texture/material changes are represented by membership in
the ring or the original material's streamed mesh.

DynamicMesh.SetVertices also rescans colours and flushes the native allocation
for every update. A single entering row uses one range update. Scattered column
changes, multiple entering rows and resets are coalesced into one upload, avoiding
one full native flush for every changed cell. This API limitation makes measured
boundary-crossing costs essential; fewer draw calls alone do not prove a gain.

## Bounds and comparison

The allocation holds 11,264 vertices and up to 16,896 indices (5,632 triangles).
The 36-byte native vertices and 2-byte indices use 439,296 bytes, saving 39 KiB
over the 48-row window. The managed vertex array shrinks by 24 KiB, the index
array by 3 KiB and the cell membership table by 256 bytes. No per-frame vertex
or index allocations are made after creation.

The window retains rows −36 through +7 relative to the floor of the focus Z.
The four removed rows were behind the player. A host sweep of the standard
outdoor camera, split review and on-location review at 4:3 and 16:9 found
guarded flat rows only at offsets −27 through +6. The sweep covered bare and
snow-covered ground, eye offsets from −0.5 to 4 m in 0.125 m steps and 17
fractional positions per tile. The cameras look parallel to the YZ plane, so
horizontal panning leaves their top and bottom clipping planes unchanged.
Raised ground and slopes remain in the section meshes.

The ring is automatic for supported outdoor floors. The former controller
shortcut and debug setting have been removed. Profiling adds `Ring /` to the shadow status when active. L+R+Z with the
C-stick centred retains its existing profiling toggle. Telemetry v5 word 23 adds
bit 14 for ring-active and bit 15 for a ring upload; lower fields are unchanged.
The decoder reports those flags separately.

Use copies of the same memory card and the same clean ISO for both runs:

```sh
python3 tools/iso-smoke.py ISO OUT_PATCHES --movement-profile --profile-seconds 8
python3 tools/iso-smoke.py ISO OUT_RING --movement-profile --profile-seconds 8 --ground-ring
python3 tools/read-frame-profile.py OUT_PATCHES/user/Dump/Frames/*.avi --check-movement
python3 tools/read-frame-profile.py OUT_RING/user/Dump/Frames/*.avi --check-movement
```

Run the emulator scenarios separately to avoid host contention. Compare terrain
preparation, terrain submission, GPU waits, frame intervals and draw counts,
including tile-boundary uploads. Keep the established renderer as the default
unless the complete movement results justify changing it. Review-PR measurements
identify the exact build and runtime path; physical hardware testing must be
reported separately.

## Rebase onto the streamed renderer

The prototype now excludes eligible flat cells while each `TerrainSection` row
is built. Changing ring mode invalidates the stream, and the existing landscape
loading gate waits for visible replacement sections before drawing. Water,
soil/lips, other ground materials and the cliff gallery keep the current draw
order. Both ring and section ground draws use the shared merged-shadow receiver
scope. Main's loading budget, menus and explicit-save behavior remain in place.

The measurements in the original PR were taken before this integration. Repeat
the comparison on a rebased build before drawing performance conclusions about
the current streamed renderer.
