# Cocker spaniel eye study

![Dolphin captures of six spaniel looks and eight iris colors](concepts/villager-eyes/dolphin-looks.png)

The standalone scene starts with M1 in Lagoon. All six looks use the same
mesh. The iris color stays put when you change the outline or blink.
Compare these Dolphin 2503 screenshots with the [six-look mockup](concepts/villager-eyes/eye-looks.png).
The [first mockup](concepts/villager-eyes/spaniel-eyes.png) and the
captures below show the original brown-eye study.

| Painted reference | Polygon eyes looking right | Closed |
| --- | --- | --- |
| ![Original eyes](concepts/villager-eyes/original.png) | ![Gaze shifted right](concepts/villager-eyes/right.png) | ![Curved lashes with the eyes shut](concepts/villager-eyes/closed.png) |

## Try it in Dolphin

From the repository root, run `pwsh -File game/AnimalTown.EyeStudy/build.ps1 -Backend Docker`
with the same .NET SDKs and Docker toolchain as the game. With devkitPPC and
libogc2 installed, `-Backend Native` also selects the SDK's native builder.
Open `game/AnimalTown.EyeStudy/bin/Release/net8.0/AnimalTown.EyeStudy.dol` in
Dolphin. The single file boots to a blank backdrop with one spaniel. It
needs no game disc, save, server or controller to show the six-second loop.

| GameCube controller 1 | Result |
| --- | --- |
| Press L or R | Previous or next look, wrapping between M1 and F3 |
| Flick the C-stick left or right | Start from the previous or next color. Center the stick between flicks. |
| C-stick up or down | Brighten or darken the iris |
| Hold Y and move the C-stick | Left/right changes hue continuously. Up/down changes saturation. |
| Leave controls idle | Look across the scene, blink, look up and return to center |
| Main stick or D-pad | Aim both pupils, including diagonals |
| Hold Y with the stick centered | Hold the neutral pose |
| Hold X or A | Hold a half blink or fully close both eyes |
| Hold B | Show the original painted eyes for comparison |
| Press Z | Switch between the portrait and full body |
| Press Start | End the study |

The colors cycle through Lagoon, Sky, Honey, Leaf, Violet, Berry,
Chestnut and Espresso. A new swatch resets all three color adjustments.
The controls change the current session only.

## Which shapes can be shared?

M1–M3 are the masculine treatments. F1–F3 use the corresponding outlines
with a heavier upper lid and two outer lashes. All six are available on
the same character.

| Shape | Approximate fit among the 22 appearances |
| --- | --- |
| Oval (M1, F1) | Original fox, cocker spaniel, horse, jacket fox |
| Round (M2, F2) | Tiger, chihuahua, panda, pig, bunny, giraffe, hamster, penguin, white tiger, lion, robin, raccoon, axolotl |
| Almond (M3, F3) | Maine coon, wolf, crocodile, pug officer, capybara |

The closest color-only match is **F2**. The first six swatches approximate
the penguin, white tiger, lion, robin, raccoon and axolotl in that order.
The bunny, hamster and giraffe need a smaller white rim or larger pupil
to match their darker eyes. A resting lid value near 0.55 gives the pug
officer a sleepy look. At zero the capybara only shows the curved lash.

The [per-appearance suggestions](concepts/villager-eyes/appearance-suggestions.csv)
are visual estimates. Only the spaniel is fitted in the demo. Alignment,
scale and the color of the fur covering the original eye depend on the head.

## What the villagers use

The [22 active appearances](villager-assets.md) each have one GLB mesh
primitive and one material. The original six use a base-color map. The
sixteen later imports carry the visible artwork in an emissive map.
None of these models has a named eyeball, pupil or eyelid joint, a separate
eye material or a morph target. Some have small separate details such as
lashes. Those details do not provide an independently movable gaze.

The [front-view comparison sheet](concepts/villager-eyes/catalog.png)
shows the source models before the game reduces their texture resolution.
The groups below describe their visible shapes and colors.

| Appearance in front view | Villagers | Polygon approximation |
| --- | --- | --- |
| Dark oval against visible white | Original fox, spaniel, Maine coon, tiger, chihuahua, wolf, horse, crocodile, panda, pig, jacket fox | Clip a moving dark oval inside a fixed white outline. Retain the individual outline, iris and lash shape. |
| Mostly dark with highlights | Bunny, giraffe, hamster | Leave a narrow rim so the pupil can move visibly. |
| Bright iris with multiple tones | Penguin, white tiger, lion, robin, raccoon, axolotl | Use a vertex-color gradient, pupil and small light polygons. |
| Low or closed lids | Pug officer, capybara | Start partly closed for the officer. Use a curved stroke at rest for the capybara. |

## How the prototype works

The build reuses the shipped spaniel GLB, normalization and GX winding
conversion. A standalone 512-pixel atlas keeps the fur and clothing clear in
close-up. The game's [32/64/128 texture streaming](model-texture-streaming.md)
and original files are unchanged.

The replacement eyes use one untextured, indexed mesh in model space.
Each eye has six strips for fur cover, white, iris, dark pupil,
catchlight and upper lash. Each strip has 21 pairs of vertices. The second
lash adds one tip vertex and one triangle per eye. The two eyes together
submit 506 vertices and 482 triangles in one draw per
frame part. The index buffer stays fixed. The scene only updates the
vertex buffer when the gaze, lids, look or displayed color changes.
The iris uses a quarter-intensity shade at the top and the selected RGB
at the bottom. The pupil and highlight keep their own colors.

For one active face the native mesh payload is 21,108 bytes (506 vertices
at 36 bytes plus 1,446 two-byte indices). The retained managed vertex array
adds 8,096 bytes. Together that is about 28.5 KiB, excluding object headers,
allocator overhead and temporary buffers. The eight shared RGBA colors use
32 bytes of data. Changing the look or color reuses these buffers. The
22 suggested appearances do not need 22 resident eye meshes.

Each column clips the colored parts to the opening between the lids.
At full closure the four interior strips collapse to zero height,
leaving the lash over a fur-colored patch. Holding B skips the entire
mesh, making the comparison use the same camera and model.

The fit assumes the spaniel's front-facing bind pose. The character has no
animation clips. A moving villager would need a per-head fit and attachment
to the posed rig, especially around the muzzle at oblique angles. This
experiment does not change villagers in town or measure crowd performance.
