# Title menu and dev config

The channel/build label has an 8-pixel server-status dot. Green means the
selected origin returned HTTP 200 from `/health` with `AnimalTown.Server` and
protocol 1 over verified HTTPS. Dark gray means checking, unavailable or an
offline build. The title checks anonymously in the background, retries every
30 seconds after completion, and cancels work when switching channels or
leaving the title. No account link or town data is needed or modified.

The lower-left title icons match the clock in town. In a local
town, the clock shows a house until the selected service is reachable, a globe
while connected, and an unplugged cord if the service stops responding.
The game carries a recent title result into town and checks `/health` on entry
and every 30 seconds after each response, including while the clock is hidden.
Online visits use the live session instead. Only the title checks for updates.
A small keyboard appears alongside when detected on ports 2–4.

After a successful health check, the title checks both cards again. It offers
**Restore save** without a town or **Link town** for an unlinked town.
Connection changes preserve focus on a surviving action. If an action
disappears, focus returns to the first row.

On disc, **Update** appears when a newer stable ISO is available. If the
selected server cannot report a newer version, the title checks GitHub's
compact `update.json` over HTTPS. This also works when the multiplayer service
is offline. A successful check for a current disc is cached for five minutes.
Failed checks retry after 30 seconds. Once confirmed, an update stays available
for the rest of the title session, even when switching channels. The updater
verifies the release again before downloading. Standalone apps update through
Dolphin Depot.

