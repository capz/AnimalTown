using System.Globalization;
using System.Security.Cryptography;
using Npgsql;

record DeviceLinkStart(string Town);
record DeviceLinkPoll(string Secret);
record DeviceLinkApproval(string Code, string? TownCode = null);

sealed partial class GameDatabase
{
    const int LinkLifetimeSeconds = 300;
    const int LinkPollSeconds = 5;

    public async Task<object> StartDeviceLink(DeviceLinkStart request, string? restoreContainer = null)
    {
        if (restoreContainer != null && !ValidCardSerial(restoreContainer)) throw new GameError(400,"invalid-card");
        if (restoreContainer == null && (request.Town is not { Length: 16 } || !request.Town.All(char.IsAsciiHexDigit) || request.Town == "0000000000000000"))
            throw new GameError(400, "invalid-town-identity");
        string town = restoreContainer == null ? request.Town.ToUpperInvariant() : "";
        await using var connection = await source.OpenConnectionAsync();
        // Bound the cleanup per request. An abandoned code cannot be redeemed.
        await using (var cleanup = Cmd(connection, null, """
            DELETE FROM device_links WHERE secret_hash IN
                (SELECT secret_hash FROM device_links WHERE expires<=now() ORDER BY expires LIMIT 32)
            """))
            await cleanup.ExecuteNonQueryAsync();

        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        for (int attempt = 0; attempt < 4; attempt++)
        {
            string code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", CultureInfo.InvariantCulture);
            await using var command = Cmd(connection, null, """
                INSERT INTO device_links(secret_hash,user_code_hash,expires,town_identity,restore_container)
                VALUES($1,$2,now()+make_interval(secs => $3),NULLIF($4,''),NULLIF($5,''))
                ON CONFLICT(user_code_hash) DO NOTHING
                """, Hash(secret), Hash(code), (double)LinkLifetimeSeconds, town, restoreContainer ?? "");
            if (await command.ExecuteNonQueryAsync() == 1)
                return new { secret, code, verificationPath = "/link", expiresIn = LinkLifetimeSeconds, interval = LinkPollSeconds };
        }
        throw new GameError(503, "link-code-unavailable");
    }

    public async Task<object> ApproveDeviceLink(Guid player, DeviceLinkApproval request)
    {
        if (request.Code is not { Length: 8 } || !request.Code.All(char.IsAsciiDigit))
            throw new GameError(400, "invalid-link-code");
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await LockTown(connection, transaction, player);
        string codeHash = Hash(request.Code);
        string permanent=(request.TownCode??"").Replace(" ","").Replace("-","").ToUpperInvariant();
        if(permanent.Length!=0&&!AnimalTown.Town.ValidTownLinkCode(permanent))
            throw new GameError(404,"link-code-unavailable");
        await using var command = Cmd(connection, transaction, """
            UPDATE device_links AS link SET player=$2,
              town_identity=CASE WHEN restore_container IS NULL THEN link.town_identity
                ELSE (SELECT town_identity FROM initial_town_imports WHERE player=$2) END
            WHERE user_code_hash=$1 AND expires>clock_timestamp() AND (player IS NULL OR player=$2)
              AND device IS NULL AND (
                (restore_container IS NULL AND link.town_identity IS NOT NULL AND $3='') OR
                (restore_container IS NOT NULL AND $3<>'' AND EXISTS (
                    SELECT 1 FROM initial_town_imports WHERE player=$2 AND town_link_code=$3)))
              AND NOT EXISTS (SELECT 1 FROM initial_town_imports WHERE player=$2 AND town_identity<>link.town_identity)
            """, codeHash, player, permanent);
        if (await command.ExecuteNonQueryAsync() != 1)
        {
            await using var issued = Cmd(connection, transaction, """
                SELECT 1 FROM device_links WHERE user_code_hash=$1 AND player=$2 AND device IS NOT NULL AND expires>clock_timestamp()
                """, codeHash, player);
            if (await issued.ExecuteScalarAsync() is int) return new { ok = true };
            throw new GameError(404, "link-code-unavailable");
        }
        await using var expirePending = Cmd(connection, transaction, """
            UPDATE device_links SET expires=clock_timestamp() WHERE player=$1 AND device IS NULL AND user_code_hash<>$2
            """, player, codeHash);
        await expirePending.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return new { ok = true };
    }

