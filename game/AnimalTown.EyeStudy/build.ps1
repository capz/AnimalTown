param([ValidateSet('Auto','Docker','Native')][string]$Backend='Auto')
$ErrorActionPreference='Stop'
function Invoke-StudyDotnet {
    & dotnet @args
    if($LASTEXITCODE){throw "Eye study build failed in dotnet $($args[0])"}
}

Push-Location (Join-Path $PSScriptRoot '../..')
try {
    $root=(Get-Location).Path
    $work=Join-Path $root 'out/eye-study'
    New-Item -ItemType Directory -Force $work | Out-Null
    $source='assets/models/villagers/villager_cockerspaniel.glb'
    $tools='tools/AnimalTown.Tools'
    Invoke-StudyDotnet tool restore
    Invoke-StudyDotnet build $tools -c Release '-p:RestoreLockedMode=true'
    Invoke-StudyDotnet run --project $tools -c Release --no-build '--' prepare $root $source "$work/spaniel.glb" --villager-runtime
    # Keep portrait detail in this standalone experiment only. No changes to
    # the game's 128px villager limit, streaming pages or disc staging.
    $model="$work/spaniel.dndmodel"
    Invoke-StudyDotnet tool run dnd-assets '--' model "$work/spaniel.glb" $model --texture-limit 512 --mip-levels 1 --compile-gx-materials --allow-material-approximation
    Invoke-StudyDotnet run --project $tools -c Release --no-build '--' model-native $root $model

    # A byte initializer becomes static data in DolphinDotNet's native bundle.
    # This lets Dolphin boot a single DOL without mounting a data directory.
    $bytes=[IO.File]::ReadAllBytes($model) -join ','
    [IO.File]::WriteAllText("$work/Spaniel.g.cs","internal static class Spaniel { internal static byte[] Package() => new byte[] { $bytes }; }")
    Invoke-StudyDotnet build $PSScriptRoot -c Release '-p:RestoreLockedMode=true' "-p:DndBuildBackend=$Backend"
    Write-Host "Open $PSScriptRoot/bin/Release/net8.0/AnimalTown.EyeStudy.dol in Dolphin."
} finally {
    Pop-Location
}
