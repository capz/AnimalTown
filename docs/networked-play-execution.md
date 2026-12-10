# Networked play execution and evidence

The current scope is [the agreed online PoC](online-play-poc.md), which takes
precedence over the older P0–P7 networking brief. Preserve its current hosted
tools, NPC visits and approved UI alongside the one-local-player/two-guest
capacity. Cloned-card merging, online mail attachments, peer hosting and NAT
traversal remain outside that agreement.

This execution record separates implementation from evidence. PR #176 already
contains the core PoC services and console flows. Completing a phase means
closing its integration gaps and recording the actual candidate results.
Physical DOL-015 results require measurements supplied from physical hardware;
emulator and host results cannot stand in for them.

Current CI uses the host, native, backend and package checks from main.
The Dolphin runs and qualification gates below document earlier candidates.
Their historical harness revisions remain in AnimalTown.Validation; the current
external payload is reconciled separately below.
Physical GameCube qualification remains pending.

## Current reconciliation against main `00d7bb6`

PR [#176](https://github.com/capz/AnimalTown/pull/176) merged as `ba96c8f`, and
PR [#181](https://github.com/capz/AnimalTown/pull/181) merged as `d9cf1a4`.
The later main includes online completion in
[#192](https://github.com/capz/AnimalTown/pull/192) and interrupted-review recovery
in [#196](https://github.com/capz/AnimalTown/pull/196). The earlier candidate
failures below remain historical evidence; they do not describe the current
merge state. Current main's expanded tools, NPCs, review recovery, authoritative
mute loading and disabled-by-default online builds remain authoritative.
The named-tunnel hosting follow-up in
[#195](https://github.com/capz/AnimalTown/pull/195) is also preserved, with its
updated launcher checks copied byte-for-byte into the external payload.

The follow-up implementation and review plan is:

1. Reconcile all current tests and diagnostic readers into the external harness
   without dropping newer coverage. Install and verify the source-pinned payload
   at each actual check/build entry point. Empty check selections remain offline.
2. Reject trailing chat bytes before mutating received-message state. Retain the
   selected People participant/message and original command across reconnect,
   including authoritative mute-list changes and matched command receipts.
3. Restore the explicit six-case guest-evidence input at final resource
   publication. Keep private preparation optional and ordinary offline packaging
   unchanged. A missing or failed guest case cannot establish acceptance.
4. Publish and pin the reviewed harness, then use a separate development request
   to capture the approved People screens through the existing owner fixture.
   Bind exact source/main/harness/build identities; retain clean-exit and raw-card
   checks. Screenshots alone never establish gameplay or release qualification.
5. Complete each phase's remaining exact-candidate target scenarios and review
   their evidence before closing that phase. Physical DOL-015 timing, memory and
   transport acceptance still requires results from the user's hardware.

Reviewed production components are `8d927ad` (chat parse ordering), `336c123`
(People reconnect context), `98d18de` (current-test extraction) and `a11c478`
(actual-entry-point validation). The combined source `f5ce794` passed managed
online/offline builds and complete SDK 392 C emission. The current external
candidate passed 83 focused context checks and 5,249 ordinary online checks;
the unchanged server/chat scope also passed 52 real-database checks with an
actual backend restart. These are host/compiler results, not console execution.
Validation [PR #53](https://github.com/capz/AnimalTown.Validation/pull/53) published
revision `22b0e07ea810d42b0a768e373adce3265b8d2ef0` after all four Windows/Linux
push and PR jobs passed for reviewed head `e02bea2`. Its published tree matches
that head and contains 315 verified payload files.
Earlier Windows CI exposed a checksum newline conversion; the writer now emits
canonical ASCII bytes and the strict 65-byte reader remains unchanged.

The composed payload passed actual source-pinned installation and final hash
verification, 84 publisher/dispatch, 52 target-entry, 6 controller, 11 exporter,
34 recording-report, 19 guest and 28 resource-publication checks. One encoder
capability case skipped in the builder; the separate existing PNG encoder check
passed. Source commit `989a610` makes the 24 bundle and 12 coupled publisher
checks mandatory through the existing selected group or its named policy
fallback. Both real paths passed; forced publisher failures failed both paths,
and the selected-group fallback skipped without duplicate test execution.

Source PR #197 then exposed two fixture-only integration failures: unattended
visit and resident-review setup exhausted the unchanged 90-request service
window and did not honor its HTTP 429 `Retry-After` response. Fresh imports
proved the original save bytes valid; isolated preloaded requests reproduced
the refusal. Validation
[PR #54](https://github.com/capz/AnimalTown.Validation/pull/54) reuses the actual
production retry policy in those two fixtures only: one raw numeric 1–60 second
header, at most two waits, identical request bytes/identity and cancellation.
The 15/20-second send bounds, earlier 480-second aggregate deadline, actual
65-second owner absence, service limits and domain/SQL/reward assertions remain.

This source now pins the published follow-up
`3b35f7bee4e08ff8f3282e75f33dbe44decd3e24` through its single owning
`validation.lock.json`. All four Windows/Linux push/PR jobs passed for reviewed
head `9d1c06e`, whose tree equals the published 317-file payload. A fresh normal
source clone with only its explicit test pin changed installed and finally
verified all 317 files. SDK 10.0.404 compilation, 53 retry and 5,302 ordinary
checks passed. Resident review passed 128 checks with real service backoff;
the complete 5,797-check backend sequence passed in 325.218 seconds within the
unchanged 480-second bound, including the actual 65-second absence. These are
managed/backend results and do not establish console or physical acceptance.

After the source integration checks pass, run the exact-identity development
People owner capture first. Review its eight original screens and require its
existing transport, three-human, return, clean-exit and private-card checks.
Then run one changed-source dense resource pilot with the same adopted source
and harness. Current main already corrected the ten-species startup mask; this
justifies testing changed source without establishing the old failure's cause.
Keep the full measurement plan, resource budgets and physical acceptance open.

The first development resource pilot failed during startup admission before
either measured online role began. Its bounded evidence does not identify a
memory/allocator cause, establish a full-run budget or close any target gate.
Do not repeat that unchanged pilot or enlarge its limits on this evidence.

Dockerfile and additional diagnostic-script work remain set aside. The excluded
low-level adapter regression remains untouched. Report any actual OpenAI block
with the blocked action rather than silently deleting or weakening that logic.

## Historical merge prerequisites and candidate evidence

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
Windows/Linux checks and independent review. Candidate `20ae4d7` pins
`5678a0b8aa31029fd18d9136d98c5d1a91affc6c` in its dependency lock and reusable
online workflow.
The exact integrated candidate still requires its complete target pipeline,
clean shutdown, independent final card verification and matching publication
before merging #181.

Pairing failure privacy checks also passed Windows and Linux CI in validation
[PR #40](https://github.com/capz/AnimalTown.Validation/pull/40).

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
addresses, headers, bodies and credentials are never included. The request retry and card-write paths are unchanged.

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
Phase 1 source pins published revision
`4392fe8ea1b96edd7bf23d2779b146f6609ffaa8` in both dependency references and
ignores its two materialized pilot helpers. Run the complete native
compatibility gate on this source before requesting the pilot.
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
post-packaging publication guard are still pending.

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
This phase is not yet complete.

## Phase 2 — Visits, rooms and safe return

Cover POC-04–POC-08. Extend the current owner-only emulator fixture so the actual
console also visits a different town. Verify separate home/destination identities,
one local plus two guests, supported room controls, unattended continuation,
admission/removal/closure, fenced reconnect, and publication/reload of the
correct home card. Retain recipient privacy, writer fences and exactly-once
settlement. Fix production failures exposed by these integrated scenarios.

## Phase 3 — Review and complete agreed gameplay

Cover POC-09–POC-12. Exercise the real console controls for owned placements,
review, offline conflicts, shopping, eligible jobs, portable earnings, cross-room
chat and resident text mail. Extend existing backend and fault fixtures for the
same actions. Verify retry/restart behavior, full pockets/mail/custody, preserved
drafts, committed review decisions and permanent purchases. Keep unsupported
guest actions rejected and preserve offline gameplay. Reuse approved screens.
Completed-job actions must demonstrate that rewards actually owed remain
distinct from already delivered or absent rewards before this phase can close.
Preserve the current main implementation; earlier candidate failures are not
evidence that the newer implementation has the same defect.
The People/chat moderation board was approved on 30 November 2026 and is stored
at `docs/concepts/online-poc/people-and-chat.svg`.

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

## Resource publication guest inputs

Resource publication requires `-ResourceInputs` and `-GuestInputs` for the same
source, main snapshot, pinned harness and ISO. The guest catalog contains all
three console guest modes in both card slots. The checked immutable artifact's
restore operation supplies `guest_inputs` to the publication workflow; callers
must also pass `--guest-inputs` to the existing external export operation.

Private `-PrepareOnly` preparation may omit guest inputs. When supplied, it adds
the nonqualifying guest summary, eighteen declared original JSON files and
thirty-two original settled PNG previews before the final Depot and receipt.
Only actual strict verification can accept the final immutable package.
The coupled source-publisher regressions run with the existing release-bundle
check group, or its policy fallback when that group is not selected.

`build-linux -PrepareResources` remains the explicit preparation opt-in.
Ordinary offline package/publication and the disabled-by-default `-OnlinePlay`
switch retain their current behavior. No full-collection timing or storage
bounds are selected here, and development captures do not establish hardware
qualification.
