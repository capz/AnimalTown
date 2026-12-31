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
The native loader shares identical CMPR pixels between parts.
Run `bash tools/test-room-assets.sh` after cooking the assets and staging
the native SDK to check loading, peak allocation and cleanup.
