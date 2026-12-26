# Town shop prototype

> The automated Dolphin capture commands in this document apply to the [archived source revision](https://github.com/capz/AnimalTown/tree/1a8c0b7dc9682544f0aae204a77c8fa7323941ae).

Shops upgrade overnight. Use the C-stick to rotate the cutaway view and L to recenter.
Walk up to a fixture and press A to interact. In the department store, press A at
the foot of the stairs to go up or at the upper landing to return. The exit,
resale shelf, register and essentials are all downstairs.

* **Daily displays:** Each stand holds one item. Furniture/decor is a physical one-item purchase. Buying
  removes the object, leaves a sold placard and prevents a second purchase.
  Displays replenish at the existing daily rollover.
* **Essentials cabinet:** a list of peaches, wildflowers, pine saplings, the
  starter work shirt, fishing rod, bug net, shovel and axe. These remain in stock
  after every purchase. Furniture, money bags, quest objects and the retired
  watering can are excluded. Each purchase requires payment and pocket space.
* **Villager sales:** three, five or seven slots on the left resale shelf shared by the four local playable
  villagers. An empty stand opens pocket selection and a 1–99,999 acorn price
  editor. Left/right chooses the price increment, up/down adjusts it, A confirms
  and B backs out. Sellers can change their price or take an unsold item back.
  Other buyers can purchase it once. Proceeds go to the exact seller's savings;
  if their character card is absent, the town keeps a bounded earnings ledger
  until that character returns. Deleting a character also deletes their listings.
  New slots extend the shelf toward the entrance. Existing excess listings are retained off sale; their
  owner can use **Reclaim stored sale items** at the counter to take them back.
* **Counter:** existing selling, tutorial, daily jobs, backpack and expansion
  services remain available. No ordinary NPC-stock revenue is awarded to a
  playable villager.

| Shop tier | Daily items | Villager sale slots |
| --- | ---: | ---: |
| Candy shop (5 × 5) | 1 | 3 |
| Convenience store (7 × 7, 25,000 Acorns) | 3 | 5 |
| Department store (9 × 9 per floor, 100,000 Acorns) | 3 below + 5 above | 7 |

The existing 6/9/12 stock counts identify the saved tier. Only the first
1/3/8 entries are available to shoppers. Resident shoppers browse downstairs.

NPCs include shop visits in their existing home/neighbour journeys. They walk
to an affordable stocked display, browse, pay, retain the purchase and leave.
Each has a persistent wallet (initially 6,000 acorns), a daily 1,000-acorn budget
top-up capped at 20,000, and sixteen item slots. Autonomous shopping is limited
to one successful purchase per day and stops when pockets are full. Their logic
continues while the player browses shop menus. Failed purchases change nothing.

The same domain transaction accepts a separate guest buyer's money/pockets.
The backend exposes authenticated `GET /v1/towns/{host}/shop` and idempotent
`POST /v1/towns/{host}/shop/ops`. A guest requires an active permitted visit and
may only buy; local villagers may list, remove and reprice. Both accounts and
stock commit in one database transaction. Global stock revisions reject stale
selections, and ordered account locks give concurrent finite purchases exactly
one winner. Cabinet purchases never deplete stock. Live guest transport/rendering
is not implemented in the current console game; these endpoints provide the
transaction integration for that work, without pretending the gate is connected.

## Assets and resource budget

`assets/definitions/buildings/town_shop.json` selects stable type 1. Its room
definition lives in `assets/definitions/interiors/town_shop.json`. Exterior and
door GLBs are under `assets/models/buildings/town_shop`; cutaway room parts are
under `assets/models/interiors/town_shop`; the shared 128px authoring palette is
under `assets/textures/buildings/town_shop`. Regenerate this original prototype
with `dotnet run --project tools/AnimalTown.Tools -- shop-generate ROOT`.

`ShopLayout` supplies display positions, collision bounds and NPC destinations.
The console builds the active floor and four walls as indexed vertex-color meshes
and releases them on floor changes or exit. The original cooked kit remains for
exterior assets and compatibility. The host native fixture enforces the unchanged 786,432-byte combined-kit ceiling
(host pointers are wider than the console's) and 256 KiB per-part load/compaction budget. The
independent unpatched SDK loader check validates packages separately; the
retained check enforces the actual aggregate runtime ceiling.

The extra shop record remains 154 explicit 32-bit words (616 bytes), including
the original eight listing cells so older excess items can be reclaimed. Full saves use
schema 10 with town paths and shop state; both published version-9 variants
(paths-only on main and shop-only in prereleases) remain readable. Split and incremental saves append a bounded extension to the existing
checksummed shop record, without adding a memory-card item. Older saves without
the extension keep their terrain, possessions and sold slots. The old cottage
shop becomes the new shop, and remaining essential stock moves to decor displays.
Legacy export refuses to discard listings, earnings or purchased NPC inventory.

## Verification

`ShopChecks` in the buildings suite covers shared-stock depletion, repeated
cabinet purchases, local/guest/NPC wallets, failed-operation atomicity, seller
ownership, absent-card earnings, both save formats and real NPC routes to all
all active fixtures in all three tiers, including selection hit tests, absent
stand collision and the solid island. Backend integration races two customers for one display and checks
one winner, retry safety and unlimited essentials. The focused Dolphin scenario
is `tools/iso-smoke.py ISO OUTPUT --shop --dsp-hle --season summer`, using a
disposable card from `--shop-fixture` and `tools/profile-card-fixture.py`.
The fixture accepts `--shop-fixture OUTPUT --tier 0`, `1` or `2` to inspect the
small, middle and large shop layouts with deterministic NPC purchase targets.
It exercises the actual native shop, purchases, cabinet, listing/price/removal,
NPC shopping, camera and explicit save. `--shop-load` checks the saved result
after reboot. L+R+C-stick down+A inspects the shop entrance outdoors, then cycles its
interaction sockets indoors. Physical GameCube testing remains outstanding.
