# Cocker spaniel eye study

![Approved front-view designs for five spaniel eye poses](concepts/villager-eyes/spaniel-eyes.png)

The same front view in Dolphin 2503 shows how the new eyes compare with
the original. These are direct captures from the standalone build.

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
| Leave controls idle | Look across the scene, blink, look up and return to center |
| Main stick or D-pad | Aim both pupils, including diagonals |
| Hold Y with the stick centered | Hold the neutral pose |
| Hold X or A | Hold a half blink or fully close both eyes |
| Hold B | Show the original painted eyes for comparison |
| Press Z | Switch between the portrait and full body |
| Press Start | End the study |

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
Each eye has six strips for fur cover, white, brown iris, dark pupil,
catchlight and upper lash. Each strip has 21 pairs of vertices. The two
eyes together submit 504 vertices and 480 triangles in one draw per
frame part. The index buffer stays fixed. The scene only updates the
vertex buffer when gaze or lid position changes.

Each column clips the colored parts to the opening between the lids.
At full closure the four interior strips collapse to zero height,
leaving the lash over a fur-colored patch. Holding B skips the entire
mesh, making the comparison use the same camera and model.

The fit assumes the spaniel's front-facing bind pose. The character has no
animation clips. A moving villager would need a per-head fit and attachment
to the posed rig, especially around the muzzle at oblique angles. This
experiment does not change villagers in town or measure crowd performance.
