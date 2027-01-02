param([string]$Root=(Split-Path $PSScriptRoot -Parent))
$ErrorActionPreference='Stop'
Set-Location $Root
. ./tools/version.ps1
$identity=Get-BuildVersion (Get-Location).Path
Write-VersionMetadata $identity (Get-Location).Path
dotnet publish server/AnimalTown.Server -c Release -o out/server
if ($LASTEXITCODE -ne 0) { throw 'Server publish failed' }
if (!(Test-Path -LiteralPath 'out/server/Sqids.dll')) { throw 'Published server is missing the town code encoder' }
Copy-Item -LiteralPath tools/online-poc.ps1 -Destination out/server/online-poc.ps1 -Force
Copy-Item -LiteralPath tools/online-account.ps1 -Destination out/server/online-account.ps1 -Force
$publishedCompose=[IO.File]::ReadAllText((Join-Path $Root 'build/online.compose.yml'))
$sourceBuild="    build:`n      context: ..`n      dockerfile: server/AnimalTown.Server/Dockerfile"
$runtime="    image: mcr.microsoft.com/dotnet/aspnet:10.0`n    working_dir: /app`n    volumes: ['./:/app:ro']`n    command: [dotnet, AnimalTown.Server.dll]"
if(!$publishedCompose.Replace("`r",'').Contains($sourceBuild)){throw 'Published backend compose template changed'}
[IO.File]::WriteAllText((Join-Path $Root 'out/server/online.compose.yml'),$publishedCompose.Replace("`r",'').Replace($sourceBuild,$runtime))
[IO.File]::WriteAllText((Join-Path $Root 'out/server/ONLINE-PLAY.txt'),@'
AnimalTown online PoC backend

Extract this complete backend ZIP. In PowerShell 7 run:
  ./online-poc.ps1 -EnablePlay

Docker runs persistent PostgreSQL, this exact compiled backend and a Cloudflare
Tunnel. For a stable hostname, create a named Cloudflare Tunnel and save its
connector token as cloudflare-tunnel.token in AnimalTown-online-data, or set
ONLINE_POC_TUNNEL_TOKEN from a secret store. Start with -TunnelHostname
YOUR-HOSTNAME. Once Cloudflare sees the connector, enter http://backend:8080 in
the Service URL field when publishing the hostname. Docker stays up if the
first route check times out.
Run -Action Status -TunnelHostname YOUR-HOSTNAME after adding the route.
Without named tunnel settings, the launcher uses a temporary Quick Tunnel.
Keep the computer and tunnel running for unattended guests. Enter the printed hostname using
Online > Link account / service on the console and approve its /link page.
For town visits, open Friendly towns at the helipad, share one short code,
then use Add by code and accept the invitation under Requests on the other
console. Open the destination gate separately.
The optional online-account.ps1 helper manages account friendships. It prompts
for a password and never saves account tokens.
  ./online-account.ps1 -Origin https://YOUR-SERVICE -Name Mira -Action Register
  ./online-account.ps1 -Origin https://YOUR-SERVICE -Name Mira -Action AddFriend -Target OTHER-ACCOUNT-ID
Each friend adds the other's account ID. Use -Action Friends to check mutual
status. The same tool supports Block/Unblock and Devices/RevokeDevice.

Where the container runtime image cannot be downloaded, install the .NET 10
runtime and cloudflared, then run:
  ./online-poc.ps1 -HostRuntime -Cloudflared cloudflared -EnablePlay
For a named tunnel in this mode, enter http://127.0.0.1:5190 in Cloudflare's
Service URL field, using the backend port recorded in private.env if different.
Keep that terminal open. Ctrl+C stops its backend and child tunnel.

Private settings and backups live in AnimalTown-online-data beside this
extracted directory. Keep that folder and the Docker volume across updates.
Use -Action Stop to stop without erasing data; -Action Status reports it.
Use -Action Backup, then verify with -Action Restore -BackupFile PATH
-RestoreDatabase animaltown_restore_check. Restore refuses an existing database
and never replaces the running one. See the repository's online-poc-running.md
for selecting restored data and the exact acceptance/hardware requirements.

Without -EnablePlay, player mutation commands remain disabled. A new tunnel
hostname requires explicit configuration and relinking. Keep pending card
recovery records: never erase them to work around a connection failure.
'@)
$commit=(& git rev-parse HEAD).Trim()
$dirty=[bool](& git status --porcelain --untracked-files=normal)
[IO.File]::WriteAllText((Join-Path (Get-Location) 'out/server/BUILD.txt'),"Version: $($identity.version)`nServer source: $commit`nDirty: $dirty`nRuntime: .NET 10`nBuild image: $env:ANIMALTOWN_BUILD_IMAGE`n")