    public async Task<object> PollDeviceLink(DeviceLinkPoll request, RestoreReceipt? receipt = null)
    {
        if (request.Secret is not { Length: 64 } || !request.Secret.All(char.IsAsciiHexDigit))
            throw new GameError(400, "invalid-link-secret");
        string secret = request.Secret.ToUpperInvariant();
        string secretHash = Hash(secret);
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var lookup = Cmd(connection, transaction, """
            SELECT player FROM device_links WHERE secret_hash=$1 AND expires>clock_timestamp() AND (restore_container IS NOT NULL)=$2
            """, secretHash, receipt != null);
        object? approval = await lookup.ExecuteScalarAsync();
        if (approval is null) throw new GameError(404, "link-expired");
        if (approval is not Guid player) return new { status = "pending" };

        await LockTown(connection, transaction, player);
        Guid? issued;
        string town;
        await using (var command = Cmd(connection, transaction, """
            SELECT device,town_identity FROM device_links AS link
            WHERE secret_hash=$1 AND player=$2 AND expires>clock_timestamp()
              AND NOT EXISTS (SELECT 1 FROM initial_town_imports WHERE player=$2 AND town_identity<>link.town_identity)
            FOR UPDATE
            """, secretHash, player))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync()) throw new GameError(404, "link-expired");
            issued = reader.IsDBNull(0) ? null : reader.GetGuid(0);
            town = reader.GetString(1);
        }

        // Reconstruct the first result for a repeated poll while the original
        // grant is current. Persist only hashes and keep old codes from relinking.
        string refresh = DeviceSecret(RefreshPrefix, secret, "link-refresh");
        string access = DeviceSecret(AccessPrefix, secret, "link-access");
        if (issued is Guid existing)
        {
            await using var status = Cmd(connection, transaction, """
                SELECT floor(extract(epoch FROM access_expires-clock_timestamp()))::int FROM devices
                WHERE id=$1 AND revoked_at IS NULL AND generation=1 AND expires>clock_timestamp()
                """, existing);
            if (await status.ExecuteScalarAsync() is not int seconds)
                throw new GameError(404, "link-expired");
            return DeviceCredentials(player, existing, town, 1, access, refresh, Math.Max(0, seconds));
        }

        if (receipt != null) await CommitRestore(connection,transaction,player,secretHash,receipt);
        Guid device = Guid.NewGuid();
        await using (var supersede = Cmd(connection, transaction, "UPDATE devices SET revoked_at=clock_timestamp() WHERE player=$1 AND revoked_at IS NULL", player))
            await supersede.ExecuteNonQueryAsync();
        await using (var insert = Cmd(connection, transaction, """
            INSERT INTO devices(id,player,town_identity,access_hash,refresh_hash,access_expires,expires)
            VALUES($1,$2,$3,$4,$5,clock_timestamp()+make_interval(secs => $6),clock_timestamp()+interval '30 days')
            """, device, player, town, Hash(access), Hash(refresh), (double)DeviceAccessSeconds))
            await insert.ExecuteNonQueryAsync();
        await using (var mark = Cmd(connection, transaction, "UPDATE device_links SET device=$2,restore_data=NULL WHERE secret_hash=$1", secretHash, device))
            await mark.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        return DeviceCredentials(player, device, town, 1, access, refresh, DeviceAccessSeconds);
    }
}

static class DeviceLinkPage
{
    public const string Html = """
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>Link AnimalTown</title>
          <link rel="stylesheet" href="/link.css">
          <script src="/link.js" defer></script>
        </head>
        <body>
          <main>
            <h1>Link AnimalTown</h1>
            <p id="notice">Only approve a code you can see on your own GameCube.</p>
            <form id="link" method="post">
              <label>GameCube code
                <input name="code" required inputmode="numeric" pattern="[0-9]{8}" maxlength="8" autocomplete="off" placeholder="8 digits">
              </label>
              <label id="town-code" hidden>Permanent town code
                <input name="townCode" disabled maxlength="47" autocomplete="off" placeholder="32 letters and digits" spellcheck="false">
              </label>
              <label>Account name
                <input name="name" required maxlength="16" autocomplete="username">
              </label>
              <label>Password
                <input name="password" type="password" required maxlength="128" autocomplete="current-password">
              </label>
              <small hidden>Use 12 to 128 characters for your password.</small>
              <button type="submit">Sign in and link town</button>
              <button type="button">Create a new account</button>
            </form>
            <p id="status" role="status"></p>
          </main>
        </body>
        </html>
        """;

