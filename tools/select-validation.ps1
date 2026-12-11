param([string]$BaseRef='',[switch]$Full,[switch]$ForceRelease,[switch]$WorkingTree,[string]$OutputPath='out/validation-plan.json',[string]$GitHubOutput='',[switch]$SkipPolicyChecks,[switch]$SelectivePullRequest,[switch]$ShadowSelectivePullRequest)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
Set-Location (Split-Path $PSScriptRoot -Parent)
. ./tools/validation-plan.ps1
. ./tools/version.ps1
$commit=(& git rev-parse HEAD).Trim()
if($SelectivePullRequest -and (!$BaseRef -or $WorkingTree -or $ForceRelease)){
    throw 'Selective PR validation requires an explicit comparison base and a committed, non-release candidate'
}
if($ShadowSelectivePullRequest -and !$SelectivePullRequest){throw 'Shadow mode requires selective PR validation'}
if(!$Full -and !$BaseRef){$anchor=if($WorkingTree){'HEAD'}else{'HEAD^'};$BaseRef=Get-ReleaseAnchor (Get-Location).Path $anchor;if(!$BaseRef){$Full=$true;$BaseRef=''}}
$paths=@()
if(!$Full){
    & git merge-base --is-ancestor $BaseRef HEAD
    if($LASTEXITCODE){$Full=$true}else{$paths=@(& git diff --no-renames --name-only $BaseRef HEAD);if($LASTEXITCODE){throw 'Cannot determine changed paths'}}
}
if($WorkingTree){$paths+=@(& git diff --no-renames --name-only HEAD);if($LASTEXITCODE){throw 'Cannot inspect tracked working changes'};$paths+=@(& git ls-files --others --exclude-standard);if($LASTEXITCODE){throw 'Cannot inspect untracked changes'}}
$plan=Get-ValidationPlan -ChangedPaths @($paths|Sort-Object -Unique) -Full:$Full -ForceRelease:$ForceRelease -Commit $commit -BaseRef $BaseRef
$lane=if($plan.release){'release-pair'}elseif($plan.checks){'selected-host'}else{'policy-only'}
$reason=if($plan.release){'The diff requires both console profiles or this is a release run.'}elseif($plan.checks){'Only affected host suites are needed.'}else{'No runtime suites selected by the change plan.'}
if($SelectivePullRequest -and !$plan.full -and $plan.release -and
   $plan.backend -and $plan.checks -and !$plan.onlineCandidate -and
   (Get-ServerOnlyPullRequestLane -ChangedPaths $paths)){
    # Inspect raw Git modes too: --diff-filter=M alone permits chmod changes.
    $raw=@(& git diff --no-renames --no-abbrev --raw $BaseRef HEAD)
    if($LASTEXITCODE){throw 'Cannot determine changed file types'}
    $regularModifications=$raw.Count -eq $paths.Count -and !($raw -cnotmatch '^:100644 100644 [a-f0-9]{40} [a-f0-9]{40} M\t')
    if($regularModifications){
        if($ShadowSelectivePullRequest){
            $reason='Shadow: eligible for backend-only validation; both console profiles still run.'
        }else{
            $plan.release=$false
            $lane='backend-only'
            $reason='Only allowlisted server implementation files changed; PostgreSQL integration runs, both console profiles qualify on main.'
        }
    }
}
$plan | Add-Member -NotePropertyName prLane -NotePropertyValue $lane
$plan | Add-Member -NotePropertyName prLaneReason -NotePropertyValue $reason
$parent=Split-Path $OutputPath -Parent;if($parent){New-Item -ItemType Directory -Path $parent -Force|Out-Null}
[IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath,(Get-Location).Path),($plan|ConvertTo-Json -Depth 5)+"`n")
if($GitHubOutput){
    foreach($key in @('release','checks','policy')){
        Add-Content -LiteralPath $GitHubOutput -Value ($key+'='+$plan.$key.ToString().ToLowerInvariant())
    }
}
Write-Host "Validation lane: $lane. $reason"
Write-Host "Validation: managed=$($plan.managed -join ',') rendering=$($plan.rendering -join ',') tooling=$($plan.tooling -join ',') native=$($plan.native -join ',') resources=$($plan.resources -join ',') backend=$($plan.backend); release=$($plan.release)"
if($plan.policy -and !$SkipPolicyChecks){
    & ./tools/restore-validation.ps1
    if($LASTEXITCODE){throw 'Pinned validation must verify before policy checks'}
    & ./tests/validation-plan.ps1;& ./tests/validation-selection.ps1;& ./tests/versioning.ps1
}
$global:LASTEXITCODE=0
