param([string]$Root=(Split-Path $PSScriptRoot -Parent),[switch]$VerifyOnly)
$ErrorActionPreference='Stop'
$Root=(Resolve-Path -LiteralPath $Root).Path
$pin=Get-Content -LiteralPath (Join-Path $Root 'validation.lock.json') -Raw|ConvertFrom-Json
if($pin.schema -ne 1 -or $pin.repository -cne 'capz/AnimalTown.Validation' -or $pin.commit -cnotmatch '^[0-9a-f]{40}$'){throw 'Invalid validation dependency pin'}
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
if(& git -c "safe.directory=$checkout" -C $checkout status --porcelain --untracked-files=normal){
    throw 'The pinned validation checkout has local changes'
}
$installer=Join-Path $checkout 'Install-Validation.ps1'
# A reused checkout can still contain C# files that the new harness has
# dropped. MSBuild includes them via its default glob. Move only unmodified
# copies from the last successful installation out of the source tree.
$receipt=Join-Path $Root 'out/validation/validation-harness.json'
if(!$VerifyOnly -and (Test-Path -LiteralPath $receipt)){
    $prior=(Get-Content -LiteralPath $receipt -Raw|ConvertFrom-Json).validationCommit
    if($prior -cmatch '^[0-9a-f]{40}$' -and $prior -cne $pin.commit){
        $previous=& git -c "safe.directory=$checkout" -C $checkout show "${prior}:payload.json" 2>$null
        if(!$LASTEXITCODE){
            $paths=(Get-Content -LiteralPath (Join-Path $checkout 'payload.json') -Raw|ConvertFrom-Json).files.path
            $archive=Join-Path $Root ("out/validation/retired/"+$prior+"-"+[guid]::NewGuid().ToString('N'))
            foreach($entry in ($previous|ConvertFrom-Json).files){
                $path=$entry.path
                if($path -in $paths -or $path -cnotmatch '^(tests/|tools/|build/|docs/performance/)[A-Za-z0-9_./-]+$' -or $path.Split('/') -contains '..'){continue}
                $file=Join-Path $Root $path
                if(!(Test-Path -LiteralPath $file -PathType Leaf) -or (& git -C $Root ls-files -- $path)){continue}
                if($LASTEXITCODE){throw "Could not check source ownership for $path"}
                if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.sha256){continue}
                $target=Join-Path $archive $path
                New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent)|Out-Null
                Move-Item -LiteralPath $file -Destination $target
            }
        }
    }
}
& $installer -SourceRoot $Root -VerifyOnly:$VerifyOnly
if($LASTEXITCODE){throw 'Pinned validation installation or verification failed'}
if(!$VerifyOnly){
    & $installer -SourceRoot $Root -VerifyOnly
    if($LASTEXITCODE){throw 'Installed validation hashes or source receipt failed verification'}
}
