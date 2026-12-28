# Model texture residency

## Where the bytes live

GameCube GX samples native tiled images. Its 1 MiB of texture memory is
normally a cache. Geometry, skinning, animation state and display lists still
need CPU-addressable storage. Freeing the only MEM1 image after an ordinary
GX bind would leave an invalid pointer on the next cache miss.

AnimalTown cooks model color textures to GX CMPR before packaging. The
loader reads the compressed blocks directly and binds the declared format
on both material stages. No full-size RGBA8 copy is decoded at runtime.
The sampler word keeps its low filter bit. Values 0 and 1 still denote
RGBA8, and 0x0e00 and 0x0e01 select CMPR. Every mip has independent 8×8 tile
padding, including a 4×4 tail. Unknown formats and inconsistent byte counts
are rejected.

The SDK implementation is tracked in [DolphinDotNet #215](https://github.com/capz/DolphinDotNet/pull/215).
Until the game moves beyond the pinned preview.433.1 package, the game
build uses a local copy of the offline encoder, two GX headers, and a
checked backport in `tools/sdk_cmpr.py`. The latter touches only the staged
host and console runtimes. Remove those copies and the hooks together when
upgrading to an SDK with native support.

## Cooking and display quality

* Preserve source exports. Normalize lighting before removing unreferenced
  maps from authored levels. Remap both material references. Preserve the
  authored eyes, tints, poses, filters and UVs.
* For each block, score candidate endpoint pairs using the actual GX
  interpolation weights. Weight saturated pixels so that black padding and
  white highlights do not wash out the character's colors.
* Keep fractional alpha in RGBA8. An atlas that will acquire another filtered
  level also retains RGBA8 for binary cutouts to preserve partial coverage.
  Fonts, translucent icons, picker panels, calibrated splash screens, tiny
  tint tiles and data maps keep their specialized formats. The outdoor
  ground, cliff soil and dirt paths already use CMPR.
* New video settings select 64px ground. Existing saves preserve the
  stored choice, including the implicit 32px setting in older records.

## Streaming and pressure

| Generated villager level | Additional source bytes | Complete GX chain in bytes |
| --- | ---: | ---: |
| 32px | 512 | 512 |
| 64px | 2,048 | 2,560 |
| 128px | 8,192 | 10,752 |

The resident base stays valid for each instance's first presented frame.
Only a visible instance can request an upgrade. Distance hysteresis and
projected height bound the outdoor demand. The player and conversation
partner can request the highest level. An upgraded chain is shared by
instances and replaces the previous optional chain after publication.
The permanent base remains available independently for immediate fallback.

The loader admits one read at a time after a 64 KiB scenery guard. Pending
scene work, the backpack atlas, room changes and memory pressure can reclaim
detail. Three consecutive intervals above 45 ms defer optional reads for
250 ms. The existing 4 MiB model cache handles cold geometry. A separate
80 KiB ARAM allocation keeps eight pages of each optional size, evicting
the least recently used page of that size. The allocation respects audio,
the full geometry budget and a 512 KiB reserve. A failed transfer or bad
payload hash drops the optional cache and retries from the original file.

The [TMEM experiment](tmem-benchmark.md) can explicitly pin a few immutable
images after saving a recoverable ARAM copy. Ordinary builds continue to
use the full hardware cache by default. **Texture preload** in either debug
menu saves an experimental reservation for the next game launch.

## Validation

Compare a representative town using the same card copies, in-game
date, resolution and route as the baseline. Use the same qualification
window for each scene. Inspect draw output and compare minimum free MEM1,
model allocations and ARAM separately. Recheck a room transition in both
directions. The figures below describe local development builds and can
vary with load order, allocator state and the set of visible actors.

### Development comparison with 0.231.0

All 194 input model and page files matched the released disc byte for
byte. Counting only embedded pixel payloads and external pages, the old
178 texture records and pages occupied 9,875,968 bytes. The new 166
CMPR records and pages occupy 1,079,680 bytes, a reduction of 89.1%.
This includes compatibility and alternate LOD packages, many of which
are never simultaneously resident.

The 64-bit native host fixture loaded one instance at the finest authored
level. Retained native allocation sizes include model data and textures.

| Model | Baseline bytes | CMPR bytes | Saved KiB |
| --- | ---: | ---: | ---: |
| Hearth | 676,552 | 348,872 | 320 |
| Raccoon | 1,149,416 | 826,728 | 315 |
| Axolotl | 1,922,344 | 693,416 | 1,200 |

Dolphin comparisons used the release disc and a compact development disc
with matching non-model assets. The development build used a local compiler
that batches virtual method discovery. The repository and CI keep the
pinned compiler. These measurements use the default 0 KiB TMEM profile.
Simulation time, moving actors and asynchronously loaded resources can vary
between runs. The comparison measures memory headroom. It cannot establish
a GPU speedup or the safety of a nonzero preload budget.

| Scene | Minimum free MEM1 in 0.231.0 | Minimum free MEM1 in development | Change |
| --- | ---: | ---: | ---: |
| Busy summer town | 501,416 B | 372,520 B | −128,896 B |
| Open backpack there | 410,792 B | 295,336 B | −115,456 B |
| River | 798,536 B | 759,432 B | −39,104 B |
| Furnished house | 1,651,112 B | 1,634,664 B | −16,448 B |
| Snowy town | 333,576 B | 340,104 B | +6,528 B |
| Shop exterior | 860,104 B | 869,512 B | +9,408 B |
| Enter the shop | 469,096 B | 468,776 B | −320 B |
| Near Hearth | 1,066,632 B | 1,116,616 B | +49,984 B |
| Leave the shop | 460,200 B | 452,104 B | −8,096 B |
| Decorating | 1,519,528 B | 1,521,896 B | +2,368 B |
| Villager conversation | 1,718,792 B | 1,748,584 B | +29,792 B |

Free memory depends on how much code, scenery and higher detail the
game keeps at the same time. For example, at the shop counter the model
allocator used 723,360 bytes on the baseline, 636,352 bytes after compression
at the old 64px limit, and 644,544 bytes with the new 128px limit. The
higher limit spent 8 KiB on additional model detail. Some transitions still
have slightly less total headroom. The furnished room retained 18,576
more bytes of draw resources while the model allocator used 31,232 fewer.

In the longer summer run the development build admitted four species
including the cat. The release had three. Before opening the backpack
the development build held a 128px fox and a 64px cat upgrade. Both were
released under pressure. The backpack was the tightest observed scene
with 33,192 bytes above the 256 KiB safety reserve. A shorter run before
the additional model was admitted had 427,208 free bytes with the same
menu open. Repeat the longer route on hardware before spending more MEM1.
