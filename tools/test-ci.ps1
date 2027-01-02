# Keep this gate independent of Docker, PostgreSQL and native console packaging.
param([switch]$PlanOnly)
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
# Regenerate the same plan on the clean release runner for the published record.
. ./tools/validation-plan.ps1
$plan=Get-ValidationPlan -Commit (git rev-parse HEAD).Trim() -ForceRelease
$plan.managed=@('ui','menu','text','dialogue')
$plan.resources=@('memory')
$plan.tooling=@('authored-model','model-memory')
$plan.native=@('model-metadata','runtime-policy')
$plan.checks=$true
$plan.policy=$true
$path='out/ci-plan.json'
if($PlanOnly){$path='out/validation-plan.json'}
New-Item -ItemType Directory -Force out | Out-Null
$plan | ConvertTo-Json -Depth 5 | Set-Content $path
if($PlanOnly){return}

& ./tools/restore-validation.ps1
& ./tests/versioning.ps1
& ./tests/release-publish.ps1

function Invoke-DotNet {
    & dotnet @args
    if($LASTEXITCODE){throw "dotnet $args failed ($LASTEXITCODE)"}
}
Invoke-DotNet restore game/AnimalTown.GameCube --locked-mode
foreach($depot in 'false','true'){
    Invoke-DotNet build game/AnimalTown.GameCube -c Release --no-restore "-p:DepotProfile=$depot"
}
Invoke-DotNet build server/AnimalTown.Server -c Release '-p:RestoreLockedMode=true'
& ./tools/test-changes.ps1 -ValidationPlan $path -NativeInProcess
# With no server argument the online suite exercises local fixtures and movement only.
Invoke-DotNet run --project tests/AnimalTown.OnlineChecks -c Release
if($IsLinux){
    & bash tools/test-mem1.sh
    if($LASTEXITCODE){throw 'MEM1 AOT or native smoke checks failed'}
}
