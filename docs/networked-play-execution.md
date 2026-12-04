# Networked play execution and evidence

The current scope is [the agreed online PoC](online-play-poc.md), which takes
precedence over the older P0–P7 networking brief. Keep one local player and two
guests. Guest tools, cloned-card merging, mail attachments, peer hosting and
NAT traversal remain outside that agreement. Reuse its approved UI layouts.

This execution record separates implementation from evidence. PR #176 already
contains the core PoC services and console flows. Completing a phase means
closing its integration gaps and recording the actual candidate results.
Physical DOL-015 results require measurements supplied from physical hardware;
emulator and host results cannot stand in for them.

## Merge prerequisite

1. Integrate current main without losing its terrain/cache and partial-card
   read fixes. Move their changed tests into the external validation payload.
2. Complete the production review fixes and their regression checks. Preserve
   fatal-signal reporting, clean emulator exit and independent raw-card checks.
3. Run the final candidate with its pinned harness; publish matching NKit ISO,
   Depot app, backend, tools and metadata only after required checks pass.
4. Merge #181 into #176, then bring #176 to main through its required green
   pipeline. Preserve the exact source and harness identities in release evidence.

Current-main integration is committed as `a742119`. The extracted terrain/card
updates and newer pinned emulator package are in validation PRs
[#4](https://github.com/capz/AnimalTown.Validation/pull/4) and
[#5](https://github.com/capz/AnimalTown.Validation/pull/5). Package qualification
uses the existing shutdown, DNS and end-to-end checks. The proposed new low-level
adapter regression remains excluded at the user's direction. Final candidate
results and merge state are tracked in AnimalTown PRs #181 and #176. The
`a65121a` candidate completed console gameplay and acknowledged return, then
failed during Dolphin MMIO teardown. The originating cause remains open;
the newer package does not establish a successful final qualification.

The December 1 production review fixes are `8276cc7` (fair scheduled mail) and
`535c28c` (departed visit seats). Both passed independent review. Mail checks
cover bounded batches, blocked recipients, restarts, redirected claims and
database-clock leases; seat checks cover live replacement and fenced reconnect.
The focused runs passed 394 scheduler checks and their full backend integrations
passed 5,031 and 5,048 online checks respectively. The matching regressions are
in validation PRs [#10](https://github.com/capz/AnimalTown.Validation/pull/10) and
[#11](https://github.com/capz/AnimalTown.Validation/pull/11).

The integrated candidate still requires its own green pipeline and matching
publication. Dockerfile and additional diagnostic-script work are set aside.
Each feature phase below also receives an implementation review before its
final validation and merge.

The December 1 `7a39641` candidate passed its public route and renderer gates,
then failed the actual console return after three complete 32,872-byte downloads.
Byte completion precedes checkpoint verification; the failure did not establish
verified records, card publication or acknowledgement. Dolphin also aborted during
MMIO teardown. The originating return guard remains unidentified. See
[the failed run](https://github.com/capz/AnimalTown/actions/runs/46648642489).

Production commit `2ceea16` adds stable numeric download/publication stages and
allowlisted invariant reasons. Logging retains the original exceptions and emits
no card contents or credentials. Existing validation, write and retry behavior is
unchanged. Its compatible regression payload is merged in validation
[PR #13](https://github.com/capz/AnimalTown.Validation/pull/13), separately from the
later Phase 1 fixtures. The focused checks passed 36,985 save checks, 4,823 online
checks, and native maximum winter-card return under normal and forced collection.
The next exact candidate must identify or successfully pass the actual return;
this evidence change does not establish that the failure is repaired.

Independent review also found a concrete card-reference routing defect.
Commit `0dc193e` makes streaming comparisons follow the same authoritative
archive or personal-villager entry as ordinary reads. Archived originals remain
authoritative until verified migration completes; large shared records still
stream. The new real-card-adapter regression fails against `c5e1441` and passes
the correction, including export and commit-before-readback return retries.
It also rejects bad expected lengths and stored CRC trailers. Validation
[PR #14](https://github.com/capz/AnimalTown.Validation/pull/14) contains those
compatible regressions. Focused runs passed 1,119 card, 36,985 save, 4,823 online
and 57,856 record-store checks, plus three native card fixtures. This proves
the routing defect independently; its relationship to the target failure
still requires the exact candidate's results.

The third attempt of candidate `972d0d1` reached actual console play and passed
initial publication and its Ready journal. Its final return failed three times
at download stage 6, repository stage 8, reason 12: verified input reached local
publication, whose readback rejected a snow invariant. Dolphin separately aborted
during MMIO teardown. Neither final settlement nor clean shutdown passed. See
[the candidate run](https://github.com/capz/AnimalTown/actions/runs/46666984716).

Commit `f809f66` corrects a concrete SDK 392 lowering problem in snow checkpoint
encoding. The generated nullable 16-bit recovery read used a 32-bit load, changing
tokens on big-endian PowerPC. Explicit null checks and a direct unsigned 16-bit
read preserve the schema, checksums and validation. Fresh generated code and
cross-compiled PowerPC objects confirm that correction; compiled ABI witnesses
are not CPU execution. The shared regression passed 4,899 online and 36,985 save
checks, plus maximum-card and sparse-return native fixtures under normal and
forced collection. The exact online candidate must still prove the actual return.

Review also found that guest-world exits incorrectly used two-card travel
adoption. Commit `679b5df` restores the selected private home separately, preserving
its snow and active online credentials. It rejects a different home identity,
seed or active profile while accepting verified newer publication/reload of the
same home. True two-card entry retains its original reset and invalidation. The
old production path fails the distinct-town credential regression; the correction
passes all 1,151 card checks, online/offline managed builds and complete SDK 392
online code emission. This does not substitute for Phase 2 guest-console scenarios.

Both repairs passed independent review. Compatible regressions are merged in
validation [PR #20](https://github.com/capz/AnimalTown.Validation/pull/20) and
[PR #21](https://github.com/capz/AnimalTown.Validation/pull/21), each with green
Windows/Linux checks. Candidate `0dd0c52` pinned the retained maintenance revision
`2198c305ca08d9f0f80c36a922c4731494432c7e` in both its dependency lock and online
workflow. Later Phase 1 APIs remain on the validation main branch. The new source
candidate still needs its own full pipeline, clean emulator exit, independent
card proof and matching published artifacts before either source PR can merge.

Current main advanced to `c423532` through PR #182 while qualification was being
prepared. Merge `712931d` retains its four new villagers, creation/catalog fixes,
winter-save correction and rim-lighting removal. Followup `1ce70fc` removes the
two obsolete online-actor rim calls while retaining shadow cleanup. The actual
online build reproduces those missing-symbol failures before the followup and
passes afterward. Existing private-home restoration and snow encoding remain.

Validation [PR #25](https://github.com/capz/AnimalTown.Validation/pull/25) carries
the corresponding upstream test/action/automation changes into the compatible
maintenance branch. The extra dense-startup fixture covers the full ten-species
catalog with its original physical capacity and starvation baseline. Its payload
also owns the disposable path-capture helper. Source retains the thin action
wrapper and validation selection. The focused combined checks passed gameplay,
rendering, card, online, actor/texture, model-memory, Depot, publication, version
and selector suites, plus native online and maximum-card/sparse-snow cases under
normal and forced collection. Both installer platforms passed on the exact
reviewed harness. Those component results do not replace the target pipeline.

Exact source `0dd0c52`, with main snapshot `c423532` and harness `2198c305`,
subsequently passed actual Dolphin gameplay, both remote draws, movement, chat,
fenced reconnect and the final published/acknowledged return without a retry.
The console reached its Ready journal and returned to the home world. See
[attempt 2 of the candidate run](https://github.com/capz/AnimalTown/actions/runs/47051110187/attempts/2).
Dolphin 2609b then aborted during MMIO shutdown, returning -6 without a forced
kill. The required gate correctly failed before private raw-card export and
independent final card verification. Neither source PR is merged and no matching
release was published for this failed run. The retained
[failure artifact](https://github.com/capz/AnimalTown/actions/runs/47051110187/artifacts/15699029105)
contains the report, screenshots, runtime output and existing shutdown trace.
The first attempt had stopped before console gameplay on public-tunnel HTTP 530.

Main later advanced to `c88d45e` through autonomous NPC visits in PR #187.
Merge `95601fb` retains those offline schedules and checkpoints alongside the
online home/snow repairs. Review found that the new automatic two-card path
could rewrite an online-owned card and replace its locked runtime home with a
freshly decoded unlocked object. Guard `fbf95df` rejects linked, recovery, active
online and public-projection sessions, cancels stale pending checkpoints, and
checks both mounted cards for credential/recovery banks before archive access
and again before NPC reconciliation. Presence or an unreadable directory keeps
the exact playing object. Offline visitor purchases and gifts also respect the
hosted lock and public projection. Ordinary explicit two-card travel retains
its existing behavior.

The production-linked card/session regression fails against `95601fb` after its
ordinary offline departure/arrival case succeeds; the correction passes all 138
focused cases. The separate commerce regression also fails against that baseline
after its offline purchase/gift cases succeed. Both production reviews approved
the guard. The upstream NPC test port is retained in validation
[PR #28](https://github.com/capz/AnimalTown.Validation/pull/28) for maintenance and
[PR #29](https://github.com/capz/AnimalTown.Validation/pull/29) for Phase 1, each
with green Windows/Linux checks. The final source, compatible regression pin,
complete target gate and matching publication still require qualification.

The linked-card guard regressions are retained in validation
[PR #30](https://github.com/capz/AnimalTown.Validation/pull/30) for maintenance and
[PR #31](https://github.com/capz/AnimalTown.Validation/pull/31) for Phase 1.
Source merge `5f4da39` also incorporates main `638273c`, preserving cloud storage
release/recreation, the winter-memory evidence checks and focused cloud
selection. Their external payloads are retained in validation
[PR #32](https://github.com/capz/AnimalTown.Validation/pull/32) and
[PR #33](https://github.com/capz/AnimalTown.Validation/pull/33), each with green
Windows/Linux checks. The focused source checks passed 23 release-bundle,
73 publisher and 288 compiled Depot cases, plus the native cloud/shadow lifecycle,
parser and selector checks. These component results do not replace the required
online target and publication gates.

Commit `d50028f` closes the other side of the NPC ownership boundary: a first
online link or new import rejects unsettled offline visit receipts, including
expired receipts, before acquiring online ownership. Existing credentials,
readable same-town recovery journals and already accepted initial-root retries
retain their recovery paths. If a two-card return accepted its home settlement
before the destination receipt was cleared, the ordinary destination can remove
only that expired orphan receipt. Its linked peer is read-only, using bounded
verified records without reconstructing a second town or its mailbox. The
linked card's records, revision, accepted items and Bells remain unchanged.

The actual old source reproduces both the console first-link admission and
database import defects. The corrected source passes 1,333 card and 143,501
life/save checks, both managed game variants and 50 real-database first-import
checks. The database cases cover active/expired inbound/outbound receipts,
unchanged player/root rows, ordinary admission and exact retries of previously
accepted roots. SDK 392-emitted native reader cases also pass with a maximum
mailbox and a full-width outbound grant under normal and forced collection,
within the unchanged six-MiB heap and 60-second runner limits. These are host
native results, not physical console execution.

Compatible regressions are merged in validation
[PR #34](https://github.com/capz/AnimalTown.Validation/pull/34), with green
Windows/Linux checks and independent review. Pairing failure privacy checks are
also retained in validation
[PR #40](https://github.com/capz/AnimalTown.Validation/pull/40), with green
Windows/Linux checks. PR #181 candidate `037d2a1` pins maintenance revision
`fc659b94ede800dfc51e889b0b15ec8f52733dab`. The earlier `057a95e` preparation
pinned main revision `daa94c9be894e36ed087b72257b0a15d19ff0da7`, including the
equivalent pairing checks, pilot runner ownership and public startup checkpoints,
and the final-package publication guard.
The exact integrated candidate still requires its complete target pipeline,
clean shutdown, independent final card verification and matching publication
before merging #181.

Candidate `33617b3` passed the renderer and online prechecks, then reached actual
console setup but failed the first pairing operation after DNS readiness. The
existing trace reports `LINK FAILED io` without `LINK HTTP`; it establishes no
HTTP status, narrower TLS reason, saved link or live world. The required
pipeline failed before final card proof and publication. SDK 392 buffers a
default HTTP response before returning it, so this trace alone cannot identify
whether headers had already arrived. The header-boundary handling and fixed
failure categories below preserve both limits and retry behavior. Their exact
source passes 4,920 host online checks and complete SDK 392 online game emission;
21 focused cases cover privacy, unknown errors and the two body-limit categories.
These results do not repair or qualify the unidentified target failure.

Candidate `037d2a1` subsequently passed actual console gameplay, including
HTTPS/WSS, three humans, both remote draws, movement, chat, fenced reconnect,
acknowledged card publication, the Ready journal and the original home world.
It needed zero return retries and reported card sequence 1 to 4. Dolphin then
exited with signal 11 and no forced kill. Clean shutdown and independent final
card verification failed, so overall qualification and matching publication
remain incomplete. The cause of this exit is unknown; it is not attributed to
the older signal-6 failure. No new shutdown-stack or private-card inspection was
performed. Neither PR #181 nor #176 is merged. The previously flagged shutdown
repair remains for the user's handling, with no new OpenAI block in this run.

## Phase 1 — Transport and resources

Pairing requests now return at the SDK's response-header boundary, so an error
response with a chunked or unknown-length body can report its existing numeric
HTTP status before buffering that body. Both response and stream limits remain
1,024 bytes. SDK 392 still checks a declared oversized content length before
returning headers; that failure does not reveal the HTTP status. The existing
`LINK FAILED` marker is retained alongside a fixed numeric category: 0 unknown,
1 TLS configuration, 2 TLS verification, 3 request write, 4 truncated headers,
5 header limit, 6 buffered-body limit, 7 streamed-body limit and 8 truncated body.
Only exact known SDK I/O messages select a category. Raw messages, request
addresses, headers, bodies and credentials are never included. These observations
do not change retries, card writes or the required target and publication gates.

Cover POC-01–POC-03 and the approved POC-13 connection flow. Qualify the
persistent backend, public HTTPS/WSS, console pairing, bounded frames, reconnect
and maximum checkpoint transfer. Extend existing measurements into matched
network-disabled and enabled runs of the same dense winter town. Capture frame
percentiles, network work, native/managed peaks, free MEM1, largest allocation,
and model/texture/ARAM residency without changing the established memory limits.
Record actual source, SDK, harness and artifact hashes. Keep physical transport
and timing acceptance explicitly open until hardware evidence exists.

Preparation is isolated on `codex/networked-play-phase1` while the prerequisite
PRs remain in qualification. Reviewed source commits `6111f5c`, `d2e02e1` and
`7957608` implement the following technical plan:

1. Count actual managed occupancy and lifetime allocation peaks, retaining heap
   extent as a separate value. Query immediately usable ordinary/save blocks
   without allocating, collecting, coalescing or probing the allocator.
2. Record fine 250-microsecond all-frame histogram bins, exact maxima, real VI
   and presentation deltas, scoped network work and an uninterrupted managed
   allocation window. Unrecorded presentations and mixed setup/gameplay windows
   cannot establish a timing or zero-allocation pass.
3. Measure synchronous SDK network entry durations and owned TLS requested-byte
   lifetimes. Unsupported libogc ownership, whole-network native peaks, physical
   largest blocks and unverified linked static ownership remain unknown.
4. Freeze the same admitted capture and export complete checksummed records
   with full source identity through logs or the existing video telemetry style.
   Keep the six-MiB heap, save reserve and 20-KiB capture allowance unchanged.
5. Bind matched dense-winter offline/online recordings to actual artifact,
   fixture, SDK, harness, protocol and controller-window evidence before applying
   the conservative one-millisecond added-p95 target.

The capture uses a 240-frame ring and 512 fine histogram bins; all-frame counts
survive ring overwrite. With the scalar scene observations, its emitted PowerPC
layout compiles to 19,544 fresh bytes, bounded by 19,736 bytes with eight
worst-case unsplit allocations, leaving 744 bytes inside the unchanged 20-KiB
allowance. The actual generated
constructor also passed normal/fragmented host execution with forced collection.
This is PowerPC compilation and a storage bound, not PowerPC execution evidence.
Validation [PR #12](https://github.com/capz/AnimalTown.Validation/pull/12) retains
that gate, the runtime/regression fixtures and the three pure profiling readers.

Component checks and independent reviews passed. The combined source adopts
the compatible return/card fixes separately; source and reusable-workflow pins
must continue to match. Validation
[PR #15](https://github.com/capz/AnimalTown.Validation/pull/15) adds strict
artifact joins from the original frozen packets to actual NKit/Depot contents,
NuGet archives, build/harness identities, configurations and fixture hashes.
Its 53 focused cases and Windows/Linux CI passed independent review. Missing
driver observations remain a structured inconclusive result, including after
all supplied file identities verify; editable reports cannot establish a pass.
The existing profiling check runs these regressions with the packet checks.
Validation PRs [#16](https://github.com/capz/AnimalTown.Validation/pull/16),
[#17](https://github.com/capz/AnimalTown.Validation/pull/17) and
[#18](https://github.com/capz/AnimalTown.Validation/pull/18) add original AVI
locations and bounded controller journals, matching dense winter/maximum-record
inputs, and schema 2 scene observations. The latter exports 709 words in 242
packets while retaining schema 1 decoding. Production commits `ae98747` and
`1afdf5f` record actual camera, weather, successful draw submissions and current
connection/roster/protocol observations. Setup capture can precede connection
work and freeze at the existing world handoff. Numeric completion events mark
credential deadlines, upload acknowledgement, verified download and published
readback. Independent reviews approved these components; they do not establish
an actual matched target run.
Initial pairing now presents and polls the existing loading screen before
launching its one pending request. The capture chord can arm recording first;
B cancels before adapter/TLS startup. Setup priming aligns the first interval
and presentation baseline before synchronous request work. The target driver
must still demonstrate that a fresh capture starts before adapter startup;
missing the input boundary cannot establish setup coverage.
The full measurement plan uses four fixed 60-guest-second segments for each of
three steady groups, plus 21 for the extended group. All intervals are pooled;
minimums remain 6,000 per steady group and 36,000 for the extended group.
Credential renewal uses separate setup windows between segments, preserving
the existing token lifetime. Short development captures cannot pass this plan.
Matched target recordings, strict session-bound
provenance, verified initial setup coverage and physical DOL-015 measurements remain open.

Validation [PR #26](https://github.com/capz/AnimalTown.Validation/pull/26)
retains the original world-sync handoff and controller/portal settling evidence.
[PR #27](https://github.com/capz/AnimalTown.Validation/pull/27) retains the full
session evidence graph and strict final acceptance calculation. The NPC/card
and cloud followups are also ported to the Phase 1 lane through
[PR #35](https://github.com/capz/AnimalTown.Validation/pull/35), with green
Windows/Linux checks and independent review.

The next target step is one fresh development pilot using the helper and
independent audit in validation
[PR #36](https://github.com/capz/AnimalTown.Validation/pull/36). Its complete
Windows/Linux checks and independent reviews passed before publication. This
earlier `057a95e` Phase 1 source pinned published revision
`daa94c9be894e36ed087b72257b0a15d19ff0da7` in both dependency references and
ignores its materialized pilot and publication helpers. The resource runtime
passed the complete native gate at `f8a8eab`; its integrated pairing/capture
source passed managed compilation and whole SDK 392 emission at `fcdf7ee`.
These are compilation and host checks, without a successful target pilot.
The pilot must build and identify its own matching inputs, preserve the original
offline/online recordings and verified card results, export only the explicit
public evidence graph, and independently rehash and audit that export. Private
card records and credentials remain outside the exported evidence.

The short development profile always remains inconclusive for full acceptance.
Its 43-minute helper bound, 45-minute collection step and 140-minute job are
pilot limits. Measure the actual runtime and storage before deciding the full
qualification job layout; these limits do not establish that the full fixed
plan fits. A failed pilot retains only bounded, verified context and actual
measurements, with unsupported dimensions left unknown. Clean emulator exit and
independent final card proof remain required. The full fixed recordings and
actual gated publication remain pending.

The first genuine pilot, source `f8a8eab` with harness `f67b484`, failed before
either role began. Its 11.531-second collector exit followed a host restore
permission error in the shared domain project's `obj` directory. The root build
had handed back the cache and `out/`, leaving other project outputs inaccessible
to the runner. Validation
[PR #38](https://github.com/capz/AnimalTown.Validation/pull/38) returns the fixed
source checkout and cache to the runner, with path guards, and passed complete
Windows/Linux checks. The payload, game, collector and auditor are unchanged.
The failed run's bounded evidence remains recorded; its sampled 72.1-MiB pair
storage and 80.4-GiB free space cover preparation only. They do not establish
guest timing, decoding cost or a full-case budget. This source pin selects the
corrected workflow for a fresh measurement run.

The second genuine pilot, source `07a8188` with harness `4392fe8`, passed that
pre-role permission boundary and observed the baseline role directory. It then
timed out waiting for the initial home-world readiness marker, before a
completed baseline proof, the online role or an audited public export. Its
724.426-second collector exit and sampled 334.45-MiB pair storage are failed
startup measurements; they establish no guest timing, decoder throughput or
full-case budget. The underlying startup cause remains unknown. Both failed
attempts are retained. The next attempt requires bounded public startup
checkpoints and review, without changing the existing timeout or input cadence.
Validation [PR #43](https://github.com/capz/AnimalTown.Validation/pull/43)
adds those bounded, typed public startup observations, with independent review
and complete Windows/Linux CI. Sampling stops before measured gameplay. Missing,
raced or changed reports cannot reuse an older public observation. This source
adopts the published checks; it does not rerun or relabel either failed attempt.
This phase is not yet complete.

This preparation includes a publication guard separating nonpublishable preparation from public
package finalization. `build-linux.ps1 -Target build` prepares assets only;
`publish-release.ps1 -PrepareOnly` cannot call GitHub. Supply the frozen main
commit and explicit portable full schema-2 resource graph when preparing the
final capture summary. Public `-PackageOnly`, `-PublishOnly`, and the default
publisher invocation finalize an existing prepared package on a host with
Docker and the existing Dolphin verifier image. They run the pinned strict
verifier; neither a short pilot nor an editable result flag grants publication.
Both CI and manual finalization require a restored immutable producer artifact,
its explicit origin binding and a measured total verifier budget. The guard
checks the actual archive, closed inventory, producer API identity and original
bytes; an editable locator cannot grant acceptance. Only artifact-provenance
API reads precede acceptance. Every release read or write remains behind the
actual strict verifier and the final prepared-asset recheck.
Use the original prepared assets when verifying an already published release.

The final proof is external to the Depot and prepared asset set. Only a scoped,
nonqualifying capture summary belongs inside the package. Its digest excludes
final packaging inputs, receipts and proof. Resource-bound Depot bundles are
sealed against subsequent evidence appends. Full collection placement, runtime
and storage limits still require actual pilot measurements; the isolated guard
does not launch that collection or complete this phase.
Validation [PR #42](https://github.com/capz/AnimalTown.Validation/pull/42)
passed independent reviews and complete Windows/Linux CI at `98a99fc` before
merge. Its initial Windows roundtrip fixture failure is retained: the test
consumer checkout converted line endings. The corrected fixture uses the real
installer's byte-preserving policy and proves it against inherited conversion
settings; production integrity checks are unchanged. The final source guard and
workflow were independently reviewed at `9d832d4`. At `057a95e`, both dependency
references selected published revision
`daa94c9be894e36ed087b72257b0a15d19ff0da7` (290 manifest files). A full original
resource pair, measured caller budgets and its actual strict publication result
are still required.

The third development request (`057a95e`, validation `daa94c9`) stopped before
either resource role in both attempts: first at tunnel provisioning HTTP 429,
then at the exact-zero host polling-allocation assertion. Its original failure
did not include a byte delta and its cause remains unknown. The reviewed
measurement now isolates a fixed synchronous polling window, preserves exact
zero allocation, and verifies a deliberately allocating positive control.
Controlled observations did not reproduce a production allocation. A new source
dependency revision permits one changed-code measurement attempt; it does not
relabel any earlier failure or establish a full-case budget.

The fourth development pilot used exact source `ac6dc42`, main `638273c` and
published harness `6294d74`. Its [run](https://github.com/capz/AnimalTown.Validation/actions/runs/47367412105)
failed at baseline home-world readiness; the online role and independent audit
did not run. The bounded public startup observation reached construction,
terrain and all seven model completions, then admission wait. Buildings-ready
and world-ready remained absent, while both controller actions completed.
The underlying cause remains unknown. Total collection time was 941.708 seconds;
sampled failed-run storage was 349,348,118 bytes with 85,367,320,576 bytes minimum
free space. These incomplete startup observations establish no completed pair
or full collection budget. The trigger [PR #52](https://github.com/capz/AnimalTown.Validation/pull/52)
was closed without merging after ZIP digest/inventory verification and inspection
of only four approved public JSON files. No unchanged retry occurred.

## Phase 2 — Visits, rooms and safe return

Cover POC-04–POC-08. Extend the current owner-only emulator fixture so the actual
console also visits a different town. Verify separate home/destination identities,
one local plus two guests, supported room controls, unattended continuation,
admission/removal/closure, fenced reconnect, and publication/reload of the
correct home card. Retain recipient privacy, writer fences and exactly-once
settlement. Fix production failures exposed by these integrated scenarios.

The publication integration requires an explicit six-case guest catalog:
return, rooms and fenced reconnect on each of Slot A and Slot B. Private
preparation can attach its original-only, nonqualifying capture summary with
`-GuestInputs`, alongside the full resource graph. Final publication requires
both original graphs from the same immutable producer artifact and invokes both
strict verifiers against the final prepared Depot. Missing guest inputs cannot
fall back to the owner-only result. The closed transport carries every declared
public original; private cards and credentials remain excluded.

Preparation also attaches the six original reports, card witnesses and build
receipts, plus the 32 required settled screenshots, under fixed flat names in
`release/scenarios/online/`. It preserves the original bytes and existing Depot
limits. Distinct original screenshots may contain identical pixels. These
previews and their capture summary remain nonqualifying until the final strict
verification completes.

This integration does not qualify a target by itself. Actual guest execution,
full resource collection, measured caller budgets, independent reviews and
matching published assets are still required. Both source dependency references
now select published revision
`6294d742e3738fbf497fa2e4c7956f90b6b86e6d` (299 files), merged through
validation [PR #47](https://github.com/capz/AnimalTown.Validation/pull/47).
Its complete pull-request and push checks passed on Windows and Linux. The
combined default backend path passed 5,469 checks, four actual restarts and
unattended acceptance in 286.124 seconds under the existing 480-second limit.
The final composition also passed 34 producer, 19 guest-evidence and 28
publication/preview checks. Earlier integration and Windows test-path failures
remain recorded. These software results do not qualify a console or resource
bound. Source adoption `ac6dc42` retained the game, shared runtime and server
trees from `057a95e`; the separate Phase 3 work below changes the client.

## Phase 3 — Review and complete agreed gameplay

Cover POC-09–POC-12. Exercise the real console controls for owned placements,
review, offline conflicts, shopping, eligible jobs, portable earnings, cross-room
chat and resident text mail. Extend existing backend and fault fixtures for the
same actions. Verify retry/restart behavior, full pockets/mail/custody, preserved
drafts, committed review decisions and permanent purchases. Keep unsupported
guest actions rejected and preserve offline gameplay. Reuse approved screens.
Completed-job actions still need to distinguish rewards actually owed from
already delivered or absent rewards before this phase can close.
The People/chat moderation board was approved on 30 November 2026 and is stored
at `docs/concepts/online-poc/people-and-chat.svg`.

The software plan was shown before this implementation. Commits `f1be550` and
`a44cda3` retain each received chat message's 64-bit reliable cursor and validate
the complete chat payload before changing accepted history. The trailing-payload
regression fails against the preceding source and passes the correction. The
external chat suite passes 159 checks, including replay, ring eviction, selected
message stability and snapshot continuation.

The approved People flow is implemented through `f47fe4d`: live town on the left,
people and chat choices on the right, explicit mute/unmute, received-message
selection, Cancel-first report confirmation and confirmed report submission.
Person and message identities are copied; slot reuse cannot retarget an action.
Selection, pending commands and the bounded confirmed-mute cache belong to the
visit and survive reconnect. New visits do not assume an existing mute state.
Owner gate controls and Return home's original menu index remain available.
Both independent implementation reviews approved the changes. Both managed game
variants and exact SDK 392 whole online-game code emission passed. The compiled
metadata remains the checked-in development identity; this is compilation, not
PowerPC, Dolphin or physical execution.

Source composition `045284d` preserves that reviewed runtime and the published
Phase 2 references. Its explicitly labeled external managed test overlay passes
158 People-model checks, 159 chat-identity checks, 48 private gameplay-return
checks and 5,417 ordinary host checks. The gameplay-return foundation, validation
commit `5444e44`, accounts only for confirmed paid purchases and text-mail
stationery, rejects changed/repeated effects and protects all four private
profiles. Its Windows and Linux installers pass with all 302 file hashes verified.
It emits no public card witness and leaves Phase 2's unchanged-home oracle intact.
These Phase 3 tests are not yet adopted by the source's committed validation pin.

The dedicated external settlement fixture `6e23ce0` passed 52 real-backend checks
in 30.676 seconds on source `a44cda3`, including one acknowledged process restart.
It observes the original paid offer and successful command receipts, checks
mute/hidden-cursor/unmute delivery and the exact selected received-message report,
then retains purchase, mail and report IDs across the new writer epoch. The
actual staged settlement is independently decoded, published to the private
fixture card, reloaded and acknowledged exactly once. All four protected home
profiles remain correct. The two earlier fixture failures remain recorded; the
restart readiness wait reads the database clock and changes no production lease.
This is managed backend/card evidence, with no console or public card witness.

Actual controller capture of the People screens, the remaining agreed gameplay
cases, final console card verification and candidate publication remain open.
The previously flagged completed-job action work remains
for the user's handling. No new OpenAI block occurred in these software bundles.

## Phase 4 — Acceptance and candidate delivery

Cover POC-14 and POC-A01–POC-A14. Run the complete mixed-client matrix against
one reproducible candidate. Publish matching console/backend/tools artifacts and
their evidence through the required gate. Update the PoC/status/running docs
from measured results and provide a hardware acceptance record tied to the
candidate hashes. Record remaining physical tests honestly.

For each phase, show the technical plan before implementation, push completed
logical commits, and record the implementing commits and checks here. If an
OpenAI content/security block occurs, report the blocked action to the user;
do not silently remove or weaken the affected logic.
