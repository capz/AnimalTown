# NuGet rendering services

AnimalTown uses published engine and SDK packages. It consumes
`Capz.Hypercube.GameCube` and `Capz.Hypercube.Core` **0.1.0-preview.69.1**, paired
with `DolphinDotNet.Sdk`, GameCube/Core and the Assets tool
**0.6.0**. `global.json` pins the SDK. Exact PackageReference versions,
committed package locks and the local tool manifest pin the runtime/tool graph.
NuGet.Config uses NuGet.org only. Package licenses are GPL-2.0-only.

The published engine packages come from `571d512833688e23fe39d80272804aae90fb9b36`
and require the exact SDK runtime from `b4fc187b431cbe56cfc662d2fe9c93e6ab59fb27`.
The SDK's dedicated asynchronous DNMD worker lets AnimalTown's cooked-model
loading discard unused source-format importers from the executable while
preserving cancellation, loading budgets and memory guards.

The game prepares GX commands only after the required mesh is resident.
Each visible tree kind can reuse a single display list across poses and
seasonal vertex uploads. The shared box mesh also supports groups of ten
boxes with independent transforms and a common tint. Its two lists
take 1,184 bytes. Both paths charge command storage and allocator overhead
against the optional visual budget, preserving the 800 KiB reserve. A refused
allocation leaves ordinary drawing available. Shadow projection and diagnostic
geometry collection still process each object separately.

`tools/resolve-packages.ps1` resolves the installed SDK through MSBuild and copies
native test support into `out/`. The packaged compiler generates a private
native bundle. `patch-native.ps1` applies the game's RTC, card, font-page and
debug bridges there and sets the managed heap to 5,248 KiB. The NuGet cache stays
unchanged. Offline imaging uses the Imaging assembly in the pinned Assets
package via PackageDownload. BUILD.txt records package versions, source commits
and the game package-lock SHA256. Native object cache identity includes the
SDK package content hash. Packaged
source timestamps alone cannot invalidate objects after an SDK ABI change.

## Rendering services and their owners

| Engine/SDK capability | AnimalTown use |
| --- | --- |
| FrameRenderer / IFrameScene | Replays prepared world/HUD drawing for full-resolution GX AA; simulation and resource preparation remain once per frame |
| Game cloud shadows | AnimalTown’s `CloudShadows` passes the drift and mask to `NativeShadows` for the shared coverage maps |
| ScrollingTextureLayer | Two independent water UV layers; opaque surface, depth tint and foam retained |
| Game terrain cache | `TerrainMeshCache.Commit` recycles native mesh capacity via `NativeFrame.Recycle` or replaces the old mesh after successful allocation |
| DynamicMeshBuffer / BufferGrowth | Bounded water, foam and soil/ground cliff uploads; explicit content revisions |
| SDK indexed vertex colours | Eligible unlit identity-tint meshes, including depth-tinted opaque water, avoid CPU triangle expansion |
| MeshBatch | Groups opaque box colors within the existing pass boundaries; fixed capacity 128 |
| SharedGraphicsResources / ResourceLease | Sole owner of resident application texture pages; cache retains identity and LRU policy |
| CameraFrustum | Shared sphere culling with the existing .025 m guard band |
| Counter-free rendering | The game uses Hypercube’s counter-free draw overloads. The SDK statistics overlay is independent of the engine’s frame counters. |
| Model.LoadAsync | One model task in flight; loading UI between frames, instance publication outside passes |
| Runtime scheduling / frame-clear controls | Productive waits and frame-clear reuse always enabled; existing 30 Hz simulation retained |

Box positions and rotations are already projected into a common world space.
The parent worldRoot is an identity; MeshBatch receives those world TRS values
without parenting them again. Indexed immutable trees and SDK model queues stay
in use. Transparent foam and painter-ordered UI remain outside opaque grouping.

Terrain geometry uses bounded streamed sections and shared cylinder motion. The [package performance upgrade](package-performance-upgrade.md) adds exact indexed floor storage while retaining section build budgets. Camera movement changes a transform and visibility; terrain/material revisions change mesh content. Animated UVs never dirty vertices. Inactive floor/cliff material slots release their CPU
and native capacity. Water/soil buffers retain bounded capacity. GeometryStaging
preserves the vertices already written in the current rebuild because
`DynamicMeshBuffer.Reserve` copies only the previous committed `Count`.
The peak budget must cover both buffers during replacement.

Texture cache keys still include build, disc URI, processing/addressing policy,
resolution and source fingerprint. An entry holds registry leases until eviction;
application references prevent eviction. Loading/eviction occurs between frames,
after synchronous EndFrame has completed GPU work. Cloud and water own their
private effects/textures separately, so resources never have two owners. The
application cache is 256 source entries / 4 MiB; default textures are 256 pixels,
with 128/256 world/model choices and lossless 128-pixel UI/IPL pages.

Frame state caches player elevation and the camera/horizon constants. Wallet,
debt, creation rows and keyboard glyphs rebuild only when their values change.
The const build-title concatenation already folds at compile time. Existing
wrapped dialogue, batched fonts and map caching remain in use.

## Runtime scheduling

Productive waits and completed frame-clear reuse are always enabled. Their
retired debug rows and old saved bits cannot disable them. The remaining
**Frame pacing** option and L+R+B shortcut switch between Yield and Uncapped;
the simulation stays at 30 Hz.

`build-game.ps1 -RuntimeProfile N` retains the legacy one-byte runtime.cfg
format (0..7), but only bit 0 selects pacing. At load and after any runtime
change, bits 1 and 2 are forced on, giving effective mode 6 or 7. Runtime mode
occupies scenario bits 6..8 in the existing v4 telemetry word, and each change
logs `ANIMALTOWN RUNTIME N`. Scheduler timers, completion checks, native reads
and poll stride retain the package defaults.

The seven model loads no longer block construction. Loading shows per-model
progress, keeps one request in flight and creates instances only after task
completion between frames. Failure displays an error and preserves the save;
startup never regenerates an existing town. Town state and save formats are
unchanged by package adoption.

Spatial buckets remain conditional: the existing nearest-32 tree selection is
bounded and previously about 0.6 ms, so adding invalidation/index complexity lacks
performance evidence. Full-town WorldStreamer adoption also needs an adapter
beyond its fixed 24-cell fixture and mip-aware texture support. Neither is
required to use the shared rendering services; compare measured scenes first.

## Verifying a package update

Run `tools/restore-validation.ps1` to install the test projects from
`validation.lock.json`. Run `tools/resolve-packages.ps1` to check the locked
game graph and the exact SDK version required by Hypercube. Then run
`dotnet run -c Release --project tests/AnimalTown.RenderingChecks` to check
the rendering services, including growth during a geometry rebuild.

The original full-ISO Dolphin run displayed loading progress, reached the
title and verified river, closed-bank corners, bridge, beach, coast and
estuary views. Its river check found 51,212 water pixels and 48,412 animated
pixels. Repeat the scene checks for each new build before drawing conclusions
about its rendering.
Physical GameCube validation remains outstanding.
