param(
    [ValidateSet('all','tests','checks','build','game','server','package','publish','release')][string]$Target='all',
    [switch]$TmemBenchmark,
    [switch]$OnlinePlay, # Accepted for compatibility with existing build commands.
    [switch]$PrepareResources,
    [string]$ResourceInputs,
    [string]$GuestInputs,
    [string]$ResourceMainCommit,
    [string]$ResourceVerifierImage,
    [int]$ResourceVerifierSeconds=0,
    [string]$ResourcePublicationBinding
)
$ErrorActionPreference='Stop'
if(!$IsLinux){throw 'Run this entry point inside the Linux build image'}
if($PrepareResources -and $Target -in @('publish','release')){
    throw 'Prepare the resource package first; publish only from its verified handoff'
}
Set-Location (Split-Path $PSScriptRoot -Parent)
$plan='out/validation-plan.json'
if($Target -in @('all','release','tests','checks','game')){
    if($Target -in @('all','release','tests') -or !(Test-Path $plan)){
        & ./tools/select-validation.ps1 -Full -SkipPolicyChecks:($Target -eq 'game')
    }
    $validation=Get-Content -LiteralPath $plan -Raw|ConvertFrom-Json
    if($validation.schema -ne 4 -or $validation.commit -ne (& git rev-parse HEAD).Trim()){throw 'Stale validation plan; regenerate it for this commit'}
    $runTests=$Target -ne 'game'
    if($runTests){
        if($validation.backend -and !$env:ANIMALTOWN_TEST_CONNECTION){throw 'A disposable PostgreSQL test database is required; use build/compose.yml'}
        & ./tools/test-changes.ps1 -NativeInProcess -ValidationPlan $plan -ConsoleCandidate:($Target -ne 'checks')
    }
    if($Target -ne 'checks'){& ./tools/build-game.ps1 -NativeInProcess -ValidationPlan $plan -RunNativeTests:$runTests -TmemBenchmark:$TmemBenchmark}
}
if($Target -in @('all','release','build','server')){& ./tools/build-server.ps1}
if($Target -in @('all','release','build','package')){
    if($PrepareResources){
        & ./tools/publish-release.ps1 -PrepareOnly -ResourceMainCommit $ResourceMainCommit -ResourceInputs $ResourceInputs -GuestInputs $GuestInputs
    }else{
        & ./tools/publish-release.ps1 -PackageOnly
    }
}
if($Target -in @('publish','release')){
    $resource=@{}
    if($ResourceInputs -or $GuestInputs -or $ResourceMainCommit -or $ResourceVerifierImage -or $ResourceVerifierSeconds -or $ResourcePublicationBinding){
        $resource=@{
            ResourceInputs=$ResourceInputs;GuestInputs=$GuestInputs;ResourceMainCommit=$ResourceMainCommit
            ResourceVerifierImage=$ResourceVerifierImage;ResourceVerifierSeconds=$ResourceVerifierSeconds
            ResourcePublicationBinding=$ResourcePublicationBinding
        }
    }
    & ./tools/publish-release.ps1 -PublishOnly @resource
}
