# External validation dependency

Tests, save fixtures, Dolphin automation and its diagnostic image live in
[AnimalTown.Validation](https://github.com/capz/AnimalTown.Validation). Production
game/server code, hosting, native probe hooks, build tools, validation selection
and publishing stay here.

`validation.lock.json` pins the harness commit. `tools/restore-validation.ps1`
fetches that exact public revision and verifies its manifest before placing its
files in ignored source-relative paths. The source-relative layout lets the
existing projects compile this checkout's real game/server code and lets native
fixtures use the exact SDK and cooked assets. Materialized files are dependencies,
not a second maintained copy. Existing `tools/test-changes.ps1` and build entry
points restore automatically; direct fixture commands need an explicit restore.

The release action is a small adapter to the pinned harness. The online workflow
also uses the same immutable harness revision. Every lock update selects full
validation; update the workflow reference and lock together after the harness
commit is published. Tests can evolve in their own PRs, followed by an explicit
AnimalTown pin update.

The required `pipeline` check rejects missing, skipped, cancelled
or failed required jobs. Online selection may explicitly omit irrelevant suites;
selected suites must succeed. Publication remains downstream of online and
candidate validation. Existing card/hash/journal, ISO identity and prepared
release checksum checks remain enforced. The Depot evidence records both the
source commit and harness commit in `validation-harness.json`.

The aggregate retains the existing `pipeline` check name, so branch protection
also recognizes workflows on older PRs during the migration. The build/test/
publish job is named `candidate`; the aggregate explicitly evaluates its result.

This migration preserves the outstanding physical GameCube and clean Dolphin
shutdown qualification requirements. Moving diagnostics does not resolve an
emulator crash or change any service's usage policies.
