# Villager eyes

## Set a model's eyes in TexelDolphin

1. Open a villager GLB in TexelDolphin, select **Eyes** and choose the matching face fit. Preview the styles and blink, reposition the eyes, and order the approved list. The first entry is the default. Save the editable project and export a DolphinDotNet model.
2. From the AnimalTown checkout, run `dotnet run --project tools/AnimalTown.Tools -c Release -- model-eyes . /path/to/Wolf_LOD0.dndmodel`. The command extracts the validated 96-byte profile into `assets/models/villagers/eyes/wolf.eyes`. Its target comes from the embedded fit, so the export filename can vary. Include the small profile in your asset changes. The path is optional for every appearance.
3. Build the game normally. The cooker maps attachment names onto the normalized game skeleton, preserves the profile during geometric reduction and texture streaming, and includes it in each runtime `.dndmodel`. This imports only the placement and preset policy. The existing game mesh, animation preparation, winding and mip chain stay intact. To restore a stock appearance, remove its `.eyes` file and rebuild.

The in-town renderer reads the embedded record once per appearance. For the selected player this happens before startup discards the original model package. The instance supplies the bind pose before animation starts. An approved choice wins. Missing and disallowed choices use the first approved preset. Current saves have no separate eye preference, so the first entry determines the look. Models without a record use their original study preset and fit. The selected style controls iris color, lashes and resting eyelid position, including the capybara's peek. A custom placement can differ between the two eyes. The standalone study remains unrestricted for comparing presets.

The optional big-endian ATEY v1 record follows the six aligned model sections. It includes a host ID, ordered appearance IDs, left and right center, depth and size in thousandths of bind height, surface fit, fur cover and one or two joints. The final four bytes hold an FNV-1a checksum of the first 92 bytes. A damaged or mismatched authoring record fails the build. Run `dotnet run --project tools/AnimalTown.EyeStudyChecks -c Release` and the tools' `model-mips-check` to exercise geometry, gaze and profile preservation.

## In town

Villagers wear the eye shape and iris color for their current appearance.
This includes the player, NPCs, visitors, online players and the debug
appearance swaps. Each actor glances at the nearest other villager sharing
the same space. The target must be within 80 degrees of straight ahead on
either side. If the nearest villager is behind the viewer or outside the
cone, the pupils return to center. There is no distance cutoff. A villager
outside the camera view can still attract a glance.

![Dolphin captures of the tiger looking left, centering its eyes, and looking right](concepts/villager-eyes/dolphin-attention.png)

In this two-villager test scene the penguin stands 75 degrees from the
tiger's forward direction. Narrowing the field to 30 degrees on each side
returns the tiger's gaze to center without turning its head.

Press Z three times, then open **Start → Settings → Debug / testing**.
Press Up from the first row to reach **Villager attention FOV**. Left and
Right adjust it by one degree per side between 30 and 90. A restores 80.
Changes last for the current town session. See the
[control mockup](concepts/villager-eyes/attention-mockup.png) and the
[in-game setting](concepts/villager-eyes/dolphin-attention-setting.png).

[VillagerGaze](../game/AnimalTown.Eyes/VillagerGaze.cs) compares squared
distances in the town's XZ plane before applying camera or terrain curvature.
Positions follow door crossings and interpolated guests. Coincident positions
have no direction and are skipped. The lowest actor slot wins a tie. The
forward projection tests the inclusive cone and the lateral projection
moves both pupils. Gaze is cosmetic and leaves walking, conversation, saves
and networking unchanged. Blinks are staggered. The capybara peeks when it
has a target.

[EyeSurface](../game/AnimalTown.Eyes/EyeSurface.cs) fits depth, slant and
horizontal curvature to each cooked face. Its joint indices and weights
come from the skin influences around the eyes. Each rig caches an inverse
bind transform before the first animation. During drawing, one or two
posed joint matrices attach the eyes to the moving face. The renderer
reuses the actor's transform for terrain tilt, scale and yaw, and the same
geometry buffer for every villager. The fit approximates the original
painted eyes. At close range, fur patch edges, low-resolution texture
seams and occasional clipping can be visible.

## Standalone study

![Dolphin screenshots showing a single preset on different hosts and several presets on the same host](concepts/villager-eyes/dolphin-transfer.png)

The demo pairs any of [22 villagers](villager-assets.md) with any of 22
eye presets. It starts with the cocker spaniel and its Chestnut eyes.
The label shows the villager on the left, the preset on the right and a
sample of the current iris color. Compare the [approved mockup](concepts/villager-eyes/transfer-mockup.png)
and the [original faces](concepts/villager-eyes/catalog.png).

## Try it in Dolphin

