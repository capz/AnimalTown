# Authored villager models

Hearth uses the four supplied `duck-shopkeeper/villager_duck_shopkeeper_LOD*.dndmodel`
files. Their ATEY profile is independent of the horse and has no TNT1 suffix.
See [villager assets](../../../../docs/villager-assets.md) for staging and runtime details.

## Raccoon and axolotl

Each directory contains the supplied `LOD0.dndmodel`, `LOD1.dndmodel`, and
`LOD2.dndmodel` exports without modifications. These replace the active raccoon
and axolotl GLB imports; the older GLBs remain reference sources only.

Run `authored-models` through `AnimalTown.Tools` to stage the runtime packages.
The cooker applies the existing clockwise face-winding rule and a uniform 2×
scene-root scale to retain the villagers' established world size. It binds
the body color map as a lit surface and preserves the exported UVs, texture
pixels, animation data and ATEY/TNT1 metadata.
`authored-model-check` checks the real exports and their staged counterparts.

These LODs have the same topology. They use separately authored UV layouts and
texture payloads, so a detail change swaps the complete model package. They do
not use the generated villagers' shared texture-page streaming path.

TNT1 records describe optional tint palettes. Original is the default; the
records do not encode a selected tint. Preserve the palettes when replacing
exports without applying an arbitrary alternative color during import.

`VillagerAuthoredModels` defines the source paths and runtime names. The
`-tex128` suffix in those compatibility names is not a texture-size promise:
axolotl LOD0 contains two 256px maps. Build, ISO and Depot validation all use the
authored catalog to check the actual package contents.
