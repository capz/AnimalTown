# Autonomous NPC town visits

## Visit decisions

Two distinct writable town cards create an opportunity at a regular save or
travel checkpoint. Opening the travel menu also discovers a possible route.
The next checkpoint evaluates that route without asking the player to choose
a resident. Save the daily decision for the pair of towns, including a decision
to stay home. Personality and interests drive selection and duration. Familiarity
and friendships have a smaller effect. Residents with active errands or a
pending move remain available for those commitments.

Each source town can send one resident at a time. Two guest slots share the
eight-actor budget with the active player and five home residents. A live
traveller uses a guest slot. An older town's sixth resident may still need a
slot for an existing job. When two different origins already occupy the guest
places, the next arrival waits for an opening.

Visitors use the existing NPC navigation and choose quieter destinations.
Each visitor has a scheduled return time. That time is independent of the
player's departure. An unloaded town advances the return schedule when it is
next read. Item and relationship changes require a simulated encounter.

## Saves and ownership

Store visits and daily decisions in the shared town archive. Use the existing
save checkpoints for card writes and preserve older save formats on read.
Perform the two-card coordination after the playable scene has released its
resources. Resolve both sides by committed town ID, including when cards switch
slots. A missing, full or replaced card leaves the ordinary town save usable.

1. The source publishes a uniquely identified departure and keeps a copy of
   the resident's last saved belongings. Those belongings are reserved until
   settlement. The destination can then publish a single active visit.
2. The destination saves purchases and gifts together with its copy of the
   visitor's wallet and pockets. A visitor can buy ordinary shop stock with
   their own Bells. Visitors and nearby residents can give one another eligible
   items they already own. The visit records which exchanges took place.
3. At the scheduled return time the visitor leaves the destination. The source
   can show the resident again from its last saved state, even with no matching
   destination card. The source settles the wallet and pockets against the
   destination's committed visit when both cards are available. The destination
   clears its receipt after the source has durably accepted the return.

## Online visits

Online visits use the same decisions, capacity, schedule and item rules. An NPC
can tour a hosted town while it is unattended. Shopping and gift exchanges
require a live player in the destination town and an encounter simulated by
the server. The NPC owns the shop purchases and pays from its own wallet.

Each completed activity commits the destination stock and the NPCs' belongings
to the shared town archives in one transaction. The visit records which
activities already happened. The home card receives the effects through normal
synchronization. The schedule determines when the resident reappears at home,
including when the home card is offline. Visiting NPCs have no destination home.

## Verification

Finish both cards' outstanding NPC visits before linking either town online.
A scheduled return changes who is visible, but its saved wallet and pocket
receipts stay unsettled until both cards reconcile. First linking, first online
lineage and first server import reject those receipts even after their clock
deadline. Existing online credential renewal and accepted return recovery remain
available.

If the source saved the returned possessions before a power cut prevented the
destination from clearing its receipt, the ordinary destination can finish that
one expired receipt against the linked source. It reads verified source grant
metadata without reconstructing the source mailbox or granting source writes.
It rechecks both cards and writes only the ordinary destination. It schedules
no new visit, commerce or allowance and never modifies the linked source.

Verify daily declines, guest capacity, visits that outlast the player trip,
scheduled returns with one card, and reconciliation after either card is
removed or swapped. Inject failures around publication and prove that retries
preserve the resident and every committed item or Bell. Run the existing
console build and card travel checks before merging.

### Travel postcards

Hosted villagers can randomly choose any open, eligible online town. Blocks,
gate removals, destination capacity and the usual resident commitments still
apply. Human discovery happens through a postcard after a scheduled return.
A postcard lets its recipient enter that town while its gate is available.
Friends can continue to use the normal friend list.

Every player house has a postcard pinboard. The mailbox and the pinboard
have independent storage. Each villager's pinboard keeps four travel
postcards in newest-first order and replaces the oldest on the next delivery.
The memory card stores the town, sender, text, arrival time, nullable read
timestamp and a 128 × 96 image in a separate on-demand record. The console
renders each image once from the outdoor scene saved at the NPC's departure
and releases the scene before displaying the viewer. Previously downloaded
postcards can still be read offline.

Choosing **Visit** saves the selected player at the pinboard first. The
player walks out of their house and boards the helicopter. Destination
loading starts after the helicopter has left the screen.

At the visited town's helipad, press **A** to fly home and keep playing.
To finish the session, press **START**, choose **Save & Quit** in Settings,
then confirm. Both routes bring the player's progress back to their own
memory card. **Save & Quit** returns to the title screen.

An arriving human guest sends one local villager on an overnight trip. Two
guests can send two villagers away in the same day. The villagers stay away
until the next day even if a guest leaves early. Their closed doors display
an **Out of town** notice. Each returning villager sends a travel postcard.
When every other town is unavailable, the villager visits the guest's town
and sends its outdoor scenery. The postcard can be used to visit once that
town's gate is open.