    public const string Style = """
        * { box-sizing: border-box }
        body {
          margin: 0; color: #31483e; font: 1rem/1.45 system-ui, sans-serif;
          background: radial-gradient(#bbe7ca 3px, transparent 4px) 0 0/28px 28px #98d7bb;
        }
        main {
          width: min(94%, 26rem); margin: 5vh auto; padding: 1.5rem;
          border-radius: 2rem; background: #fff5dd; box-shadow: 4px 6px #31483e55;
        }
        h1 { margin: 0; font-size: 1.75rem; text-align: center }
        label { display: block; margin-top: .8rem; font-weight: 650 }
        input, button { width: 100%; padding: .7rem; font: inherit; color: inherit }
        input { border: 1px solid #827b64; border-radius: .65rem; margin-top: .2rem }
        input[name=code] { text-align: center; letter-spacing: .15em; font-size: 1.3rem }
        button { border: 0; border-radius: 2rem; margin-top: .7rem; background: #ece2c5; font-weight: 700 }
        button[type=submit] { background: #356954; color: white; margin-top: 1.3rem }
        button:disabled { opacity: .65 }
        #status { font-weight: 650; margin-bottom: 0 }
        #status:empty { margin: 0 }
        """;

    public const string Script = """
        const form = document.getElementById("link");
        const status = document.getElementById("status");
        const submit = form.querySelector("[type=submit]");
        const toggle = form.querySelector("[type=button]");
        const password = form.elements.password;
        const restoring = location.pathname === "/restore";
        if (restoring) {
          document.title = document.querySelector("h1").textContent = "Restore save";
          document.getElementById("notice").textContent =
            "Only one memory card can sync at a time. Restoring makes the card in this GameCube the synced card. Previously used cards will no longer sync. Only approve your own console.";
          document.getElementById("town-code").hidden = false;
          form.elements.townCode.disabled = false;
          form.elements.townCode.required = true;
          submit.textContent = "Sign in and approve restore";
          toggle.hidden = true;
        }
        let creating = false;
        const match = /^#code=([0-9]{8})$/.exec(location.hash);
        if (match) {
          form.elements.code.value = match[1];
          history.replaceState(null, "", location.pathname);
        }

        function setMode(register) {
          creating = register;
          password.autocomplete = register ? "new-password" : "current-password";
          password.minLength = register ? 12 : 0;
          form.querySelector("small").hidden = !register;
          submit.textContent = register ? "Create account and link town" : "Sign in and link town";
          toggle.textContent = register ? "Use an existing account" : "Create a new account";
          status.textContent = "";
        }
        toggle.addEventListener("click", () => setMode(!creating));

        form.addEventListener("submit", async event => {
          event.preventDefault();
          if (submit.disabled) return;
          const fields = new FormData(form);
          const townCode = restoring ? fields.get("townCode").replace(/[ -]/g, "").toUpperCase() : "";
          if (restoring && !/^[0-9A-F]{32}$/.test(townCode)) {
            status.textContent = "Enter the 32 characters from Account and service → Permanent town code.";
            return;
          }
          for (const field of form.elements) field.disabled = true;
          status.textContent = "Connecting…";
          let created = false;
          try {
            const login = await fetch(creating ? "/v1/auth/register" : "/v1/auth/token", {
              method: "POST",
              headers: { "Content-Type": "application/json" },
              body: JSON.stringify({ name: fields.get("name"), password: fields.get("password") })
            });
            if (!login.ok) {
              status.textContent = login.status === 401 ? "Check your account name and password."
                : login.status === 409 ? "That name is taken. Sign in or choose another name."
                : login.status === 400 ? "Check your name and password length."
                : "Please wait a moment and try again.";
              return;
            }
            created = creating;
            if (created) setMode(false);
            const { token } = await login.json();
            const approval = await fetch("/v1/account/link", {
              method: "POST",
              headers: { "Content-Type": "application/json", Authorization: "Bearer " + token },
              body: JSON.stringify({ code: fields.get("code"), townCode })
            });
            if (approval.ok) {
              form.reset();
              form.hidden = true;
              status.textContent = restoring
                ? "Return to AnimalTown and confirm the town and memory card to finish restoring."
                : "Link approved. Return to AnimalTown and wait for the memory card save. Deleting a town erases only the local copy. Cloud towns are deleted after more than four months without a sync.";
            } else {
              status.textContent = (created ? "Account created. " : "") + (approval.status === 404
                ? (restoring ? "Check the permanent town code, account and console request." : "Check the code and account, or request a new code on your GameCube.")
                : "Linking is temporarily unavailable. Try again.");
            }
          } catch {
            status.textContent = (created ? "Account created. " : "") + "Couldn't reach AnimalTown. Try again.";
          } finally {
            for (const field of form.elements) field.disabled = false;
          }
        });
        """;
}
