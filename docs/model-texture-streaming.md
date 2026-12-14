# Villager texture streaming

## Packaged assets

The model cook keeps the full import under the compatibility name and uses
it to regenerate both geometry variants on incremental builds. Gameplay
opens the `-tex128.dndmodel` variant. Its atlas contains a single 32×32
GX RGBA8 image (4 KiB) sampled from the 64×64 level with the alpha-weighted
2×2 filter. The 64×64 and 128×128 levels ship separately as
`<appearance>-tex64-mip0.bin` (16 KiB) and
`<appearance>-tex128-mip0.bin` (64 KiB). Both mesh LODs share these files.
The reserved DNMD header carries the ATM3 marker and both page hashes.
The texture and Depot audits compare all three levels with the import.

## Runtime

* The player's compacted model reserves space for the transient geometry
  copy. Other species read into their retained package directly. Once
  scenery is ready, a visible NPC can start with one peak reservation.
  Ordinary outdoor play can begin while NPC packages finish. Rooms,
  transitions and inspectors keep their foreground readiness checks.
* Every mesh uses the resident 32 px image through the instance's first
  presented frame, even when a second actor shares an upgraded model.
  A newly loaded or restored model waits for that presentation before
  requesting any fine pages. Projected villager height
  determines demand. At 36 and 68 screen pixels the renderer requests 64
  and 128 px respectively. On the way back it drops below each tier at
  60 and 30 pixels. Shared species follow their largest visible instance.
* One cancellable reader loads each requested page in order. Publication
  between frames combines that page with the already resident mip chain.
  GX filters within the chain. Optional reads yield to essential assets.
  Missing, stale or damaged pages leave the last valid image drawable.
* Once a villager is distant, the renderer frees the high chain and keeps
  an acquired middle chain warm. Memory demand temporarily forces even
  nearby villagers to 32 px and releases 128 px. If a fresh memory sample
  still cannot cover essential work or safety headroom, 64 px can also
  be reclaimed. Normal projected demand and the debug limit resume when
  pressure clears. Hidden actors and ARAM demotion release optional pages.
  An ARAM restore starts with the 32 px level again.
* In Debug / testing, **Villager mip limit** cycles through 32, 64 and
  128 px with Left, Right or A. The session default is 128 px.
  **Villager LOD tint** defaults to off. Press A to tint the bound texture
  magenta after lighting (32 px strong, 64 px light, 128 px unchanged).
  This shows actual resident detail while a finer page is pending.
* After 1.5 seconds of denied memory requests, the loading screen shows
  the stage, requested KiB and spendable KiB after reservations and safety
  headroom. The low-memory watermark alone does not display a warning.

## Verification

Run the selected checks with `tools/test-changes.ps1`. The console build
with `-RunNativeTests` also exercises the patched loader against all shipped
villager packages. It checks coarse-first display, hash and budget failures,
warm reuse, shared cache references, ARAM cancellation and cleanup. Use
the texture streaming card fixture in Dolphin to approach and retreat from
the bunny. The emulator log records mip requests, publication and retirement.
