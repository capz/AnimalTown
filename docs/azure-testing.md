# Azure testing deployment

AnimalTown uses the existing Linux VM `vm-animaltown-dev` in
`rg-animaltown-dev`, subscription `dba813c9-e444-43b5-b14b-06ea20be81d3`.
The compiled .NET backend includes the `/link` web pages, account/control
HTTP endpoints and multiplayer WebSocket endpoint. They deploy together from
one `AnimalTown-server-VERSION.zip` release asset.

## Deployment behavior

The **Azure test deployment** workflow selects the newest successful `main`
build from **Build and release** (a push or manual workflow run) that has a
published main release and a SHA-256 digest for its server ZIP. Drafts, branch prereleases and unsuccessful
builds are excluded. It deploys that published binary; it does not rebuild the
backend or create a separate web application.

Updates start only between **21:00 inclusive and 02:00 exclusive in
`Europe/Amsterdam`**. Both the workflow selector and VM updater check the local
window, including daylight-saving changes. A successful build outside the
window remains eligible for a later scheduled run. The schedule checks every
15 minutes around the window; GitHub can delay scheduled jobs. **Run workflow**
can request an additional check, but does not bypass the window.

The VM stays on demand. A stopped or deallocated VM is skipped, and the newest
passing published build remains queued. Start the VM when a test session is
needed. This workflow does not start, stop or deallocate it, and does not
restrict access to a service that is already running. Existing Azure shutdown
settings still apply. Deallocation stops compute billing; disks and other
retained Azure resources can still incur charges.

The VM updater verifies the downloaded ZIP's digest and `BUILD.txt` version,
source commit and clean-build identity before using it. It keeps releases under
`/opt/animaltown/releases`, a `current` link under `/opt/animaltown`, persistent
launcher settings/backups in
`/opt/animaltown/releases/AnimalTown-online-data`, and the existing Compose
project's `town-data` Docker volume. It takes a database backup before replacing
a running release and stops its connector before starting the candidate.
A candidate must pass health checks before it becomes current.

If a candidate fails, the updater attempts to restart the preceding application.
It does not automatically restore the database: schema initialization can have
already run, and restoring an older dump could discard new account or town
writes. Retain the backup and investigate schema compatibility if the preceding
application cannot run against the updated database.

## Connect GitHub Actions to Azure

Use an Azure administrator session for this one-time setup. The deployment uses
GitHub OIDC, so no client secret or long-lived Azure password belongs in GitHub.
The following creates a user-assigned managed identity with permission scoped to
the existing VM. These are setup commands, not commands run by the deployment
workflow.

```bash
az account set --subscription dba813c9-e444-43b5-b14b-06ea20be81d3
az identity create --resource-group rg-animaltown-dev --name id-animaltown-github
az identity federated-credential create \
  --resource-group rg-animaltown-dev \
  --identity-name id-animaltown-github \
  --name github-animaltown-test \
  --issuer https://token.actions.githubusercontent.com \
  --subject 'repo:capz@345101/AnimalTown@1442982904:environment:azure-animaltown-test' \
  --audiences api://AzureADTokenExchange

animaltown_principal_id=$(az identity show \
  --resource-group rg-animaltown-dev --name id-animaltown-github \
  --query principalId -o tsv)
az role assignment create \
  --assignee-object-id "$animaltown_principal_id" \
  --assignee-principal-type ServicePrincipal \
  --role 'Virtual Machine Contributor' \
  --scope /subscriptions/dba813c9-e444-43b5-b14b-06ea20be81d3/resourceGroups/rg-animaltown-dev/providers/Microsoft.Compute/virtualMachines/vm-animaltown-dev

az identity show --resource-group rg-animaltown-dev --name id-animaltown-github \
  --query '{clientId:clientId,tenantId:tenantId}' -o json
```

If Azure sign-in reports `AADSTS700213`, compare the subject shown in the
workflow's `azure/login` log with the credential's subject. To correct an
existing `github-animaltown-test` credential in place, use the same resource
group, identity and subject with `az identity federated-credential update`.

The VM role permits reading power state and executing Azure Run Command. It is
scoped to this VM; the workflow needs no subscription-wide contributor grant.
Role propagation can take several minutes. The VM's Azure Linux Agent must be
running for Run Command to work.

