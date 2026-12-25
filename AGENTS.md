# Build delivery

Use incremental `major.minor.patch` main versions; see `docs/versioning.md`.
The frozen baseline is `0.11.38` at `7e3dd9599709f553d13d538a320a13f3d410e861`;
each PR merged to main increments minor once and resets patch to zero,
regardless of title, merge method or implementation commit count. Major
and the baseline only change at the user's explicit request. PR builds use the
current main numeric version plus `+<12-character feature-head hash>`. Preserve
the same source/main snapshot for console, backend and release packaging.
Conventional PR titles remain useful descriptions but never determine versions.

After implementing a user request, append a `requestSummaries` entry to
`version.json` with a unique ID and exactly four lines. Use the first line
for the short player-facing change. The release combines the first lines of
that version's new entries into the updater summary.

Publish build artifacts in GitHub Releases, not only as local output paths or
temporary Actions artifacts. Use `tools/publish-release.ps1` after clean game and
backend builds of the same commit. The main-branch release workflow does this
automatically after its checks pass.

Every console build must deliver the compact bootable NKit ISO and the
standalone `AnimalTown-VERSION-depot.zip` SD app, built from the same source,
version and cooked assets. Both retain title, commit identity, launcher/disc
banner and memory-card save artwork. The app ZIP must contain the real
`Games/AnimalTown/default.dol` and a validated, explicit runtime payload; it must
boot without an AnimalTown disc. See `docs/depot-release.md`. Full-size source and
round-trip ISOs are temporary conversion files and must be deleted after
verification, including on failure. Publish the NKit ISO directly, without a ZIP
wrapper, alongside the app, backend and compiled-tools ZIPs and the compact
`update.json` release feed. Other assets must be ZIP or ISO files. Put revision
manifests, SHA-256 checksums, banners, updater documentation
and validation captures under `release/` inside the single `-depot.zip`, outside
the installed `Games/AnimalTown/` payload. Do not publish source or authoring kits;
automatic GitHub source archives must remain README-only through export-ignore.
Keep development
builds marked as prereleases and report hardware validation honestly.

# Importing music

When the user supplies music, run the companion app for each source before
committing. Read the attachment in place or use an ignored temporary path.
Run `dotnet run -c Release --project tools/AnimalTown.Music -- INPUT assets/music/track-name.atm`
with a descriptive lowercase name. Use `--replace` only for requested replacements.
Preserve embedded ADX markers. For an Audacity region export or a separate
JSON definition use `--loops PATH` and select the requested region with
`--loop NAME`. If multiple regions have no default and the user hasn't
chosen one, ask which to use. Check the printed frame interval before packing.
Run `dotnet run -c Release --project tools/AnimalTown.Tools -- music .`
to check the bank. Commit only the converted `.atm` tracks. Never commit original
recordings, label files, loop sidecars, intermediate audio, test loops or the generated bank. See
`docs/music.md` for rates, size limits and playback modes.

# World art

The user has now explicitly authorized generated low-poly trees for performance,
superseding the previous supplied-model-only restriction. Use shared generated
deciduous/palm/pine meshes; keep original tree GLBs as reference but do not load
or package them in the active game. Preserve tree collision, planting and radial
world parenting. Keep geometry bounded and reuse native indexed buffers.

World asset requests must stay within GameCube/3DS-era Animal Crossing types:
natural ramps, river/pond/shore banks, cliffs, waterfalls and bridges, with original
designs. See `docs/world-asset-requests.md`; do not introduce New Horizons-only
terraforming or placeable incline-kit scope.

# Change validation

Use `tools/test-changes.ps1` for local validation; `-PlanOnly` shows the selected
checks. Run only suites and emulator scenarios relevant to the change. Broaden
coverage for related failures, unknown dependencies, or validation/build-gate
changes, rather than routinely repeating all tests. See `docs/change-validation.md`.
Docs/concept-art-only changes need no console build. When a release is built,
the same-commit ISO/backend delivery requirements above still apply.

# Online development

When starting the backend for a game client in Codex, run `tools/online-poc.ps1`
on the Docker test instance with the named Cloudflare Tunnel at
`animaltown.dolphindotnet.dev`. Use the instance's `ONLINE_POC_TUNNEL_TOKEN`
secret. Run only one test stack against this hostname at a time. Use the printed
HTTPS origin for pairing and keep the connector running for the test session.
Backend-only checks can use a disposable loopback service. See
`docs/online-poc-running.md` for connector setup.
