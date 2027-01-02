# Structure assets

The building definitions in `assets/definitions/buildings` select exterior and
door models under `assets/models/buildings` and room parts under
`assets/models/interiors`. Each door has one source. The build imports textured
parts and vertex-color alternatives. The closed composites are comparison
fixtures. Only the live parts enter the disc and Depot payloads.

The `-tex128` suffix is the runtime selection key. The cooker limits door and
floor textures to 64 pixels per edge and uses 32 for the smaller palettes.
The texture audit reads the embedded dimensions to enforce that limit.

The four shop banks and shared 64×64 RGB565 palette are offline inputs.
`RoomModels` writes four DNDM parts per shop to keep camera wall culling.
The nine furniture and sixteen shop parts use DNDM v3. Each mesh stores
16-byte vertices and 16-bit indices. The cooker preserves the original
millimetre coordinates, UVs and baked colors. The runtime reads the package
directly into native memory with a 128 KiB per-model limit. The static loader
uses `out/room-assets.txt` to identify eligible packages, retains only geometry
and shares the CMPR atlas between parts. Disabling the static loader keeps
the compact package resident with the standard SDK reader.

Every runtime model uses DNDM v3. Buildings use 24-byte vertices. Skinned
villagers use 32-byte vertices with packed joint indices and weights. V3 also
supports full-precision 80-byte vertices when a mesh needs them, for example
to preserve tiled UVs. Meshes with up to 65,536 vertices use 16-bit indices.
Rebuild cooked assets before using `-SkipAssets` on an older checkout.
Readers reject packages from earlier versions.

AnimalTown and EyeStudy use DolphinDotNet.Assets 0.6.0 to cook models and
the matching SDK to read and draw them. Run `dotnet tool restore` for direct
access to `dotnet tool run dnd-assets`. The console build restores the
tool automatically. Run `pwsh tools/restore-validation.ps1` to install the
matching host probes in `tests/`.

The game compiles the loader and UV diagnostics for size on PowerPC and keeps
the normal compiler settings for animation and drawing. The diagnostics use
the SDK's standalone topology helper, so the console bundle can omit the
source-format importers.

Run `bash tools/test-room-assets.sh` after cooking the assets and staging
the native SDK to check direct file reads, model budgets and cleanup. After
patching a console bundle, run
`bash tools/test-mem1.sh --staged out/native --buildings` to measure both
loaders with simultaneous room parts and verify shared texture lifetimes.
