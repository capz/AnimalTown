# Incremental memory-card saves

A save compares the exact encoded content of each component with the committed
revision. Sequence and CRC fields are excluded from the content comparison.
There are no mutable dirty flags to miss edits or to lose when recreating a
repository. Only changed components are written. A healthy unchanged save writes
zero files and does not increment the save sequence.

## Components and cost

The shared archive holds six independently mirrored components. Four player
records own their plots and keep their existing slot names and browser entries.

| Record | Saved content |
| --- | --- |
| AT-Town | Terrain, calendar, names, world objects, buildings and furnishings |
| AT-Residents | NPC positions, journeys, availability timers, active profile and job clock |
| AT-Houses | Six NPC home anchors |
| AT-Shops | Spending, shop stock and progression |
| AT-Mail | All four mailbox item lists, queued letters, envelopes, attachments and packed bodies |
| AT-Jobs | Player progress, random streams and the job ledger including identity, travel and rewards |

A shop purchase leaves the letters untouched. Reading a new letter changes
both its read flag and the job ledger revision. These records publish together.
The job ledger uses a zero inline letter count on card. The decoder reads
the separate mail stream directly before validating the complete ledger.
This avoids allocating another combined ledger buffer. Sizing packed letter
bodies uses their word counts without walking their contents.

A component update normally writes four records: its two copies and two 232-byte
reference manifests. Player-only and NPC-only regression fixtures write under
4 KiB of record payload, including both manifests. A large, edited terrain record
is left byte-for-byte untouched by player-only saves. NPC simulation can still
make runtime data change between two menu saves; this is real saved content.

These numbers measure record payload. Physical card traffic includes artwork,
block rounding and the SDK journal for villager file replacements. Initial saves
publish ten component pairs and two manifests. The [memory-card layout](consolidated-card-save.md)
describes how those records map to physical entries and how older layouts migrate.

## Publication and recovery

Each schema-6 `AT-Commit0/1` manifest has the normal ATSP header and CRC, followed
by ten ordered references. Each reference records kind, preferred copy, record
sequence, length and CRC. Data records retain schema-4 headers; component sequences
may be older than the manifest sequence. Reuse requires exact kind, town seed,
sequence, length and checksum. An alternate copy is accepted only for that same
referenced revision.

For changed data, save writes the copy opposite its current verified primary,
then reads it back byte-for-byte. All referenced components are reconstructed as
a complete logical snapshot and pass the existing strict semantic validation
before the first new manifest is published. The prior publication remains
recoverable until that boundary. Save then repairs changed or damaged mirrors,
publishes the second manifest and verifies both copies. A successful save keeps
two complete references to the latest state, so fallback cannot resurrect a
deleted resident. Both heads may reference records from different copies and
publication sequences; unreferenced records are never combined during loading.

A failure before publication preserves the old snapshot. A failure after
publication may already have committed the complete new snapshot. Retrying the
exact same snapshot adopts that publication and finishes redundancy repair;
a different stale snapshot is rejected. Reloading also picks the newest complete
publication. Healthy unchanged records are never rewritten during repair.

## Compatibility and memory

Old split schemas 1–4, schema-5 reference manifests and combined saves remain readable. The next successful
save migrates them without regenerating terrain, possessions, structures or
progress. The public seven-record schema-4 snapshot and combined export remain
unchanged, including backend storage and validation.

Load compares the two manifest sequences before reading components and tries
the older head if reconstruction fails. Schema 5 still reads the ledger from
shops and mailbox lists from profiles. Migration writes the changed projections
and both new records before publishing schema 6. The prior manifest can still
recover its own exact revisions until publication. Allow room for both versions
when migrating a full mailbox. Older builds cannot read schema 6.

Native persistence functions are compiled for size with explicit function
boundaries. This keeps save/load code out of gameplay inlining and preserves
MEM1 for card buffers and the full terrain rendering cache. Gameplay keeps its
normal optimization level.

During the blocking in-game Save action, the renderer releases its rebuildable
512 KiB to 1 MiB GX terrain working cache before card mount/I/O. Immutable geometry stays
in ARAM. The card is closed before restoring that cache; visible views rebind
on the next frame without rebuilding or regenerating the town.

START opens Settings with **Save Now** and **Save & Quit** in both modes.
**Keep playing** is focused when the quit confirmation opens. B cancels and
returns to the selected Settings row. A successful Save & Quit closes the
card and releases the town session before returning to the title. The terrain
cache stays suspended during teardown. A failed local save keeps the game open.

Online actions are saved by the server as they happen. **Save Now** checks
the saved inventory revision. **Save & Quit** ends the visit and verifies the
returned home checkpoint on the memory card before returning to the title.
The next load starts at home. Using the helicopter instead continues play
at home. Z opens the online controls and R opens chat.

The `SAVE TOTAL` diagnostic breaks down the blocking save action into
preparation, mount, repository I/O, close and cache restore. A quit save is
marked with `quit 1` and ends before session teardown.

## Validation

The save suite covers exact no-ops, individual component edits, large edited
terrain, profile switching/deletion, legacy migration, readback corruption,
single-file damage, stale writers, and interruption before/during/after every
actual write. It verifies complete old-or-new snapshots and idempotent recovery.
The native archive fixture checks cache suspension/resume, live-view guards,
byte-exact ARAM retention and repeated cycles without resource growth.
