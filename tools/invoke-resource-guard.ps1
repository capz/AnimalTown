param(
    [string]$Root=(Split-Path $PSScriptRoot -Parent),
    [switch]$VerifyOnly,
    [string[]]$GuardArguments=@(),
    [string]$GuardRequest,
    [string]$GuardResult,
    [int]$MaximumSeconds=0
)
$ErrorActionPreference='Stop'
$Root=(Resolve-Path -LiteralPath $Root).Path
if($GuardRequest){
    # This child still performs every code and evidence check. The encoded
    # arguments carry no acceptance result or caller-provided capability.
    $GuardArguments=@([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($GuardRequest))|ConvertFrom-Json)
}
if(!$GuardRequest -and !$VerifyOnly -and $GuardArguments.Count -and $GuardArguments[0] -ceq 'verify'){
    $budgetIndex=[array]::IndexOf($GuardArguments,'--maximum-verification-seconds')
    $seconds=0
    if($budgetIndex -lt 0 -or $budgetIndex+1 -ge $GuardArguments.Count -or
       ![int]::TryParse($GuardArguments[$budgetIndex+1],[ref]$seconds) -or $seconds -le 0){throw 'Supply a positive total resource verifier deadline'}
    $MaximumSeconds=$seconds
}
if(!$GuardRequest -and !$VerifyOnly -and $MaximumSeconds -gt 0){
    $container=$null
    if($GuardArguments[0] -ceq 'verify'){$container='animaltown-resource-verify-'+[guid]::NewGuid().ToString('N')}
    if('--owned-container-name' -cin $GuardArguments){throw 'The source wrapper owns its verifier container name'}
    $childArguments=$GuardArguments
    if($container){$childArguments+=@('--owned-container-name',$container)}
    $request=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject @($childArguments) -Compress)))
    $resultRoot=Join-Path $Root ('out/resource-python/'+[guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $resultRoot|Out-Null
    $resultFile=Join-Path $resultRoot 'result.json'
    $start=[Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
    $start.UseShellExecute=$false;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    foreach($argument in @('-NoLogo','-NoProfile','-File',$PSCommandPath,'-Root',$Root,'-GuardRequest',$request,'-GuardResult',$resultFile)){[void]$start.ArgumentList.Add($argument)}
    $process=[Diagnostics.Process]::new();$process.StartInfo=$start
    $elapsed=[Diagnostics.Stopwatch]::StartNew()
    [void]$process.Start()
    $output=$process.StandardOutput.ReadToEndAsync();$errors=$process.StandardError.ReadToEndAsync()
    # Short waits return to the PowerShell engine so pipeline cancellation can
    # enter finally promptly even for a long measured scan budget.
    $completed=$false
    try{
        while(!$process.WaitForExit(200)){
            if($elapsed.Elapsed.TotalSeconds -ge $MaximumSeconds){throw 'Total resource verifier deadline elapsed; no release was authorized'}
        }
        if($elapsed.Elapsed.TotalSeconds -ge $MaximumSeconds){throw 'Total resource verifier deadline elapsed; no release was authorized'}
        $text=$output.GetAwaiter().GetResult();$failure=$errors.GetAwaiter().GetResult();$exit=$process.ExitCode
        if($exit -ne 0){throw 'Actual pinned resource guard refused the operation or is unavailable'}
        $record=Get-Item -LiteralPath $resultFile
        if($record.Length -le 0 -or $record.Length -gt 1048576 -or $record.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Invalid pinned guard result protocol'}
        # Information/diagnostic stdout never becomes a returned path. A fresh
        # private result file carries only this child's operation result.
        $values=@(Get-Content -LiteralPath $resultFile -Raw|ConvertFrom-Json)
        if($elapsed.Elapsed.TotalSeconds -ge $MaximumSeconds){throw 'Total resource verifier deadline elapsed; no release was authorized'}
        foreach($value in $values){if($value -isnot [string]){throw 'Invalid pinned guard result value'};Write-Output $value}
        $completed=$true
    }finally{
        if(!$completed){
        try{$process.Kill($true)}catch{}
        # Docker's daemon outlives a killed client. Clean only our unique name;
        # each cleanup process has its own bound and cannot authorize a release.
        if($container){foreach($arguments in @(@('stop','--time','5',$container),@('rm','--force',$container))){
            $cleanup=[Diagnostics.ProcessStartInfo]::new('docker')
            $cleanup.UseShellExecute=$false;$cleanup.RedirectStandardOutput=$true;$cleanup.RedirectStandardError=$true
            foreach($argument in $arguments){[void]$cleanup.ArgumentList.Add($argument)}
            $owned=[Diagnostics.Process]::new();$owned.StartInfo=$cleanup
            try{
                [void]$owned.Start();$null=$owned.StandardOutput.ReadToEndAsync();$null=$owned.StandardError.ReadToEndAsync()
                if(!$owned.WaitForExit([TimeSpan]::FromSeconds(6))){try{$owned.Kill($true)}catch{}}
            }catch{}finally{$owned.Dispose()}
        }}
        }
        $process.Dispose()
    }
    return
}
$source=(& git -C $Root rev-parse HEAD).Trim()
if($LASTEXITCODE -or $source -cnotmatch '^[0-9a-f]{40}$'){throw 'Cannot determine owning verifier source'}
if(& git -C $Root status --porcelain --untracked-files=normal){throw 'Resource guard requires a clean owning source checkout'}
$pin=((& git -C $Root show ($source+':validation.lock.json')) -join "`n")|ConvertFrom-Json
if($LASTEXITCODE -or $pin.schema -ne 1 -or $pin.repository -cne 'capz/AnimalTown.Validation' -or $pin.commit -cnotmatch '^[0-9a-f]{40}$'){throw 'Invalid committed verifier dependency'}
$working=Get-Content -LiteralPath (Join-Path $Root 'validation.lock.json') -Raw|ConvertFrom-Json
if($working.schema -ne $pin.schema -or $working.repository -cne $pin.repository -or $working.commit -cne $pin.commit){throw 'Working verifier dependency differs from owning Git'}
& (Join-Path $PSScriptRoot 'restore-validation.ps1') -Root $Root -VerifyOnly
$checkout=Join-Path $Root 'out/validation/repository'
$manifestBlob=(& git -c "safe.directory=$checkout" -C $checkout rev-parse ($pin.commit+':payload.json')).Trim()
if($LASTEXITCODE){throw 'Cannot determine immutable verifier manifest'}
$workingBlob=(& git -c "safe.directory=$checkout" -C $checkout hash-object --no-filters (Join-Path $checkout 'payload.json')).Trim()
if($LASTEXITCODE -or $workingBlob -cne $manifestBlob){throw 'Verifier manifest differs from its immutable Git blob'}
$manifest=((& git -c "safe.directory=$checkout" -C $checkout show ($pin.commit+':payload.json')) -join "`n")|ConvertFrom-Json
if($LASTEXITCODE){throw 'Cannot read the immutable verifier payload inventory'}
$expected=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach($row in $manifest.files){
    if($row.path.StartsWith('tools/') -or $row.path.StartsWith('docs/performance/')){
        [void]$expected.Add($row.path)
        $payload=Join-Path $checkout ('payload/'+$row.path)
        if((Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash.ToLowerInvariant() -cne $row.sha256){throw 'Executed verifier bytes differ from the immutable manifest'}
    }
}
foreach($folder in @('tools','docs/performance')){
    foreach($file in Get-ChildItem -LiteralPath (Join-Path $checkout ('payload/'+$folder)) -Force -Recurse){
        if($file.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Verifier payload contains a link'}
        if(!$file.PSIsContainer -and !$expected.Contains([IO.Path]::GetRelativePath((Join-Path $checkout 'payload'),$file.FullName).Replace('\','/'))){throw 'Verifier payload contains an undeclared file; use a clean pinned checkout'}
    }
}
if($VerifyOnly){return}
if(!$GuardArguments.Count){throw 'Supply an explicit pinned resource-guard operation'}
$pythonCache=Join-Path $Root ('out/resource-python/'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $pythonCache -Force|Out-Null
$bootstrap='import runpy,sys;sys.path.insert(0,sys.argv.pop(1));runpy.run_path(sys.argv.pop(1),run_name="__main__")'
$guard=Join-Path $checkout 'payload/tools/resource_release.py'
$result=& python3 -I -B -X "pycache_prefix=$pythonCache" -c $bootstrap (Join-Path $checkout 'payload/tools') $guard @GuardArguments
if($LASTEXITCODE){throw 'Actual pinned resource guard refused the operation or is unavailable'}
if($GuardResult){
    $resultPath=[IO.Path]::GetFullPath($GuardResult)
    $resultBase=[IO.Path]::GetFullPath((Join-Path $Root 'out/resource-python'))+[IO.Path]::DirectorySeparatorChar
    if(!$GuardRequest -or !$resultPath.StartsWith($resultBase,[StringComparison]::Ordinal) -or (Test-Path -LiteralPath $resultPath)){throw 'Invalid owned guard result path'}
    [IO.File]::WriteAllText($resultPath,(ConvertTo-Json -InputObject @($result) -Compress))
    return
}
return $result
