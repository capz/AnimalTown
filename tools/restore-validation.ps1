param([string]$Root=(Split-Path $PSScriptRoot -Parent),[switch]$VerifyOnly)
$ErrorActionPreference='Stop'
$Root=(Resolve-Path -LiteralPath $Root).Path
$pin=Get-Content -LiteralPath (Join-Path $Root 'validation.lock.json') -Raw|ConvertFrom-Json
if($pin.schema -ne 1 -or $pin.repository -cne 'capz/AnimalTown.Validation' -or $pin.commit -cnotmatch '^[0-9a-f]{40}$'){throw 'Invalid validation dependency pin'}
$workflow=[IO.File]::ReadAllText((Join-Path $Root '.github/workflows/releases.yml'))
$workflowPin=[regex]::Match($workflow,'uses:\s*capz/AnimalTown\.Validation/\.github/workflows/online\.yml@([a-f0-9]{40})')
if(!$workflowPin.Success -or $workflowPin.Groups[1].Value -cne $pin.commit){throw 'The online workflow and validation dependency must pin the same immutable revision'}
$checkout=Join-Path $Root 'out/validation/repository'
if(!(Test-Path -LiteralPath (Join-Path $checkout '.git'))){
    if($VerifyOnly){throw 'Restore and run the pinned validation before publishing'}
    New-Item -ItemType Directory -Force -Path $checkout|Out-Null
    & git -c "safe.directory=$checkout" -C $checkout init --quiet
    if($LASTEXITCODE){throw 'Could not initialize validation checkout'}
    & git -c "safe.directory=$checkout" -C $checkout config core.autocrlf false
    & git -c "safe.directory=$checkout" -C $checkout remote add origin ('https://github.com/'+$pin.repository+'.git')
    if($LASTEXITCODE){throw 'Could not configure validation checkout'}
}
$current=& git -c "safe.directory=$checkout" -C $checkout rev-parse --verify HEAD 2>$null
if($LASTEXITCODE -or $current -cne $pin.commit){
    if($VerifyOnly){throw 'Installed validation revision differs from the release pin'}
    if(& git -c "safe.directory=$checkout" -C $checkout status --porcelain --untracked-files=no){throw 'Validation checkout has local changes'}
    & git -c "safe.directory=$checkout" -C $checkout fetch --quiet --depth=1 origin $pin.commit
    if($LASTEXITCODE){throw 'Could not fetch the pinned validation revision'}
    & git -c "safe.directory=$checkout" -C $checkout checkout --quiet --detach $pin.commit
    if($LASTEXITCODE){throw 'Could not select the pinned validation revision'}
}
& (Join-Path $checkout 'Install-Validation.ps1') -SourceRoot $Root -VerifyOnly:$VerifyOnly
if($LASTEXITCODE){throw 'Pinned validation restore failed'}
