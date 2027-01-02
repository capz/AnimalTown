# Running the online play PoC backend

The Docker setup runs on a test instance or other host with Docker and
PowerShell 7. For Codex game-client testing, the Codex test instance runs both
the backend and the Cloudflare connector. Source-mode host runtime needs the
pinned .NET SDK. The published backend ZIP needs only the .NET 10 ASP.NET
runtime in host mode. Dolphin and physical transport qualification remain
separate gates in [the PoC backlog](online-play-poc.md).

For Dolphin's built-in broadband adapter, set `SerialPort1 = 12` and
`BBA_BUILTIN_DNS = 8.8.8.8` in the `[Core]` section of `Dolphin.ini`.
Dolphin 2503 redirects DNS to its own configured resolver and changes the reply's
source address; it must match the console SDK's resolver. The emulator host must
be able to reach that resolver on UDP port 53. Physical adapters use the SDK's
normal resolver directly. Public-route CI exercises the service with host
clients. Emulator and physical adapter checks are manual.

The release's compiled backend ZIP includes `online-poc.ps1`,
`online-account.ps1` and a runtime-only Compose file. Extract the complete ZIP
and run `./online-poc.ps1 -EnablePlay` there. It runs that exact compiled backend;
no source checkout or compiler is needed. Its settings/backups live in
`AnimalTown-online-data` beside the extracted directory and persist across
bundle replacement. Source-checkout commands below use `tools/` and `out/online/`.

## Use a stable Cloudflare hostname

