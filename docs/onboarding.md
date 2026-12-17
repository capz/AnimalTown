# New-villager onboarding

Choose **Start** and an empty slot on the [villager picker](villager-picker.md)
to meet the officer at the Koban. The pug and lioness alternate at 6 AM,
following the same [duty roster](koban-lost-and-found.md) as Lost and Found.
Only a new town asks for a destination.
Residents joining an existing town go straight from their name to the photo
picker, even when all previous residents were [deleted](villager-deletion.md).
Residents with homes continue directly to gameplay.

## Screens and controls

| Screen | Controls and behavior |
| --- | --- |
| What's your name? | Move with the stick or D-pad. A types, X erases and START accepts. B opens the exit confirmation. |
| Where are you headed? | Enter the name of the new town with the same keyboard. B returns to the player name. Each keyboard keeps its text and cursor. |
| But that's THIS town! | The officer repeats the destination. A or START continues to the photo picker. B returns to the destination. |
| Choose your photo | Browse ten species with the stick or D-pad. The row wraps across two pages. A or START chooses the displayed portrait and species. B returns to the last keyboard. |
| Residence card handoff | Check the photo, resident and town on the finished card. A or START continues to house placement. B returns to the photos. |
| Find your little corner | Move around town with the cottage and its 15×13 garden boundary. Green means a valid plot. Red and Hearth's explanation describe an invalid one. A chooses a valid spot. B returns to the photos. |
| Ready to put down roots? | Review the name, species and town. A activates **Save & begin**. B returns to the home preview. When founding a town, X opens **Daylight location** settings. |

Both keyboards accept up to 16 letters, digits, spaces and `. ! ?`. They
capitalize the first letter of each word, trim outer spaces on acceptance and
reject blank names. The residence card previews the selected species using the
same portrait as the profile picker.

The home preview uses the ordinary resident cottage model and materials, with an
opaque, bounded border around the garden reserve. It shares the gameplay world
renderer rather than constructing a second miniature town. Placement checks
level grass, water/coastal cells, other reserved home plots and cottage/doorway
obstacles. Existing landscape and homes remain visible. The preview never
terraforms, clears objects or changes another resident's home.

From the name screen, B opens **Leave this new villager?** with **Keep editing**
focused. Left/Up selects Keep editing; Right/Down selects Discard; A/START
confirms; B resumes editing. Discard returns to the title and restores the town
snapshot from before onboarding, including after visiting the outdoor preview.

## Draft and explicit save

`OnboardingDraft` owns a private candidate and encoded baseline until the final
save. Identity, destination and home edits affect that candidate. It shares existing terrain
read-only and never regenerates a saved town. The interview, photo selection, plot
preview, back navigation, review and discard do not write the town to the card.

**Save & begin** mounts the selected card and uses the existing complete-bank save and
readback verification. Before publishing, it reloads the mounted card and checks
that the saved town still matches the baseline. A changed/swapped town or missing
required save is refused. An interrupted attempt that already committed the
same candidate can be recognized safely on retry. For a first-ever save without
a committed bank, retry requires an authoritative directory listing and exact
byte matches for every existing town file against this draft's previous attempt;
foreign, torn or unreadable records are refused. That temporary attempted
snapshot is also released on commit/discard. Save failure retains the
choices and shows a retry message; with saving enabled, gameplay begins only after a verified commit.
After that first explicit save, the normal **Settings → Save now** action remains
the way to save subsequent progress. Gameplay does not add an automatic save.

Other residents' personal records, home plots, possessions, progression and the
shared terrain are preserved. Named towns use combined snapshot version 17
and split town record version 13. The destination belongs to the town and
survives profile changes, deletion and reload. Older saves keep the original
name derived from the map seed. Public town views carry the town name while
postcard scenery continues to omit personal details.

If **Play without saving** was chosen at Start, onboarding creates a temporary
town. The review action says **Start playing** and warns that progress lasts
until leaving. It validates the same name, appearance and home requirements,
then releases the draft without opening a card, publishing records or advancing
the save sequence. **Save now**, option/debug persistence and deletion cannot
write to either card in this mode. Restart to select a card for a
new session; temporary progress is not transferred to it.

## Resource lifetime

One `OnboardingUi` owns the officer, Koban interior and both keyboard layouts.
The officer uses the full model with the 64px and 128px texture levels loaded
before the interview. The photo picker holds at most six model-derived portraits
and releases the old page before loading the next. The handoff reuses the card
and selected portrait. No portrait loading happens inside a render frame.

The counter is released before outdoor placement. Visible actors in this
preview request full geometry, full animation rate and 128px textures. Review
loads only the chosen portrait after the outdoor renderer has been released.

Disposal releases every view's portraits, wordmark, font leases, background
texture and Draw2D buffers, clears managed layout references and trims unused
texture pages. The complete preview renderer is disposed before opening look
selection or review. This releases its actors/models, terrain, buildings,
shadows, audio and UI; collection runs after that renderer's scope unwinds.
There is never a full town resident alongside the image-based setup screens.

Returning from review or identity loads the outdoor preview again at the same
plot cursor. After **Save & begin**, review and the draft's encoded baseline and
attempted-save snapshot are released before the gameplay renderer loads. These
loading transitions keep resource lifetimes within GameCube MEM1. Gameplay
retains only its own fonts, renderer and other resources it actually uses.

After the setup/save stack unwinds, the runtime trims unused pages and collects
retired managed/native data before the first gameplay frame. A hard invariant
requires zero live onboarding views, no session draft and zero cached source
bytes for picker portraits or the wordmark. Failure stops the transition instead
of silently retaining setup resources. Successful cleanup logs
`ANIMALTOWN ONBOARDING RELEASED` with the current native allocation count.

## Validation

Run `tools/test-changes.ps1` for the affected managed, save and native checks,
then build the console normally. In the [Dolphin container](../README.md#checks),
run against a disposable card/output directory:

```sh
python3 tools/iso-smoke.py out/AnimalTown-VERSION.nkit.iso out/smoke-onboarding --onboarding
```

The smoke waits for the officer, photo picker, plot, review and world screens. It exercises
both blank answers, default Keep editing, interview and photo back paths,
discard after outdoor loading, review/back, idle review, explicit saving and
idle gameplay. It compares card bytes before Save & begin, verifies the committed
name, town, species and home, and writes screenshots plus `onboarding.json`. Reaching the
gameplay screenshot also passes the runtime cleanup invariant.

For an additional resident, use a disposable fixture card with an unused slot
and pass `--profile-slot N` (zero-based, 0–3). The scenario checks that every
other profile's full payload/home and the terrain hash remain unchanged. Fixture
records can be converted to a raw test card with
`tools/profile-card-fixture.py`; never use a personal save as the test output.
Inspect the captures at native resolution for portrait cropping, focus, text and
the real home boundary. These commands describe validation coverage, not a claim
that a particular build has passed it. Physical GameCube/card testing remains
outstanding.
