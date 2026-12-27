# Placing and moving furniture

Face a free space and open the backpack with **X**. Choose an item, press **R**
to turn it if needed, then select **Place**. The nearest square of a long item
lands in front of you, even when you face north or west. **Drop** leaves a
portable item outdoors. Pick it up once to get it back.

* **Hold A** facing any square of your furniture. Move the stick or D-pad
  toward it to push, away to pull, or sideways to turn a quarter turn.
  Return to neutral before another turn. Release A to let go.
* **Tap B** to put the item in your pockets. Clear the top of a table before
  taking the table itself. Full pockets leave the room unchanged. You can
  still hold B to run.
* In your home, place a reading lamp, clay chime or camp lantern on either
  square of a garden table or on a camp crate. Each square holds one object.
  Grab the support to move the whole group. A braided rug can go underneath
  and stays on the floor. Walk onto it or face an exposed corner to pick it up.

All nine furniture items use their catalogue footprints. Furniture must fit
in an unlocked room of your home or, for outdoor items, inside your garden.
You need space for the whole item and a clear step for your character.
A solid item cannot block a doorway. During online play, A opens the existing
pending-placement actions. B requests retrieval of your own pending placement.
The server checks ownership, reach and revision before making the change.

## GameCube reference

The GameCube game separates [pickup on B](https://github.com/ACreTeam/ac-decomp/blob/master/src/game/m_player_controller.c_inc#L1-L13)
from [holding furniture](https://github.com/ACreTeam/ac-decomp/blob/master/src/game/m_player_main_hold.c_inc#L93-L135).
[Room actions](https://github.com/ACreTeam/ac-decomp/blob/master/src/actor/ac_my_room_action.c_inc#L411-L550)
interpret movement relative to the grip. [Furniture properties](https://github.com/ACreTeam/ac-decomp/blob/master/include/ac_furniture.h#L142-L149)
distinguish supporting surfaces from objects that fit on them.
[Pickup](https://github.com/ACreTeam/ac-decomp/blob/master/src/game/m_player_main_pickup_furniture.c_inc)
requires inventory space.

AnimalTown uses those controls with its own item catalogue, garden permissions
and starter tent. Its existing save records store the owner, room, square and
orientation. A small object shares a square with its support, so reordering or
compacting the list needs no additional saved links.
