# GameCube inbox paging

Saved **inbox text** is on the card, not in the live job ledger. The ledger
retains envelopes (sender, read status, gift, identity and body location) to
keep delivery, profile deletion, gift collection and discard consistent.
Unsent drafts, queued outgoing letters and deliveries not yet saved still
need their working data. No mailbox action triggers an implicit save.

* The GameCube menu opens the current villager's first ten slots. Up/down
  select a row; left/right turn a page. Card I/O runs on the input transition,
  not during rendering. Leaving the inbox releases the page and rendered text.
* The committed town manifest records the checksum, size, bank and occupied
  slots of each page. The independent mail record holds envelopes and page
  locations for the saved inbox. A text page identifies its town and the letters
  within it. A page is checked on access; either copy may supply it. The game
  asks for the original card, identified by its container serial and the committed page identity, rather than looking
  on the other slot or treating unreadable mail as empty.
* A changed page is written and verified before the matching town manifest
  becomes authoritative. Until that publication, the old manifest still has
  its original page. Repairs to the other bank happen after publication.
  Mirrors of the same page do not share a physical sector. Position-only saves
  normally reuse page references without reading or writing any body sector.
  Archive growth, recovery and portable export still touch the relevant data.
* The card-directory revision has room for 52 logical pages and their two
  copies. Both the old inline format (with bodies within the current letter
  limit) and the paged format can be read by this build; use a fresh card/town
  for testing and don't open the new layout in an older build. Portable online
  exports retain the existing inline body layout. Hosted persistence is not
  changed by this PR.

Run `dotnet run --project tools/AnimalTown.MailboxChecks -c Release` for
a host test that uses the actual card record store over instrumented 8 KiB
sectors. It covers full inboxes, profile isolation, torn writes, portable
export, and missing or corrupt card data. Hardware follow-up: open the first
and last page on a physical GameCube, swap/remove the card between pages, and
measure cold-boot, position-only save and page-turn times on that device.