> The automated Dolphin capture commands in this document apply to the [archived source revision](https://github.com/capz/AnimalTown/tree/1a8c0b7dc9682544f0aae204a77c8fa7323941ae).

Startup mounts the disc, reads its runtime defaults, discovers the first usable
memory card (A, then B), and reads that card's independent `dev_config` and
`options` records. It applies saved video preferences, then runs the SDK/engine splash screens. `TitleScreen` owns
the original cream panel, approved Smalltown Forest logo, tagline, IPL menu font
and a procedural 64×64 mint dot texture. The
staggered dots repeat and drift diagonally at four pixels per second. It creates
no town, terrain, model, building or audio resources. Exiting the title trims
released splash/title texture pages immediately, then collects their managed
staging data before constructing the game; native model/terrain allocations do
not share the texture cache's budget.

The full-color logo includes the single right-hand acorn. Its 512×256 RGB5A3
texture replaces the generated monochrome wordmark and separate tree emblem.
It uses eight 128×128 atlas pages (256 KiB, half the previous wordmark's
residency), drawn with a white tint and preserved aspect ratio. The title fits
it into a 360×180 area above the tagline; profile selection and onboarding share
the same texture in a 128×64 header. The existing cream, mint and honey UI
colors remain in place. See the
[approved sources and native-format checks](../assets/textures/branding/README.md).

The title logo and menu buttons share a centered 360-pixel column. The cream
panel measures 432×384 with three entries, 432×424 with four and 432×464
with five. The group is centered vertically, with 36 pixels of side
padding and 24–25 pixels above and below. The 34-pixel menu pills have eight
pixels between them, and their labels use actual glyph bounds for centering.
Status messages expand the panel to 432×456 and move the group up to reserve
a 360×46 footer. Status text keeps its existing size, wraps into at most two
physical lines and retains 24 pixels of clearance from the bottom of the canvas.

The disc's `opening.bnr` and memory-card banner use the separately approved
96×32 Smalltown Forest artwork; the 32×32 save icon uses its single acorn.
BNR text is generated with the current version and commit. The US disc ships
BNR1, with a six-slot English BNR2 alternate available for PAL packaging.
The boot-header title and disc/save identifiers retain their existing
AnimalTown values for compatibility with the pinned updater and existing saves.

Start selects an unambiguous memory card automatically. When a choice is
needed, it opens the approved [memory-card chooser](memory-cards.md), reusing
the paper panel, IPL font and Gorditas heading without a logo. After card
selection or confirmation of temporary play, only the moving dot
background and a small hopping, blinking sprout in the bottom-right remain while
assets and the landscape load. No world, loading panel or debug overlays are
drawn during this transition. The animation uses simple UI geometry and retires
its native resources before the first gameplay scene needs them.

Start saves changed dev settings and loads the last complete town commit set.
A four-card villager picker follows the approved graphical mockup: original-model
portraits, a large selected-villager vignette, rounded name tabs, a honey focus
ring and silhouette/plus cards for empty slots. It appears before `TownGame` is
constructed or town assets load. Left/Right selects a card (Up/Down also work);
A selects a villager; B returns to the title. Empty slots open
[onboarding](onboarding.md) in the shared town: name and portrait screens precede
outdoor loading, then a real home preview and explicit **Save & begin** follow.
See [picker artwork and validation](villager-picker.md).
After identity selection, the dot background and sprout cover staged game
loading. See [shared town profiles](shared-town-profiles.md). A held confirmation button cannot accept the next game
screen because the controller edge was consumed by the title.

The title offers Start, Link town, Update (when available) and Options. Press Z three
times consecutively to toggle Debug configuration and the in-game debug entry/tab.
The visibility flag is stored in console preferences, defaults to hidden for new
or v1 records, and survives restart and town deletion. Other inputs interrupt the
sequence; holding Z does not repeat it. Hiding an open debug panel closes it and
preserves its settings, while navigation skips hidden rows and tabs.
Up/Down selects and A activates; START also activates the focused Start option.

**Link town** uses an existing save. New towns get their ID on the first save.
For an older town missing its ID, enter the town and use **Save & Quit**. With two readable towns, choose the home
card first. The game checks the selected town again after releasing the title
screen and before saving credentials. Scan the QR code or type the displayed
address and eight-digit code. Sign in or create an account on your phone,
verify the code and approve. Wait for the console to confirm the card save.
The code expires after five minutes. B cancels setup. Returning players use
their saved device credentials for the same town and service.

Options opens a cream modal with Video, Language and Data sections. Video offers
480p/576p resolution and Yes/No widescreen choices, aligned on the right of each
label. The underline marks the active output; Left/Right moves the candidate
highlight and A applies the choice immediately. B closes the panel and saves
changed preferences and the selected online channel to the selected card.
Language currently shows a disabled Coming soon entry. New console preferences
do not change boot timing until a progressive mode is explicitly selected.

Typography targets TV viewing at 480-line render height: menu/option labels are
about 26 pixels, section headings 28 pixels, and help/status text at least 22 pixels.
Panels and the erase confirmation provide room for the larger text; long status
messages wrap to two cached lines. Debug configuration uses six larger rows per
page. The existing IPL body font and Gorditas title atlas are reused.

Video follows the SDK VideoMode sample: `GraphicsDevice.ConfigureDisplay` runs
between frames, with an explicit progressive scan for resolution changes and
Auto/Auto for aspect-only changes so they retain timing and framebuffers.
Progressive requires a compatible cable and display. Rejected modes/allocation
failures preserve the active output and are not saved. Startup falls back to
boot output if a saved mode is unavailable; hold X during startup to bypass a
saved video mode when changing TVs. Reverting all edits before closing skips the write. The independent 16-byte options record is versioned,
checksummed and read back after writing. Save failures explicitly report that
the applied settings are session-only. Widescreen updates both drawing cameras
and their outdoor/interior culling frusta. The title centers and fits its fixed
composition in display-correct logical coordinates, retaining readable proportions
in either aspect. The dot backdrop and modal shade cover the full display.

In the in-game **Settings** menu, press A on **Ground texture** to switch
between 32x32 and 64x64 and save the choice to the memory card. The game uses
32x32 by default and loads only the selected outdoor ground size. Villager
textures start with a 64x64 limit, which **Debug / testing** can change.

Select **Delete town data** under Data. If both cards have town data, use
Up or Down to change slots. Cancel starts focused each time. Press B to go
back or choose Delete and press A to confirm. The game checks the card serial
again before removing the town, villagers, online credentials, travel records
and legacy copies. It preserves video and debug settings. Deletion works
offline and leaves the cloud copy available until it goes more than four
months without syncing. Keep your permanent town code for recovery.

Debug configuration opens a modal above the dimmed title. Inside it, Up/Down
selects a paged setting; A or Left/Right changes it; X resets the rim or
mip-distance slider. B (or START) saves changed settings and closes the modal. The record's memory-card title is `dev config`. Its versioned,
checksummed payload is separate from the town commit set and never increments a
town sequence. Missing/corrupt/unavailable settings use the disc defaults and
report a status; closing the modal retries writing changed settings. Starting/updating also
attempts to save edited settings.

**MEM1 optimizations** is the last entry in Debug configuration and the
in-game Testing tab. It starts On for new and existing cards. A or Left/Right
toggles the setting. Close the menu to save. The choice applies to new
building loads, fine texture requests and profiling captures. Loaded models
and captures already in progress keep their current format. The separate
debug record uses version 15 only when the option is Off. Enabling it again
restores the previous record format. See the [MEM1 guide](performance/mem1-lifetime-and-peak/README.md).

Persisted startup options cover frame/profile overlays, model/UV/batch/text
paths, rim lighting, cliff/water previews, runtime wait/clear flags,
rain/rough ocean/season, villager attention, rim strength, ground mipmaps,
distance and mip-level bands, frozen landscape motion and mesh recreation.
The mip-band switch sits beside the other ground controls and defaults off.
Dev-config version 5 uses the final reserved byte in the existing 40-byte record;
versions 1–4 still load with the new diagnostic disabled and retain strict checks
on their historical padding and checksum.
Teleport/debug-location actions remain actions rather than stored settings.
UI grain starts at 10% strength. **Texture-free trees** in the in-game
**Debug / testing** menu defaults to Off. Press A to apply and save the mode.
When enabled, trees use vertex color variation and release their shared
32×32 grain texture. The mode is stored in the separate dev config record.
The next row, **Texture-free buildings**, also defaults to Off and saves with A.
It loads vertex-colored cottages, shop and Koban parts, including interiors.
Painted details such as the Koban lettering become simplified surface colors.

God mode is available only in the in-game **Debug / testing** menu. It starts
off for every town session and is never written to the town save or dev config.
When enabled, **Give 10,000 acorns** credits the wallet up to its 99,999 limit,
and Catalog entries immediately give any item, including unowned/non-store
items, to a free pocket. Shop purchases, backpack upgrades, relocation and loan
repayments waive their charges. House/garden construction can bypass an existing
loan without adding new debt; existing debt is retained. Pocket capacity, plot
validation, upgrade tiers and overnight construction timing still apply.
Turning God mode off restores normal costs and Catalog ownership/delivery rules.
Granted money, items and upgrades remain ordinary game data if manually saved;
returning to the title or restarting always disables the mode itself.

Selecting **Update** draws “Starting updater...” in the updater layout into
both display buffers. The title releases its network client, graphics, cached
textures and the shared UI grain texture before the launcher reserves contiguous
native memory. The last frame stays visible during staging. The updater handles
the footer controls once it starts. On launch failure, the title recreates the
grain texture and selects **Update** for retry.

Update chainloads `dvd:/animal-town-updater.dol` when packaged, or falls back to
`gcloader:/animal-town-updater.dol`. The embedded DOL is staged before the game
touches GC Loader storage. The title passes the updater path, version-three
protocol marker and running build version as three arguments. No installation
mapping or physical boot-image path is needed. Missing updater media leaves
the title usable with an error.

The standalone [updater repository](https://github.com/capz/AnimalTown.Updater)
documents direct GC Loader SD setup, BBA networking and embedded HTTPS trust.
New images collect fresh entropy on the console and need no PC provisioning;
the GameCube clock must be set accurately. The updater owns stable-image
discovery, release checking, streaming verification,
and retirement of the selected old image. The new image keeps its published
filename in the selected directory. GC Loader's hardware mapping switches to
the verified image, and its physical boot-header readback must match before
the selected old file is deleted. Swiss is discovered by verified contents among
root-level DOLs, with the newest recognized official revision selected. A staged
Swiss helper autoloads the new image
after the updater exits successfully.
Failures keep the stopped phase and operation visible with available exception,
path and native-result details. See [packaging and setup](updater-build.md).
Memory-card town data is not modified by an update. Physical storage/network
and Swiss relaunch remain subject to hardware validation.

For Dolphin validation, build `build/Dockerfile.dolphin` and provide at least
`--shm-size=512m`. Run `tools/iso-smoke.py DISC OUTPUT --title-menu` to exercise
title/modal navigation, dot motion and distinct sprout poses before
the game appears. `--title-config` checks the modal after reboot using a copied
`OUTPUT/MemoryCardA.USA.raw`; `--title-update` captures the updater handoff.
The checks wait for visible title/modal states around memory-card operations
rather than assuming software emulation advances at wall-clock speed.
`--title-options --component-cable` uses a disposable populated card to exercise
480p/576p, immediate writes, aspect-only timing preservation, both cancellation
paths and whole-town deletion. `--title-options-load --component-cable` checks
the copied card after reboot; `--title-options-unsupported` verifies that rejected
progressive output does not write settings. These checks do not establish
physical TV/cable compatibility or power-loss behavior on a real card.

For a focused logo check, run `tools/iso-smoke.py DISC OUTPUT --title-logo`.
It captures the title, villager picker and naming screen from a real Dolphin
run, cancels back to the title twice, and checks the native logo dimensions and
resident bytes, visible artwork colors, unchanged committed town state and
absence of gameplay startup or runtime asset errors. It also checks the fitted
panel with Debug hidden and visible, opens and closes the Debug modal, and
captures the expanded panel used for status messages. Release CI runs this
scenario when the branding, shared headers or capture path changes, and keeps
the original screenshots with the release for PR review.
