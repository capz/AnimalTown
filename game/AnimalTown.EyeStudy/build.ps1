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
    $tools='tools/AnimalTown.Tools'
    $dll="$tools/bin/Release/net8.0/AnimalTown.Tools.dll"
    Invoke-StudyDotnet run --project tools/AnimalTown.EyeStudyChecks -c Release '-p:RestoreLockedMode=true'
    Invoke-StudyDotnet build $tools -c Release '-p:RestoreLockedMode=true'
    & ./tools/stage-model-converter.ps1
    Invoke-StudyDotnet $dll eye-study $root
    foreach($name in (Get-Content "$work/models.txt")){
        Invoke-StudyDotnet out/model-converter/DolphinDotNet.Assets.dll model "$work/$name.glb" "$work/$name.dndmodel" --texture-limit 128 --mip-levels 1 --compile-gx-materials --allow-material-approximation
    }
    Invoke-StudyDotnet $dll eye-study-pack $root
    Invoke-StudyDotnet build $PSScriptRoot -c Release '-p:RestoreLockedMode=true' "-p:DndBuildBackend=$Backend"
    Write-Host "Open $PSScriptRoot/bin/Release/net8.0/AnimalTown.EyeStudy.dol in Dolphin."
} finally {
    Pop-Location
}