From the repository root, run `pwsh -File game/AnimalTown.EyeStudy/build.ps1 -Backend Docker`
with the same .NET SDKs and Docker toolchain as the game. With devkitPPC
and libogc2 installed, `-Backend Native` selects the native builder.
Open `game/AnimalTown.EyeStudy/bin/Release/net8.0/AnimalTown.EyeStudy.dol`
in Dolphin. This standalone scene needs no disc, card, town or server.

To try the transfer, press D-pad right to visit the penguin. Press up to
load its Lagoon eyes. Press left to see those eyes on the spaniel. Hold
B to compare with the original painted eyes. Release B and press R to
try the white tiger's lashes with the same color.

| GameCube controller 1 | Result |
| --- | --- |
| D-pad left / right | Change the villager and keep the preset and color |
| D-pad up | Match the current villager's preset and starting color |
| D-pad down | Hide or show the label |
| L / R | Previous or next preset, keeping the current iris color |
| Flick C-stick left / right | Previous or next swatch. Return to center between flicks. |
| C-stick up / down | Brighten or darken the iris |
| Y + C-stick | Change hue horizontally and saturation vertically |
| Main stick | Aim both pupils, including diagonals |
| Hold Y with the main stick centered | Pause the idle glances and blink |
| Hold X / A | Half-open / shut both eyes |
| Hold B | Show the original face |
| Z | Switch between the portrait and full body |
| Start | End the study |

Both lists wrap. Swatches cycle through Lagoon, Sky, Honey, Leaf, Violet,
Berry, Chestnut and Espresso. A new swatch replaces the current color edits.
The capybara preset rests with its eyes closed. Hold X to see its irises.
Settings last until the demo exits. Idling plays a six-second loop.

## How a preset moves between faces

The models have painted eyes. None has an independent pupil or lid joint,
a separate eye material or a morph target for gaze or blinking. Some have
separate lash geometry. The demo covers the original eyes and lashes with
fur-colored polygons before drawing the white, iris, pupil, glints and lid.
The opening between the lids clips the moving details. At full closure the
demo skips the interiors.

[EyeCatalog.cs](../game/AnimalTown.Eyes/EyeCatalog.cs) contains two
tables in AnimalTown's appearance order. The host supplies the eye centers,
scale, fur colors, cover dimensions and portrait framing. The preset supplies
the relative shape, iris and pupil sizes, offset, tilt, lashes, highlights,
lid and resting expression. For example, the pug's low lid travels with the
preset, while the shaped cover around the pug's muzzle stays with its model.

The [asset cooker](../tools/AnimalTown.Tools/EyeStudyAssets.cs) uses the
game's source GLBs, normalization, native winding and 128-pixel texture
limit. It embeds every cooked model package in the DOL. The scene releases
the current instance and model before loading another. Only one villager
is displayed at once. The existing texture seams are especially visible
in portraits of the original fox and spaniel.

## Eye memory and trade-offs

[PolygonEyes.cs](../game/AnimalTown.Eyes/PolygonEyes.cs) submits triangles
with `DrawPrimitives`. The renderer copies each submission synchronously,
so each eye can reuse the same array. There are two submissions per face
per frame part, with at most 61 triangles in either one. Changing the look
or color allocates no new eye mesh or texture.

| Data | Payload |
| --- | ---: |
| Shared scratch array, 192 position/color vertices at 16 bytes | 3,072 B |
| 22 styles at 16 bytes | 352 B |
| 22 head fits at 36 bytes | 792 B |
| Eight RGBA swatches | 32 B |
| Total for these four arrays | 4,248 B |

These counts exclude headers, other render state, SDK staging, the optional
label and font, and character assets. The embedded packages alone total about
5 MiB. The scene regenerates polygons each frame. It does not measure the cost
of a crowd. The study keeps a flat comparison plane at the bind pose. The
town uses the animated attachment described above. Its additional fixed
storage includes 22 surface fits, two 22-entry arrays of 48-byte joint
transforms, a 16-float scratch matrix and a small actor position table.
No eye textures are added to [texture streaming](model-texture-streaming.md).

## Validation

The build runs `dotnet run --project tools/AnimalTown.EyeStudyChecks -c Release`.
This exercises all 484 pairs with both eyes, nine gaze directions and eleven
lid positions. It checks winding, closure, buffer capacity, data sizes, the
roster order, color controls and managed allocation during geometry generation.
The same checks sweep 528,504 attention bearings over every allowed FOV,
exercise target changes, ties, blinking, transforms and memory allocation,
and generate the fitted polygons for each town appearance. Physical
hardware is untested.

The earlier [spaniel mockup](concepts/villager-eyes/spaniel-eyes.png),
[six-look study](concepts/villager-eyes/dolphin-looks.png) and
[approximate grouping](concepts/villager-eyes/appearance-suggestions.csv)
document the initial experiments. The current demo selects presets by
villager name.
