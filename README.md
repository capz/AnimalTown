# AnimalTown

**Smalltown Forest** is a playable GameCube village-life game in active development.
AnimalTown is the source repository and release package name. The game is written in C#
using [Hypercube](https://github.com/capz/hypercube-engine) and
[DolphinDotNet](https://github.com/capz/DolphinDotNet).

## Download and play

Get the [latest stable release](https://github.com/capz/AnimalTown/releases/latest).

| Download | How to use it |
| --- | --- |
| `AnimalTown-VERSION.nkit.iso` | Boot the image in Dolphin or load it with Swiss or GC Loader. |
| `AnimalTown-VERSION-depot.zip` | Extract `Games/` to the root of your SD device and launch `Games/AnimalTown/default.dol`. Keep the app files together. |

Documented standalone setups use SD2SP2 with a memory card in either slot, or a Slot B SD
Gecko with a memory card in Slot A. Physical device and launcher qualification is still
open. [Standalone app guide](docs/depot-release.md) ·
[NKit image guide](docs/nkit-images.md)

Each release also includes a .NET 10 server ZIP, a compiled-tools ZIP, and the `update.json`
feed for the updater. Checksums and validation reports are in `release/` inside the Depot
ZIP. Clone the repository for the full source. GitHub’s automatic source archives contain
only this README. [Release packaging](docs/depot-release.md)

## Life in town

- Name your town at the Koban, choose a residence card photo from ten playable
  species, and pick a home. Up to four residents can share the town. Each profile keeps its own inventory, Bells, mail, jobs, and
  progress. [Onboarding](docs/onboarding.md) ·
  [Shared town profiles](docs/shared-town-profiles.md) ·
  [Villager assets](docs/villager-assets.md)
- Explore a seeded **128 × 120** town with rivers, bridges, ponds, cliffs and ramps. The
  console clock drives seasons and daily changes. Villagers have their own homes and
  routines. [Town generation](docs/town-generation.md) ·
  [Town dimensions](docs/town-size.md) · [Building interiors](docs/building-interiors.md)
- Fish, catch bugs, dig, plant, and furnish your home and garden. Buy from rotating shop
  stock, list items for sale, and take on villager errands.
  [Tools and Backpack](docs/gamecube-tools.md) · [Town shop](docs/town-shop.md)
- Visit a distinct town on a second memory card. NPCs can independently visit other towns,
  choose whether to stay, and return on their own schedule. Their simulated purchases and
  gifts use their own Bells and belongings.
  [Autonomous NPC visits](docs/npc-villager-visits.md)

Move with the stick or D-pad. **A** interacts or confirms, **B** runs or cancels, **X**
opens the Backpack, **Y** opens the map, **Z** equips a tool, and **Start** opens Settings.
Use **L/R** to change tabs. Indoors, the C-stick turns the camera and **L** recenters it.
[Title and controls](docs/title-menu.md) · [Building interiors](docs/building-interiors.md)

### Saving

Use **Start → Settings → Save Now** for ordinary town progress, or **Save & Quit** to return
to the title. **Play without saving** starts a temporary town. A new archive needs
**34 free memory-card blocks** and one directory entry.
[Memory-card selection](docs/memory-cards.md)

Town, houses, shop, and individual villager data are saved as separate records in the
selected card’s archive. Incremental saves write changed records with readback and recovery
copies. Video options and debug preferences are stored separately from town progress.
[Incremental saves](docs/incremental-saves.md)

Older 160 × 160 towns and saves without explicit dimensions require a new town. AnimalTown
preserves those files when it rejects them on load. [Save compatibility](docs/town-size.md)

## Experimental online play

The NKit ISO and standalone Depot app both include online play. CI exercises the
hosted HTTPS and WebSocket route. Manual Dolphin runs have exercised guest tools, saved-card
return, and title-screen connectivity. Physical Nintendo DOL-015 reconnect, memory, and
frame-time qualification is still open.
[Online play scope and test gates](docs/online-play-poc.md) ·
[Networked play development](docs/networked-play-execution.md)

- **Visits.** Open your gate to mutual friends and visitors with a postcard from your town.
  At home, check the pinboard for your four newest postcards. Choose **Visit** to save
  and fly to the town on a card. Two guest slots are shared by human and NPC
  visitors. An open town can receive guests while the owner’s console is off if the backend
  and tunnel stay online. NPCs travel autonomously and have no home in the visited town. The
  server simulates their purchases and gifts only while a human player is in the
  destination. [Visit rules](docs/npc-villager-visits.md) ·
  [Online play scope](docs/online-play-poc.md)
- **Returning home.** Press **A** at the helicopter to fly home and keep playing.
  **Start → Settings → Save & Quit** saves your progress and returns to the title.
  Your next game starts at home. While online, **Z** opens online controls and **R** opens chat.
- **Guest play.** Shop, do eligible jobs, chat, and send text mail to residents of the
  visited town. Equip tools from your regular Backpack when a playable resident of the host
  town has unlocked them. Guests can plant, dig, and collect finds. The host reviews tree
  and plant removals in a town preview, and eligible finds and earnings return on the
  guest’s card. Manage friends and blocks in-game. Use the People menu to mute players or
  report a received chat message. [Online play scope](docs/online-play-poc.md)
- **Linking and recovery.** An online town is bound to its memory card. With a different
  card, you can continue offline or explicitly confirm replacing the hosted copy once
  pending activity has settled. The town identity and link code are preserved through
  replacement. [Memory-card binding change](https://github.com/capz/AnimalTown/pull/207)

New cards default to **Prod**. To use the Azure development server, open
**Options → Online channel**, choose **Staging** and press **A**. Use a separate card for
staging to keep existing online links and pending returns on their original service. The
title shows the selected channel and exact build, with a green connectivity dot after a
verified health response. Azure staging uses `https://animaltown-dev.dolphindotnet.dev`
during its configured test window. [Staging setup](docs/azure-testing.md) ·
[Title connectivity check](https://github.com/capz/AnimalTown/pull/206)

## Build and develop

The [Linux build image](docs/linux-build.md) packages the game, backend, and tools with the
same pinned toolchain used by CI. For a local build with Git, PowerShell 7, .NET 8 and 10,
and Docker running Linux containers, use:

```powershell
./tools/build-game.ps1
./tools/build-server.ps1
```

Console outputs are `out/AnimalTown-<version>.nkit.iso` and
`out/AnimalTown-<version>-depot.zip`. The server uses ASP.NET Core and PostgreSQL. For the
disposable local stack or a persistent Cloudflare tunnel, follow the
[online backend guide](docs/online-poc-running.md). The compiled server bundle includes the
hosting scripts.

### Validation and releases

```powershell
./tools/restore-validation.ps1
./tools/test-changes.ps1 -BaseRef origin/main
```

`validation.lock.json` pins the separate
[AnimalTown.Validation](https://github.com/capz/AnimalTown.Validation) harness. Use
`-PlanOnly` to inspect the selected checks. The release workflow runs
**Tests → Build → Release**, packages the verified console binaries with the matching
backend and tools, and publishes them to GitHub Releases. Main releases advance the minor
version per merged PR. Development builds use the current main version plus the feature
commit hash. [Change validation](docs/change-validation.md) ·
[Versioning](docs/versioning.md)

### Current development

- **Console performance.** Current work targets terrain preparation, winter movement, and
  model loading within GameCube memory budgets. Villager texture maps are capped at 128 ×
  128, and generated low-poly trees are used at runtime. The coarse-first texture experiment
  is disabled while its memory and frame-time gates remain open.
  [Winter movement](docs/winter-movement-preparation.md) ·
  [Villager assets](docs/villager-assets.md) ·
  [Model texture experiment](docs/model-texture-streaming.md)
- **Online qualification.** The hosted visit and return flow is included in console releases. Remaining work includes exact-candidate multiplayer captures and physical
  broadband adapter and performance testing.
  [Acceptance plan](docs/networked-play-execution.md) ·
  [Online play backlog](docs/online-play-poc.md)

See the [design brief](design-doc.md), [technical design](docs/technical-design.md), and
[terrain authoring guide](docs/terrain-authoring.md) for a deeper look at the project.
