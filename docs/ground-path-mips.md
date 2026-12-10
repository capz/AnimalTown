# Ground and path runtime mip packages

Ground's 256px source and 64px loading preview, and the 64px painted path,
are cooked to exactly the base and half-size levels already uploaded by
`TextureCache.LoadFloor`. Filenames, formats, filters, seasonal tints and
shared-resource ownership are unchanged. The ground preview is still derived
from the original full-chain authored LOD2 and LOD3 before either output is
trimmed. Runtime texture loading and its failure/cancellation fallback remain
unchanged.

Exact cooked packages take `FloorTexture.Prepare`'s return-source path, avoiding
the discarded tail and its two trimming arrays. For the current CMPR art this
removes 84,704 byte-array payload bytes per full-ground load, and 5,344 bytes
per preview/path load. These are managed allocation-volume reductions,
excluding array headers; they are not claims of measured physical RAM savings.
Native resident texture bytes and the existing preview/full overlap are equal
to the previous implementation. No additional read passes or texture files are
introduced.

Cooking checks compare both CMPR and RGB565 outputs against the previous
runtime uploads, verify exact preview filtering and confirm no trimming
allocations on repeated default preparation. The release texture audit rejects
stale target files that would still require trimming. Model mip splitting is
excluded from the game pending the separate memory/frame-time qualification.
