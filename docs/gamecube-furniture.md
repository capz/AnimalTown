# Decorating your home

Press **D-pad down** in your tent, in an unlocked room of your house, or
inside your garden fence. The camera pulls back and a hand shows which item
you can edit. Press **down** again to finish. Confirm a
move or cancel it with **B** before finishing.

| Control | Action |
| --- | --- |
| Main stick | Move the hand or the item you are carrying. |
| D-pad left or right | Switch between half-tile and whole-tile steps without shifting the item. |
| D-pad up | Toggle the room light. Reading lamps and camp lanterns stay on. Each room remembers its own setting. |
| X | Browse furniture in your backpack. The garden shows outdoor items only. |
| A | Choose an item in the backpack, then press A again on green to place it. Tap A on placed furniture to turn it 90 degrees. |
| Hold A | Lift the selected item. Release over green to place it. On red, adjust the position and press A to confirm. |
| R | Turn the item you are carrying. |
| B | Cancel the move or back out of the furniture list. |
| Y | Pack an item. If the backpack is full the item stays in place. |
| C-stick / L | Turn the indoor view / face forward again. |

Place a reading lamp, clay chime or camp lantern on a garden table or camp
crate indoors. Use half-tile steps to point at the back half of a small item
to select it, or the front half to select its support. Moving or turning a
support carries its contents. Pressing **Y** on a loaded support selects the
top item to pack first. A braided rug stays on the floor when you move the furniture above it.

Keep exits clear and leave space for other characters. Outdoors, **Drop**
leaves a portable item on the ground. Pick it up with **B**. Hosted visits
use the separate pending-placement actions. The server checks ownership,
reach and revision before confirming an edit.

## GameCube reference

The GameCube game separates [pickup on B](https://github.com/ACreTeam/ac-decomp/blob/master/src/game/m_player_controller.c_inc#L1-L13)
from [holding furniture](https://github.com/ACreTeam/ac-decomp/blob/master/src/game/m_player_main_hold.c_inc#L93-L135).
[Room actions](https://github.com/ACreTeam/ac-decomp/blob/master/src/actor/ac_my_room_action.c_inc#L411-L550)
interpret movement relative to the grip. [Furniture properties](https://github.com/ACreTeam/ac-decomp/blob/master/include/ac_furniture.h#L142-L149)
distinguish supporting surfaces from objects that fit on them.
[Pickup](https://github.com/ACreTeam/ac-decomp/blob/master/src/game/m_player_main_pickup_furniture.c_inc)
requires inventory space.

AnimalTown keeps the supporting surfaces and inventory rules in decorating
mode. Coordinates use half tiles. Existing whole-tile placements retain their
original record layout. A small object fits when its full footprint lies on
its support, so reordering or compacting the list needs no additional links.

## Model files

Run `python3 tools/furniture.py --check` to verify the committed mesh bank.
Use `python3 tools/furniture.py --glb out/furniture` to rebuild it and export the
nine individual GLBs and an example room arrangement. All share the same
millimetre-quantized geometry, floor-centred pivot, and baked vertex colours.
One tile equals one metre, +Y points up, and +Z faces the player at the default
camera angle.

The offline cooker reads `furniture.bin`. It starts with `ATF2` and
holds the nine records in catalogue order. Each record starts with three
little-endian unsigned 16-bit integers for item ID, vertex count and index
count. Each vertex stores three signed 16-bit coordinates followed by three
RGB bytes. Unsigned 16-bit indices form triangles. The cooker writes one `furniture-<id>.dndmodel` per item.
The renderer shares one native model per item type in the current space, including the placement preview.
The building checks compare every mesh to its catalogue footprint and both
support heights to the gameplay values.