In the repository's **Settings → Environments**, create
`azure-animaltown-test`, limit its deployment branch to `main`, and add these
**environment variables** from the final identity output:

| Variable | Value |
| --- | --- |
| `AZURE_CLIENT_ID` | Managed identity `clientId` |
| `AZURE_TENANT_ID` | Managed identity `tenantId` |

Add any required reviewers according to the test environment's access policy.
A reviewer wait can carry a job past the test window; the VM updater checks the
window again before replacing the running application.

## Prepare the existing VM

The updater runs as root through Azure Run Command. It requires Docker with
Compose v2, PowerShell 7 (`pwsh`), Python 3, CA certificates and timezone data.
It deliberately fails when prerequisites are missing rather than changing the
VM's package sources during an application update.

For Ubuntu **24.04**, run the installation commands in an SSH session on
`vm-animaltown-dev` or in its Azure portal **Run command → RunShellScript**.
Run Command executes as root on the VM. If you use Azure Cloud Shell, invoke
Run Command with `az vm run-command invoke` to send the script to the VM.

```bash
curl --fail --show-error --location \
  https://packages.microsoft.com/config/ubuntu/24.04/packages-microsoft-prod.deb \
  --output /tmp/animaltown-packages-microsoft-prod.deb
sudo dpkg -i /tmp/animaltown-packages-microsoft-prod.deb
sudo apt-get update
sudo apt-get install -y docker.io docker-compose-v2 powershell python3 tzdata ca-certificates
sudo systemctl enable --now docker
sudo docker compose version
pwsh --version
python3 --version
```

