# Editing town events

Edit [the town catalog](../assets/calendar/town-events.json) and run the following from the repository root.

```sh
python3 tools/compile-town-events.py
python3 tools/compile-town-events.py --check
dotnet run -c Release --project tools/AnimalTown.CalendarChecks
```

Commit the catalog and its generated C# file together. Both console and server compile the same records into AnimalTown.Domain. The game never parses the JSON. Text appears only when a player reads the board, starts a conversation or inspects an event.

## Calendar rules

Each definition has a permanent numeric ID. IDs 10–14 belong to the five resident birthday slots. Existing IDs index saved receipts. Reassigning one to a different event, or increasing the capacity of 16, requires a save migration.

Use one recurrence per record.

| Field | Example | Resolution |
|---|---|---|
| annual | `"03-01"` | Local month and day. Leap day is skipped in ordinary years. |
| nth | `[11, 3, "Sat"]` | Third Saturday in November. Month zero means every month. A missing fifth weekday is skipped. |
| weekly | `"Sun"` | Weekday in a Monday-based week |
| generated | `true` | Tuesday through Saturday, selected once per week from the town seed and the Monday date |
| birthday | `true` | A date derived from each resident's name, stable across loads and moves. These are villager birthdays. |

The default date begins at 05:00 town time. For a start earlier than 05:00, the wall clock will show the following civil date. Set `civil` to true for civil festivals such as Midnight bells. `duration` uses minutes. Intervals include their start and exclude their end. `announce` and `prepare` are whole days before the start time. `after` counts hours from the end of the event. An absence skips expired prizes. Joining late restores the current phase directly.

## Effects and conflicts

- A plaza event reserves its time window. Higher priority wins. A tie goes to the lower permanent ID. Tree and resident events can continue alongside the plaza activity.
- Decoration requests begin at preparation. Active decorations take precedence. Clear weather and music requests apply only during the active phase. The regular schedule resumes on expiry.
- The weekly markets select an available local host. The host offers a sample when spoken to. No new visitor record or competing travel itinerary is created.
- The notice board lists relevant events separately from update posts and user-written messages. Closing an event cannot evict either kind of post.
- For a competition, `show` is the required pocket item and `prize` is the reward. A resident checks the item without taking it. Full pockets leave the prize available until expiry. Other events require a conversation without an item.
- The prize and its receipt belong to the recipient. Each profile may claim once per ID and anchor date, including during hosted travel. A repeated hour or restored older clock cannot grant the same prize twice. Deleting a profile removes only that profile's claims.
- The shared catalog also supplies the one-line event hint and start and end times. Keep all text within the compiler's limits and use the existing console font.

## Verification

The managed checks cover each transition from 2000 through 2099, cold versus cached evaluation, visitor rewards, saved receipts, inventory failure, conflicts and profile reuse. They also measure allocations across a day of per-second updates. These managed checks do not measure GameCube memory or prove hardware performance.

The local PowerPC build gives a first estimate of resident data. The generated type has 96 bytes of fields plus an 8-byte object header. Each of three arrays adds a 24-byte header and 16 four-byte elements. That is 368 bytes per resolver or 736 for the live and board copies together. The catalog arrays use 712 bytes and one town's receipts use 344. The 24 distinct title and hint strings add about 2,220 bytes. This puts those data structures near 4 KiB, excluding code, runtime metadata, allocator overhead, temporary debug previews, other loaded towns and text produced on demand. No additional models or textures are loaded for events.

## Playing and testing

The notice board shows event pages before update posts. Switch posts with Up and Down. Talk to neighbours to ask about upcoming dates, receive a sample or show a competition item. Existing appointments and medicine requests retain priority. A prize is saved with the town when you save the game.

With debug options enabled, type `/calendar` in chat to inspect the live schedule. Use `/calendar 2028-11-18 10:00` to preview a wall time or `/event 4` for the harvest celebration. IDs 0–15 are listed in the catalog. A preview uses a separate calendar and leaves the clock, job ledger, grants, card and server untouched. The visual `/tod` and `/season` commands still affect rendering only.

## Time authority and saves

The shared day boundary is 05:00 local, including online. The HUD, weather and countdown use civil dates. The shop, officer, daily work and interest use the gameplay date. A January 1 midnight celebration can run while December 31 stock is still on display. A skipped month grants the existing single interest payment. A backward clock edit never rolls the committed town marker back.

Set the GameCube clock to the town's time. A failed clock read pauses calendar advancement until a valid sample arrives. A city preset supplies its time zone on first binding. Classic towns estimate a fixed offset in 15-minute steps on the first online reservation. Samples more than two minutes from that grid or outside UTC−12 to UTC+14 are rejected. Fixed offsets do not follow daylight saving. Once bound, a lighting preset change leaves the calendar zone intact. During hosted play, public events use the host's zone and personal progression uses the home zone.

Calendar data occupies 324 extra bytes in the town record. Split versions 16 and 17 carry full and menu snapshots respectively. Portable saves use version 18. Older readers cannot safely edit these records. Preserve an original backup when testing migration. The ledger contains one notice marker per event and one prize marker per profile and event. Keep IDs stable when editing the catalog.

## Errands and appointments

Seasonal errands, daily work and missing ball or snowball replacements turn over at 05:00. Snowman requests still start between 08:00 and 17:00, the post arrives at 08:00, and sightseeing departures run from 08:00 until 16:00. These hours use the town clock. When loading an older save, a replacement already made at midnight counts for that day.

Home visits keep their booked local times through a clock edit. If daylight saving skips part of a future appointment, the game moves it to a reachable full hour. This also repairs a pending older booking before checking whether it expired. Existing errands keep their saved identities, deadlines and reward reservations. Newly issued elapsed deadlines account for daylight saving in the town's named zone. Moving the clock back manually preserves the time remaining on relative errands, while an autumn clock change leaves the ledger in place. Active-play cooldowns still count simulation ticks.
