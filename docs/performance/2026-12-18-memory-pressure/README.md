# Where AnimalTown runs short of memory

**Dolphin survey, 18 December 2026** · [Tested game source](https://github.com/capz/AnimalTown/commit/b23885b1622e2b48899445d62466da21d0a4286d) · [Activity measurements](activity.csv) · [Postcard trials](postcards.csv)

**First, make the first backpack load work with a fragmented heap. Then fix postcard retries.** The backpack stopped the game in three separate runs. Failed postcard departures left textures allocated in an isolated driver test. Both have focused fixes that preserve the existing art. All proposed savings below are estimates. This report changes no game behavior.

![Timeline of free MEM1 and largest ordinary managed block across four runs](timeline.png)

## What ran out

The game has 24 MiB of main memory (MEM1). The managed heap owns 6 MiB of that, including a protected 1,664 KiB area for large save allocations. A new managed array needs a **single** sufficiently large eligible block. Free space in other parts of MEM1, auxiliary memory (ARAM), and the save reserve cannot satisfy that request. The [allocator](../../../tools/native-managed-allocator.inc) can collect unused objects, but live objects can still separate free blocks.

| Run | Game time | Lowest free MEM1 | Time below 256 KiB | Largest ordinary block at its low¹ | Collections | Longest frame |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Winter town | 260.15 s | 232.8 KiB | 12.43 s | 7.9 KiB | 4 | 667.3 ms |
| Shop and homes | 532.28 s | 981.5 KiB | 0 s | 1,429.0 KiB | 29 | 650.7 ms |
| Full mailboxes | 244.54 s | 162.0 KiB | 206.49 s | 5.7 KiB | 49 | 617.3 ms |
| Water previews, up to last sample | 31.75 s | 577.6 KiB | 0 s | 74.2 KiB | 0 | 166.8 ms |

¹ The smallest value recorded for the largest ordinary managed block across paired samples. Each column can reach its extreme at a different time. The water run ends before the allocating frame. The subsequent failure and its collection are outside this table.

Free MEM1 stayed below the [1.5 MiB pressure threshold](../../visual-resource-policy.md) throughout these captures. No run sustained the 2.5 MiB recovery level for three seconds. ARAM still had at least 12.7 MiB contiguous. The largest observed gap between total free ARAM and its largest block was 284 KiB. No native allocation failure was observed. The failed request was managed.

### 1. First backpack after five water previews

Start outside the store in July with empty pockets. With debug controls enabled, cycle through water scenes 1–5 using L+R+Left, waiting for each to draw. At the river mouth, press B, wait for the storefront to render, open the town map with Y, close with B and open the backpack with X. Verify the actual rendered view at each step. The game can change its screen identifier while a loading panel is still visible.

| Control | Last measured free MEM1 before X | Largest free-list block at failure | Outcome |
| --- | ---: | ---: | --- |
| First capture | 1,082,216 bytes | 61,032 bytes | 65,560-byte request failed |
| Independent repeat | 1,082,216 bytes | 63,136 bytes | Same failure |
| Recording disabled | Unmeasured | 60,920 bytes | Same failure |
| Open and close backpack once before the previews | 1,082,216 bytes | No failure | Both later openings succeeded |
| Earlier disc, 0.187.0+ab9d72e689e7 | Unmeasured | Unmeasured | Stalled loading buildings with 203 KiB available for 272 KiB needed |

The first allocator error reported 3,497,504 free bytes including protected space and the unused tail. Collection had already run. The [first grid visit](../../../game/AnimalTown.GameCube/PocketIcons.cs) fills a 256 KiB ARAM cache even for empty pockets. [ItemIconSheet](../../../shared/AnimalTown.Domain/ItemIconSheet.cs) requests an eight-tile band of 65,536 bytes plus 24 bytes of array overhead. Preloading added exactly 262,144 ARAM bytes and let X succeed with only 44,080 bytes in the largest ordinary block just before X.

This makes icon staging the leading suspect. Preloading also changes heap layout and the log has no allocation stack. The earlier disc stalled before the comparison point, so these runs cannot attribute a regression to [PR #266](https://github.com/capz/AnimalTown/pull/266). The reproduction uses debug water previews. Its frequency in normal play is unknown.

### 2. Postcard retries

Across 32 offline cases, the production [departure loop](../../../game/AnimalTown.GameCube/OnlinePlay.Postcards.cs) could return to browsing after a failed card mount, failed checkpoint or missing helicopter route. [SetPostcards](../../../game/AnimalTown.GameCube/OnlineMenuUi.Postcards.cs) then replaced the previous screenshot and acquired another reference to the same icon sheet. Cleanup released only the final pair.

| Failed attempts before returning | Screenshot data still allocated | Pinned sheet | Total after exit |
| ---: | ---: | ---: | ---: |
| 0 | 0 | 0 | 0 |
| 1 | 24 KiB | 256 KiB | 280 KiB |
| 3 | 72 KiB | 256 KiB | 328 KiB |
| 10 | 240 KiB | 256 KiB | 496 KiB |

The test used production browsing, save orchestration, texture wrappers and cache code with simulated storage, travel and graphics endpoints. It counted outstanding driver payloads after disposal, forced collection and cache trimming. Navigation, ordinary Back and successful departures balanced. A successful visit following a failed save still left 280 KiB. The sheet counts once and may already have another owner. These numbers exclude driver overhead. Live network play and console memory remain unverified.

### 3. Winter inventory, map and terrain

- **First opening, 4.14–14.08 s below reserve.** Thirty occupied slots used 25 distinct 8 KiB icon textures plus 128 KiB of headings. Draw storage rose by 328 KiB and returned on close. The first inventory interaction reached 244.0 KiB free. Its longest frame took 667.3 ms. Later full openings peaked at 216.8–233.6 ms each. These intervals include all frame work.
- **Eight returns.** The first map left a 16 KiB background. Draw storage ended at exactly 1,973,552 bytes on every return. Free MEM1 settled at 846,408 bytes on returns 3–8. Managed occupancy climbed from 2,618 KiB after the first return to 4,132 KiB after the fourth, then fell to 2,459 KiB after the fifth. A collection occurred on the fifth map. That pattern supports temporary allocation churn.
- **Holding still.** The map made 48 allocations on 119 of 120 observed frames. Occupancy rose 205,272 bytes in 3.70 sampled seconds without a collection. The backpack made four allocations on 121 of 122 frames. Settings made zero on all 135 and town made zero on 254 of 258. Inspect repeated grid letters, row numbers and dimensions in [the HUD](../../../game/AnimalTown.GameCube/Program.cs) first. Counters do not identify individual call sites.
- **Ramp and cliff preview, 230.36–232.85 s below reserve.** Reopening the full backpack left 232.8 KiB free. Closing restored about 523 KiB free. A later cloud toggle returned 36,928 bytes and reacquired exactly that amount. This includes a 36 KiB cloud payload.
- **Recovery.** After a separate forced collection and idle period, managed occupancy fell from 3,064 to 2,646 KiB. The largest ordinary block remained 136 KiB and free MEM1 remained 563 KiB. Five model restores logged no readiness or portal waits. The maximum logged work step was 841 µs, which does not measure total restoration latency.

### 4. Saving four full mailboxes

Saving 4 × 128 maximum-length Unicode letters took 204.082 game seconds. The broader menu and save transition was below reserve from 13.38 to 219.87 s. The largest ordinary block dipped to **5,816 bytes** at 182.06 s. Free MEM1 reached **165,896 bytes** at 211.08 s. The save action included 48 collections. After recovery, the map and backpack reopened. Free MEM1 ended at 1,000.1 KiB. A separate collection and idle period lowered managed occupancy from 2,810 to 2,315 KiB.

Draw memory rose from 1,790,628 to 1,921,700 bytes for all 206.49 s below reserve. The [menu texture preparation](../../../game/AnimalTown.GameCube/Program.cs) keeps a 128 KiB heading font during the saving screen. The HUD is hidden and the indicator uses the regular font. If all else stayed equal, releasing the heading would lift the minimum from 162 to about 290 KiB. Additional model demand could absorb some of this.

The copied card committed sequence 2. Reloading through SaveRepository, paging every inbox and comparing every body through ReadLetter verified **512 of 512**. Keep the protected save area intact.

### 5. Shop and repeated home visits

The first empty backpack added 128 KiB to draw storage and 256 KiB to ARAM. After buying a market stall, the next backpack added 136 KiB to draw storage. ARAM did not grow. The first opening had a 650.7 ms frame and the post-purchase opening peaked at about 100 ms.

The player visited all six homes twice, walking inside and reopening the backpack. At all twelve indoor checks after closing it, model storage was exactly 425,312 bytes and ARAM use was 2,797,440 bytes. Draw storage varied between 1,743,444 and 1,935,252 bytes, then finished the twelfth indoor check within 2.1 KiB of the sixth. There was no steady climb. The session log shows 28 retirements of the player's 20,512-byte texture detail level. Measure reload cost before evicting more aggressively.

An extra thirteenth trip ended outside with “Please wait for the doorway to clear” after an immediate reversal. The dialogue stayed up through the final idle and collection check. Those endpoints cannot serve as normal outdoor baselines. This run does not establish that rapid reversal succeeds.

## Where the 24 MiB went

These are simultaneous estimates in KiB at each run's lowest free MEM1 sample. Draw and model counts are ownership estimates. The executable span includes code, data, BSS and alignment. The residual includes framebuffers, the graphics FIFO, stacks, other native allocations and accounting differences.

| Sample | Executable span | Managed capacity | Draw | Models | Residual | Free |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Winter ramp backpack | 12,260.5 | 6,144 | 2,426.5 | 934.9 | 2,577.3 | 232.8 |
| Full save | 12,260.5 | 6,144 | 1,876.7 | 1,484.4 | 2,648.4 | 162.0 |

The draw total already includes textures, terrain meshes and 447.1 KiB of shadows including clouds. Archive counters read zero because this route used the [rolling ground ring and section stream](../../../game/AnimalTown.GameCube/TerrainRenderer.cs). These counters cannot isolate the active terrain cost. The largest contiguous **native** MEM1 block is unavailable. Managed occupancy includes garbage until collection. Model and texture counters cannot distinguish every idle owner.

## Proposed work, in order

Estimates refer to different memory pools and different moments. Do not add them together. Effort and risk are relative to the other candidates.

| Order | Change | Potential effect | Effort / risk | Test before keeping it |
| --- | --- | --- | --- | --- |
| 1 | Stream the icon sheet in smaller sequential pieces. Reuse an 8 KiB buffer for hashing and copy rows into tiles, or cook tiles contiguously. | Target ≤8,216 bytes per staging array, down from 65,560. This reduces the largest request by 56 KiB. Total scratch depends on layout. | Medium / medium | All 32 tiles, source hash, corrupt input, sparse masks, ARAM failure, both water routes, first purchase and warm reopen latency. |
| 2 | Reuse postcard owners across retries or clear them before reassignment, including partial setup. | Prevent the measured 256 KiB pin plus 24 KiB per retry in the simulated driver. | Small / low | Repeat the 32 cases with zero outstanding references and payload, then verify real card errors and travel. |
| 3 | Release headings while saving. Restore only if the destination needs headings. | Up to 128 KiB MEM1 during saves. | Small / low | Verify the indicator, failed save and return menu, quit, reopen time and every letter. |
| 4 | Precompute map labels. Invalidate dimensions on change. Profile the four backpack allocations separately. | Target the observed 48 events per map frame. No permanent MEM1 saving assumed. | Small / low | Repeat idle holds and tab switches. Check strings, selection, allocation counts, collections and frame intervals. |
| 5 | Load only the font pages needed by fixed headings. Keep dynamic text on the full fallback. | Backpack currently spans three 16 KiB pages, saving up to 80 KiB if loaded separately. Packing both fixed headings on one page could save 112 KiB. | Medium / medium | Check every glyph, gutters, metrics, notices, missing glyphs, tab changes and time to draw. |
| 6 | Load only the Writing Paper icon for postcards. Share the tile when already resident. | Up to 248 KiB while browsing if this is the only sheet owner. Overlaps the retry fix. | Medium / medium | Verify every card, read status, resource cleanup and repeated reopen time after the first two fixes. |
| 7 | Allocate rarely used SDK directory and contiguous writer tables on demand. | 33,536 + 21,952 bytes of static storage in this build, at most 54.2 KiB gross. | Medium / medium | Compare both linked images and exercise card, SD, Depot, mount, cancellation and removal paths. |
| 8 | Under pressure, retire only offscreen optional species earlier if their imminent return is unlikely. | Roughly 250–358 KiB per eligible package with instance in host model audits. Zero with all actors required. | Medium / high | Preserve player and doorway pins, reverse direction, check visible models, repeated reads and restore stalls. |
| 9 | Explore a 24-byte unlit ground vertex instead of 36 bytes, or park the ground mesh during long indoor stays. Defer unused water materials separately. | 144 KiB for 12,288 vertices, or up to 468 KiB including 18,432 indices if the whole mesh can be parked. Up to 68 KiB for water when dry. | Large / high | Verify graphics layout on hardware, ramps, seams, snow, five water scenes, room exits and rapid reversals. |

The font estimate uses the cooked Gorditas Bold metrics. Including one transparent texel on each side, the letters in “Backpack” and “Town map” plus the current final-page glyphs fit in 122 × 118 of 128 × 128 texels in a trial packing. No artwork was changed. The ground and water estimates come from the [ground renderer](../../../game/AnimalTown.GameCube/GroundRingRenderer.cs) and [water textures](../../../game/AnimalTown.GameCube/WaterMaterial.cs). Leave the 16 KiB map background alone initially. Repeated openings showed no growth.

### How to compare the next build

1. Keep this disc and start each comparison from a fresh copy of the same card. Match calendar, input order, view and equipment. Record both first use and return visits. For the water failure run with recording both enabled and disabled.
2. Change one owner at a time. Compare minimum free MEM1, largest ordinary block, time below reserve, post-collection recovery, texture and model bytes, longest frame and repeated open times. Verify rendered scenes and saved data alongside the counters.
3. Fix or drop any change that introduces a crash, loading stall, visual error, save difference or repeatable interaction slowdown. Retest the original routes after combining surviving changes. Confirm device-sensitive results on GameCube hardware.

## Measurement notes

- The local NKit disc reported 0.188.0+5a1b543de9db. Its source tree matches merge b23885b. Disc SHA-256 was `266914d3383f94eb896242c2fab488708c3b2537992e1a6ced1eb1219dc10489`.
- Dolphin 2503 used software graphics through Mesa, DSP HLE and disposable 16 MiB cards. Seed 7319, noon on 15 January 2027 for winter and 15 July for summer. Debug shortcuts positioned the player and selected terrain. No production code was instrumented. Debug controls, timing variation and emulator performance limit generalization.
- The four graphed windows cover 4,081 paired observations over 17 minutes 49 seconds of game time. The [activity table](activity.csv) groups observations by controller command. The first three sessions and the preloaded control completed with valid [profile exports](../../../tools/profile_wire.py). A read-only observer paired frame and heap counters by session and sequence. Free MEM1 equals free arena plus free libc bytes. Each paired sample was held until the next for timing estimates. Transitions can straddle labels. Sampling can miss shorter dips.
- The table uses bytes except where labeled. Rows use `frost`, `doors`, `archive` and `inlet` in chart order. The extra `recheck` and `warmed` rows cover the repeat failure and the preloaded control. The latter completed despite a 1,944-byte ordinary minimum during the backpack step. End counts are cumulative, frame allocations reflect observed frames and the texture column is a subset of draw storage. The observer missed three individual frames during `doors/03-exit` and no paired memory sequence. Frame fields have 0.1 ms resolution. Use the complete exports for session maxima and totals, which can differ slightly from observed frames. Natural collections are inside the measured windows. Separate forced-collection checks are excluded. The profiler strip in screenshots encodes diagnostics.