Check `/etc/os-release` first. For another distribution or Ubuntu release,
follow its supported [PowerShell installation instructions](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-linux)
and [Docker installation instructions](https://docs.docker.com/engine/install/).
The backend itself runs in the release's .NET 10 ASP.NET container image; no
separate host .NET SDK is required.

The VM needs outbound HTTPS for release and container downloads and outbound
TCP 7844 for the Cloudflare connector. No inbound application or PostgreSQL port
needs to be opened for the named tunnel. Retain the VM's existing administrative
access restrictions.

## Preserve the service and its data

Use the existing Cloudflare named tunnel for
`animaltown.dolphindotnet.dev`, with its service route set to
`http://backend:8080`. The route must allow HTTPS and WebSocket upgrades without
a Cloudflare Access browser prompt. Run only one connector/backend stack against
this hostname. Stop the preceding test instance's connector before bringing up
the Azure replacement.

Place the tunnel token privately at
`/etc/animaltown/cloudflare-tunnel.token`, owned by root with mode `0600`.
Use an approved secure file transfer or enter it interactively on the VM. For
example, in an interactive Bash session:

```bash
sudo install -d -m 0700 /etc/animaltown
read -r -s -p 'Cloudflare tunnel token: ' animaltown_tunnel_token
printf '\n'
test -n "$animaltown_tunnel_token" || { echo 'No token entered; existing file retained.'; exit 1; }
sudo install -m 0600 /dev/null /etc/animaltown/cloudflare-tunnel.token
printf '%s' "$animaltown_tunnel_token" | sudo tee /etc/animaltown/cloudflare-tunnel.token >/dev/null
unset animaltown_tunnel_token
sudo chown root:root /etc/animaltown/cloudflare-tunnel.token
sudo chmod 0600 /etc/animaltown/cloudflare-tunnel.token
```

The token value must not appear in Git, Actions logs, chat, shell history or Run
Command parameters. The updater copies it into the private persistent data
folder for the existing runtime launcher.

Before migrating an existing test service, make and verify a database backup
using its `online-poc.ps1` launcher. Stop the old host's connector before starting
one on Azure. Keep automatic deployment disabled while migrating.

Adopt the **original compiled release before launching or restoring its Compose
stack on the VM**. The updater refuses to replace project containers without a
recorded current release. Obtain the exact original server ZIP, its full source
SHA from `BUILD.txt`/release metadata, and its SHA-256 digest from the GitHub
release asset metadata. In a Bash setup session, replace the placeholders below;
these values are release identities, not secrets:

```bash
animaltown_original_sha='<original-40-character-source-SHA>'
animaltown_original_digest='<original-64-character-asset-SHA256>'
animaltown_original_archive='/private/path/AnimalTown-server-VERSION.zip'
[[ "$animaltown_original_sha" =~ ^[0-9a-f]{40}$ ]] || exit 1
[[ "$animaltown_original_digest" =~ ^[0-9a-f]{64}$ ]] || exit 1
printf '%s  %s\n' "$animaltown_original_digest" "$animaltown_original_archive" | sha256sum --check || exit 1
animaltown_original_release="/opt/animaltown/releases/$animaltown_original_sha"
sudo install -d /opt/animaltown/releases
sudo mkdir "$animaltown_original_release" || exit 1
sudo python3 -m zipfile -e "$animaltown_original_archive" "$animaltown_original_release" || exit 1
grep -qxF "Server source: $animaltown_original_sha" "$animaltown_original_release/BUILD.txt" || exit 1
grep -qxF 'Dirty: False' "$animaltown_original_release/BUILD.txt" || exit 1
printf '%s\n' "$animaltown_original_digest" | sudo tee "$animaltown_original_release/.asset-sha256" >/dev/null
sudo ln -sT "$animaltown_original_release" /opt/animaltown/current || exit 1
sudo install -d -m 0700 /opt/animaltown/releases/AnimalTown-online-data
sudo install -m 0600 /private/path/private.env /opt/animaltown/releases/AnimalTown-online-data/private.env
sudo install -m 0600 /etc/animaltown/cloudflare-tunnel.token /opt/animaltown/releases/AnimalTown-online-data/cloudflare-tunnel.token
```

Use the transferred original `private.env`, including its database password.
The commands intentionally refuse an existing release directory or `current`
link; inspect an existing installation rather than overwriting it. Check the
original archive's `Version:` line against its release metadata as well.

Restore the verified backup through the adopted original launcher, following
[the backup and restore procedure](online-poc-running.md):

```bash
sudo pwsh -NoLogo -NoProfile -File "$animaltown_original_release/online-poc.ps1" \
  -Action Restore -BackupFile /private/path/verified-town.dump \
  -RestoreDatabase animaltown_restore_migration
```

In the private settings file, select the restored database with
`ONLINE_POC_DATABASE=animaltown_restore_migration`, then start the original
release during the test window:

```bash
sudo pwsh -NoLogo -NoProfile -File "$animaltown_original_release/online-poc.ps1" \
  -EnablePlay -TunnelHostname animaltown.dolphindotnet.dev
```

This uses the fixed `animaltown-online-poc` Compose project and its `town-data`
volume, records the original application for backup/rollback, and lets the next
automated update retain the restored records. Verify the original service's
accounts and towns before enabling updates. Do not treat a fresh empty database
as a continuation of a linked town: pending travel and card recovery depend on
the original backend identities. Keep the source data until account, town and
recovery continuity have been checked.

## Enable and verify

After the identity, VM prerequisites, private token and any data migration are
ready, add the **repository Actions variable**
`AZURE_TEST_DEPLOY_ENABLED` with value `true`. Leave it unset or set to `false`
until setup is complete. Environment identity variables are read by the deploy
job; the repository enable variable is read before that job starts.

During the test window, start the VM and run **Actions → Azure test deployment
→ Run workflow** on `main`, or wait for the next scheduled check. Inspect the
workflow summary for the deployed version and source commit. A skipped,
queued or failed job is not a successful deployment.

Verify the actual Azure-hosted service before recording acceptance:

- `/health` must return the AnimalTown server health response.
- `/link` must render the existing pairing page; capture an in-app screenshot
  from that live page after confirming Azure is the active connector.
- Exercise account linking and the public multiplayer HTTPS/WebSocket route
  with the intended test clients. HTTP health alone does not qualify gameplay.
- Confirm existing accounts, towns and pending recovery records remain usable.

Record the exact deployed version/commit alongside screenshots and test results.
See [online PoC running](online-poc-running.md) for client setup and manual
emulator/physical-adapter qualification. The deployment workflow does not enable
online play in standard console builds or replace those qualification gates.