For AnimalTown's development service, use the existing `animaltown` tunnel
and `animaltown.dolphindotnet.dev` hostname. For a new environment that needs
its own hostname, create a remotely managed tunnel in the
[Cloudflare dashboard](https://dash.cloudflare.com/?to=/:account/tunnels).
Select **Docker** on the connector setup screen and keep that screen open.

Store just the connector token from the displayed command in
`out/online/cloudflare-tunnel.token` with access limited to your user, or
inject it as the private environment variable `ONLINE_POC_TUNNEL_TOKEN`. For
a published backend, put the file in `AnimalTown-online-data` beside the
extracted directory instead. Keep the token out of Git and command history.

On a Codex test instance, bind the token to `ONLINE_POC_TUNNEL_TOKEN` through
the instance's secrets settings. Start the backend and connector from the
repository root. Run one stack at a time for the shared development hostname
so requests reach the same backend and database.

```powershell
./tools/online-poc.ps1 -EnablePlay -TunnelHostname animaltown.dolphindotnet.dev
```

When setting up a new route, select **Continue** once Cloudflare sees the
connector and add a published application route for the chosen hostname.
Enter `http://backend:8080` in the **Service URL** field. The Docker backend
and connector stay running if the launcher times out waiting for the route.
Check the route with:

```powershell
./tools/online-poc.ps1 -Action Status -TunnelHostname animaltown.dolphindotnet.dev
```

Record `ONLINE_POC_TUNNEL_HOSTNAME=animaltown.dolphindotnet.dev` in the generated
`private.env` to reuse it on subsequent starts. The launcher prints and records
the HTTPS URL in `online-origin.txt` after the public route returns AnimalTown's
health response. Enter this hostname in **Link account / service** and approve
pairing at `/link`. The console uses AnimalTown sign-in and gameplay tickets, so
the route must allow HTTPS requests and WebSocket upgrades without a Cloudflare
Access browser prompt.

For `-HostRuntime`, set the **Service URL** to `http://127.0.0.1:5190` or
use the port recorded in `private.env` before starting the launcher. The
test instance needs Cloudflare Tunnel DNS resolution and outbound TCP port
7844 for the connector, plus HTTPS access to the public hostname for the
launcher health check. The game uses HTTPS/WSS on port 443.

A start without named tunnel settings uses a temporary Cloudflare Quick Tunnel.
Use `-NoTunnel` for loopback-only checks. Without `-EnablePlay`, gameplay
mutation commands remain disabled.

The clock shows a white house during local play, including on a linked card.
A white globe means the town is in an active online session. A white plug
appears beside the time when the service is unreachable or the game is
reconnecting. The clock follows the current session without probing the server.

Choose **Link town** on the title screen with a saved town. Scan the QR code
or visit the displayed HTTPS address and enter the eight digits. The phone
page accepts an existing login or a new account name (up to 16 characters)
and password (12–128 characters). Approve only the code on your own console.
The QR fragment carries the code, never the console polling secret. The
console saves the credentials on the selected card after approval.

For town visits, use [Friendly towns](online-play-poc.md#helipad-travel).
Share the short code and accept the incoming request on the other console.

The helper manages separate account friendships. Skip Register for an existing
account. It prompts for the password without saving it or displaying account tokens.

```powershell
./tools/online-account.ps1 -Origin https://YOUR-SERVICE -Name Mira -Action Register
./tools/online-account.ps1 -Origin https://YOUR-SERVICE -Name Mira -Action AddFriend -Target OTHER-ACCOUNT-ID
./tools/online-account.ps1 -Origin https://YOUR-SERVICE -Name Mira -Action Friends
```

Registration prints the account ID. Each friend must add the other's ID. Link
each selected home card through the console and the service's `/link` page.
The same helper supports `RemoveFriend`, `Block`, `Unblock`, `Devices` and
`RevokeDevice`; `-Target` is the relevant account or device ID. In the published
bundle, omit `tools/` from these commands. Do not expose the loopback origin
directly or put passwords/tokens in command history.

`out/online/private.env` contains the generated database password. Keep it and
the database volume across restarts. Files under `out/` are ignored by Git.
Backups contain account, device and town records and should remain private.
The development stack in `build/online.compose.yml` uses persistent storage;
the integration-test stack is disposable and is not a substitute.

Where Docker cannot obtain the .NET image, install `cloudflared` and run:

```powershell
./tools/online-poc.ps1 -HostRuntime -Cloudflared cloudflared
```

Keep this terminal open. It runs the backend in the foreground and stops its
child tunnel on exit. PostgreSQL still runs in Docker on loopback port 55440.
For isolated protocol checks use `-NoTunnel`; a successful loopback check does
not qualify public HTTPS/WSS. Docker hosting runs detached. Stop it with
`./tools/online-poc.ps1 -Action Stop`; this retains the town-data volume.
Use `-EnablePlay` for authorized PoC gameplay in either hosting mode. Optional
`-Port` and `-DatabasePort` select initial loopback ports; existing installations
keep their recorded values in `private.env`.

The ISO and Depot app both include online play. Select **Options → Online channel**
on the title screen to choose Prod or Azure Staging. Physical DOL-015 qualification is ongoing.

A successful card sync can delegate resident departures to the test host.
Residents decide independently whether to visit. Human and NPC guests share
the two available places. An explicit gate closure recalls trips at that end,
and residents return at their scheduled time when consoles disconnect. The
town day starts at 05:00 in the town's saved zone. Departures follow the
home town's clock. Shared stock and festivals follow the destination's clock.
The first calendar-aware sync binds a Classic town to the difference between
the console clock and server UTC, rounded to the nearest 15 minutes. Check the
console date and time if that sync fails. Classic offsets stay fixed. A named
city uses its saved daylight-saving transitions. Changing the lighting preset
later leaves the town calendar in its original zone.

For older towns without a zone, the NPC scheduler uses UTC by default.
`ONLINE_POC_NPC_UTC_OFFSET_MINUTES` for Compose or
`OnlineGameplay__NpcVisitUtcOffsetMinutes` for runtime hosting can override
this legacy NPC fallback until the town is bound.

A named tunnel keeps the configured hostname across connector restarts. When
switching from a Quick Tunnel or another hostname, explicitly configure the
new origin on both ISO and SD candidates and relink through its `/link`
page. Stored credentials are bound to their exact origin. Preserve the home
card and pending travel/publication records; never erase them to get past a
changed endpoint. The approved console flow stores the service hostname on the
selected card, for both disc and SD installations. Use **Link account / service**
to change it. During a pending return, choose **Change service**, then reopen the
same town and relink the same account. The new service must prove the same town,
reservation, profile, revision and fingerprint before the recovery journal can
be rebound. A different or reset backend cannot unlock the old reservation.
Reconnecting to an unchanged origin uses a fresh single-use
gameplay ticket and the current epoch, then replay or a fresh recipient snapshot.

After offline profile changes or a completed two-card resident move, use **Sync
town** and review each changed identity beside the current world. The stick
inspects the world; the D-pad selects a review action. Assign a removed player's
new online earnings to a surviving resident. A full mailbox or reward ledger
keeps the review pending: free capacity on the card and retry. The completed
two-card move stays completed.

Deleting the last player or erasing a linked town from title **Options** first
opens the same closure preview. Cancelling keeps the town. Confirmation closes
admission, then waits for guest returns, placement review, outstanding mail and
verified card publication. If closure cannot finish, keep the card and retry;
do not remove its online recovery files. Whole-town erasure also retires and
archives the old backend town before local deletion. A power interruption can
resume that retirement/erase, and a new town can later link to the same account
without reusing the retired town's identity or receipts.

Make a backup and verify it without replacing the running database:

```powershell
./tools/online-poc.ps1 -Action Backup
./tools/online-poc.ps1 -Action Restore -BackupFile out/online/town-TIMESTAMP.dump -RestoreDatabase animaltown_restore_check
```

Restore creates a new empty database and refuses an existing name. If a restore
fails, retain the backup and use a new restore name for the next attempt. To
select verified restored data, stop the backend, set `ONLINE_POC_DATABASE` in
`out/online/private.env` to that restore name, and start it again. Retain the
original database until the restored town and credentials have been checked.

The repository's checks start their own database and service. Run
`tools/test-changes.ps1` for normal validation. The online fixture uses three
actual device-linked clients, bounded WSS messages, public/private projections,
command receipts, and staged return checkpoints. The native fixture compiles
the actual SDK connection path and executes portable framing with GC stress.
The public-route workflow also checks the shipped CA bundle against the actual
edge certificate. Neither backend clients nor native CPU fixtures constitute
a GameCube or DOL-015 measurement. Record those
results against the exact source, SDK and release artifact hashes before
closing the corresponding acceptance gates.

## Title screen and the broadband adapter

The title checks service availability in the background. Dolphin treats the
adapter's high receive page as inclusive. The SDK's GameCube networking builds
use a corrected libogc2 overlay with the usual 2,920-byte TCP window.
The SDK receive loop keeps page zero for registers, uses pages 1 through 15
for data, and splits reads that cross the boundary.
This prevents the title from repeatedly requesting a descriptor at 0x1000.
The driver also discards a corrupt batch when its cursor cannot advance.

To check a build in Dolphin, enable the built-in adapter as above and SP1
logging. Leave the title open across multiple status checks, open Options,
return, and select Start. Check that the background keeps moving and that
the log contains no invalid adapter reads. The SDK host fixture exercises every
receive start page, split packet buffers, and recovery after bad descriptors.
