# Villager eye study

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

[EyeCatalog.cs](../game/AnimalTown.EyeStudy/EyeCatalog.cs) contains two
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

[PolygonEyes.cs](../game/AnimalTown.EyeStudy/PolygonEyes.cs) submits triangles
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
of a crowd. The eye layers use a front-facing plane at the bind pose and
separate depths because the primitive renderer writes depth. Town integration
would need to follow the posed head, account for occlusion as it turns, and
profile that draw work. The fur patches approximate the surrounding artwork
and can be visible on patterned faces. Production villagers, saves and
[texture streaming](model-texture-streaming.md) are unchanged.

## Validation

The build runs `dotnet run --project tools/AnimalTown.EyeStudyChecks -c Release`.
This exercises all 484 pairs with both eyes, nine gaze directions and eleven
lid positions. It checks winding, closure, buffer capacity, data sizes, the
roster order, color controls and managed allocation during geometry generation.
Dolphin captures show the running demo. Physical hardware is untested.

The earlier [spaniel mockup](concepts/villager-eyes/spaniel-eyes.png),
[six-look study](concepts/villager-eyes/dolphin-looks.png) and
[approximate grouping](concepts/villager-eyes/appearance-suggestions.csv)
document the initial experiments. The current demo selects presets by
villager name.
