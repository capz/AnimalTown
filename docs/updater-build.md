# Packaging the updater

> The automated Dolphin capture commands in this document apply to the [archived source revision](https://github.com/capz/AnimalTown/tree/1a8c0b7dc9682544f0aae204a77c8fa7323941ae).

Online version checks use the compact, maximum 2 KiB manifest at
`https://github.com/capz/AnimalTown/releases/latest/download/update.json`.
Regular numbered main releases publish it starting at `0.12.0`; PR builds remain
prereleases and cannot replace that channel. The updater caps buffered metadata
at 2 KiB before JSON decoding and parses once. Release notes and paginated release
API responses are no longer downloaded. Exact tag/ISO URL/name/size/SHA-256
checks and numeric no-downgrade behavior remain, including upgrades from
`0.11.38` to `0.12.0`. Missing, malformed or oversized feeds stop before download
or image replacement. Release `0.12.0` introduced the feed; `0.13.0` introduced
its consumption.

The updater reads the running version from the ISO's root `version.md` before
releasing the disc. If that build is already current or newer, the updater
leaves saved images and the existing drive mapping alone.

AnimalTown pins the standalone updater source in `build/updater.lock.json`.
`tools/build-updater.ps1` fetches that exact commit, verifies a clean checkout,
runs the updater's DolphinDotNet build, and copies `animal-town-updater.dol` and
its `THIRD-PARTY-NOTICES.txt` into the disc filesystem. The notice is named
`updater-THIRD-PARTY-NOTICES.txt` in the ISO, release tools archive and standalone
release asset. Packaging fails if the pinned updater source is missing that
notice. The updater builds
outside the game project so its network/TLS code and assets are not initialized
by the title. Its own SDK revision is pinned in `sdk.lock.json` and built into a
separate local package feed.

The normal game build packages this DOL. A separately installed SD copy remains
a fallback for manually assembled older discs. For SD layout and HTTPS details,
see [the updater documentation](https://github.com/capz/AnimalTown.Updater).

The updater checks supported GameCube adapters for writable SD cards. When
multiple cards are writable, use D-pad Up or Down to choose and press A to
confirm. A single writable card is selected automatically. Destinations include
GC Loader SD, SD Gecko in either slot, SD2SP1, SD2SP2 and MMCE. PicoBoot and
PicoLoader setups use their supported SD adapters. MMCE is save-only. The updater
reports where it saved the verified image so it can be moved to a bootable card.
Press Start before the download begins to choose a different card.

Keep a supported official normal Swiss DOL at the root of a mounted SD card.
The updater checks the selected card first. Swiss is discovered among root DOLs by verified
file fingerprints, regardless of filename. The newest recognized official
revision on that card wins. The old private helper path remains a validated
compatibility fallback. The catalog includes 13 official normal releases,
including Swiss v0.7.0 (r2174).

New images embed the updater's public CA trust bundle and obtain fresh
48–64-byte entropy from the SDK on the console, with bounded collection and
health checks. They do not read
`roots.pem`, `entropy.bin` or `utc-offset-minutes.txt`, and need no PC provisioning.
Set the GameCube clock accurately. The updater treats local time as an unknown
UTC offset within ±14 hours and requires certificate validity throughout that
whole interval. Health checks do not prove randomness; physical qualification
of the on-console entropy source remains outstanding for this prerelease.

The game stages its embedded updater DOL directly from `dvd:/`; only older
discs missing that file need the root SD fallback. The SDK passes the updater DOL path, `--animaltown-update=3`, and the running
version as separate arguments. The updater is entirely resident before it
releases the source disc and detects writable storage. Its pinned SDK supplies verified physical image
selection, the exFAT traversal fix, on-console entropy and certificate checks
across the clock's UTC uncertainty interval.

The new image keeps GitHub's published filename in the selected card's
`/games` directory. The updater verifies the image on the card before preparing
the Swiss boot handoff. For GC Loader it also switches the hardware disc mapping
and verifies the boot header through the physical DVD interface. For SD2SP2 and
SD Gecko, Swiss opens the image directly from the selected card. Swiss receives
`Autoload=<image>`, `AutoBoot=Yes`, `BS2Boot=No` and
`Prefer Clean Boot=No`. Its startup and error screens can appear, and holding B
can override autoboot.

Press B after an already-current check or to cancel and return through Swiss.
The updater looks for the running version on the bootable cards and opens the
Swiss browser if it cannot find that version.

Cleanup starts off. Press Z to allow the updater to remove strictly older
numbered AnimalTown ISO and GCM images from writable cards after the update has
been verified and is ready to boot. Cleanup checks the embedded disc version,
retains the new image and runs only for bootable updates. For a save-only MMCE
download, the previous playable copies are kept.

The updater enables the SDK automatic-defragmentation policy for writable SD I/O
inside a scope with a 64 KiB minimum file size, restoring the prior settings when
it finishes or fails. Discovery remains read-only. Ordinary writes receive the
SDK's best-effort cleanup; ISO downloads continue to require contiguous reservation
and verified publication, rather than falling back to a fragmented image.

Failure screens retain the stopped phase, last operation and available
exception/path/native-result details, including empty-message exceptions.
The updater reports the current scan directory or candidate file. Its SDK
rebuilds the matching FAT drivers with a 64-level exFAT path limit; the original
10-level limit incorrectly reported deep paths as out-of-memory failures.
Native exception messages now survive without allocating memory, and the updater
keeps its 1 MiB managed heap. Real native AOT tests exercise the full updater and
UI over wide, candidate-heavy and 30-level directory trees before native builds.
Physical GC Loader writes, BBA operation and Swiss relaunch still require
hardware tests.

The targeted Dolphin scenarios in `tools/iso-smoke.py` are `--title-menu`
(animated background, debug edit/save, Start), `--title-load` (reuse the previous
memory card to inspect restored config and Start), and `--title-update` (embedded
updater handoff without an image mapping). Dolphin cannot establish physical
GC Loader/media behavior.

The release tools archive includes the matching updater guide as
`updater-setup.md` and the optional legacy setup script as `provision-updater.py`,
both from the exact updater commit pinned into that game build. The script is
for older images that still consume external HTTPS inputs; new images do not
require it.

The pinned updater now starts the update workflow on the SDK background
executor and releases the managed gate during GPU/VSync waits. Async network
I/O alone did not move its UI-captured continuations off the frame loop. The
SDK HTTP stream caps each result at 4 KiB; one result per 50/60 Hz frame is
roughly 200/240 KiB/s. Native AOT tests cover worker context and progress during
simulated frame waits, cancellation and errors; these are scheduling tests,
not a physical BBA speed measurement. The updater retains VSync, TLS and image digest
checks, contiguous publication and GC Loader boot-header readback.

During active transfer, the updater displays recent payload speed beside the
transfer-stage label, updating every half second. It uses decimal `kb/s` below
1 Mbit/s and `Mb/s` from 1 Mbit/s through the BBA link range: 200 kB/s displays
as 1.6 Mb/s. Verification and errors hide the rate; a stalled sample shows zero.
The sampler uses the existing progress counter and monotonic clock, with no
extra network requests or per-frame rate formatting.
