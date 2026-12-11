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
needed. The workflow leaves VM power management to Azure. The existing
Cloudflare connector timer enforces the same public test window. Deallocation stops compute billing; disks and other
retained Azure resources can still incur charges.

The updater verifies the downloaded ZIP's SHA-256 digest and `BUILD.txt` source,
version and clean-build identity. It keeps verified bundles in
`/opt/animaltown/releases`, with `/opt/animaltown/current` pointing to the release
that passed both local and public health checks. Before replacing the backend
container, it saves a private PostgreSQL dump under `/opt/animaltown/backups`.
The database and Cloudflare connector keep running in the existing Compose
project during the update.

If a candidate fails, the updater starts the previous backend. On the first
update the rollback uses the original source-built image already on the VM.
Later rollbacks use the prior verified ZIP. Schema initialization can have
already run when a candidate fails. Retain the dump for manual recovery and
check schema compatibility if the previous backend cannot start.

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
Compose v2, Python 3.11 or later, CA certificates and timezone data.
It deliberately fails when prerequisites are missing rather than changing the
VM's package sources during an application update.

For Ubuntu **24.04**, run the installation commands in an SSH session on
`vm-animaltown-dev` or in its Azure portal **Run command → RunShellScript**.
Run Command executes as root on the VM. If you use Azure Cloud Shell, invoke
Run Command with `az vm run-command invoke` to send the script to the VM.

```bash
sudo apt-get update
sudo apt-get install -y docker.io docker-compose-v2 python3 tzdata ca-certificates
sudo systemctl enable --now docker
sudo docker compose version
python3 --version
```

Check `/etc/os-release` first. For another distribution or Ubuntu release,
follow its [Docker installation instructions](https://docs.docker.com/engine/install/).
The backend itself runs in the release's .NET 10 ASP.NET container image; no
separate host .NET SDK is required.

The VM needs outbound HTTPS for release and container downloads and outbound
TCP 7844 for the Cloudflare connector. No inbound application or PostgreSQL port
needs to be opened for the named tunnel. Retain the VM's existing administrative
access restrictions.

## Preserve the service and its data

Azure staging uses `animaltown-dev.dolphindotnet.dev` and the existing tunnel
route to `http://backend:8080`. Its active `animaltown-tunnel-window.timer`
starts or stops the named connector based on Amsterdam time. The token stays in
`/opt/animaltown/tunnel.token`, where the timer already reads it. Keep the
private `stack.env`, original Compose configuration under `src/build`, and
PostgreSQL `town-data` Docker volume on the VM. The updater uses that existing
Compose project and replaces its `backend` service alone.

The initial rollout expects the existing, running source-built backend and
PostgreSQL database. The source-built image must stay on the VM for rollback
until the first verified deployment is healthy. Each later rollout checks that
the running backend was started from the marked current release. If the check
reports a different Compose source, inspect the running stack before retrying.

## Select the staging channel on a test console

In an online-enabled build, open **Options → Online channel** on the title
screen. Use Left/Right to choose **Prod** (`https://animaltown.dolphindotnet.dev`)
or **Staging** (`https://animaltown-dev.dolphindotnet.dev`), then press A to
apply. The title screen shows the active channel and exact build version.
Offline builds show that online channels are unavailable.

The choice is saved on the selected memory card. Use a separate test card and
link that town to staging; the switch refuses to rewrite the address on a card
with online credentials or recovery data. To return to a linked production
town, use its original card. Existing custom HTTPS origins still work and are
shown as **Custom**. Changing channel does not update the client build or
modify the certificate trust bundle.

## Enable and verify

Once the identity, VM prerequisites and existing staging stack are ready, add the **repository Actions variable**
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
