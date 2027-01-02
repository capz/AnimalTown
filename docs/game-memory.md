# GameCube memory policy

AnimalTown ships separate disc and Depot executables. Each stays resident
while the game runs. The disc updater is a separate executable. Leaving
the title releases its owners, but the game, static storage and managed
heap still occupy MEM1 while the loader prepares the updater.

## Memory available to the game

| Purpose | KiB | How it is used |
|---|---:|---|
| Managed heap | 5,248 | One dynamic allocation at startup, counted once in MAIN |
| Ordinary managed space | 4,736 | Part of the heap, before object headers and alignment |
| Protected save space | 512 | Part of the heap, reserved for the current save owner |
| Native floor | 800 | Kept outside the heap, independent of the MEM1 toggle |

The managed allocator protects the save span from normal allocations.
The card adapter reads large legacy records in pages. The migration tests
keep the world resident and compare the archived contents after remount.

The visual coordinator checks current availability against pending work,
including commitments that have yet to become real allocations. It only
retires completed tickets after a successful refresh. Optional work can
wait or retry. Native allocation wrappers also account for the requested
size, rounding and alignment. The disc loader computes its staging size
from the actual payload. After staging it must be able to allocate another
819,200 bytes aligned to 32 bytes. A failed check releases the stage and
returns control to the title. Aggregate free bytes alone cannot prove
that a contiguous request will succeed.

## Code and assets

The SDK emits a shared GC and scheduler poll and registers eligible
temporary references in consecutive slots. Both the current thread and
suspended contexts use the matching collector layout. Rebuild all native
objects when the SDK version changes.

The game uses Hypercube rendering entry points without counters. The
SDK panel starts hidden and is controlled by [local chat](player-chat.md).
The title clears it. ATD card records retain the original layout and
validate the old option ranges. Slots 0, 21 and 33 are ignored and
written as zero. The game has no frame recorder or export command.

The authored model cooker retains one key for each exactly constant
linear translation track. It checks all source keys and preserves the
duration, other tracks and every LOD. Runtime package identities and
memory plans come from the cooked bytes. The savings depend on which
actors are resident together.

## Verification

Run the selected checks with `tools/test-changes.ps1`. The console build
runs `tools/check-runtime.py` against generated sources and again with
`--linked` for both executables. Each build directory retains
`Game.symbols.txt` and `Game.runtime.json` beside the ELF and DOL.
The report separates the static span from the dynamic heap.
Keep those files and the map outside the installed payload.

Qualification requires debugger observations, controller inputs and
original video for the same executable. See the pinned validation
repository's `resource-observation-wire.md`. A missing frame, mismatched
image or unverified minimum blocks qualification. Emulator evidence
cannot establish that GC Loader on physical hardware will behave the
same way. Verify cold boot, repeated updates and failed launch recovery
on the console before releasing.
