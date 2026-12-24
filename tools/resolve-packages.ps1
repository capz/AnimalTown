# Single resolver for compiler/native support; never writes to the NuGet cache.
$ErrorActionPreference='Stop'
$packageProject=Join-Path (Split-Path $PSScriptRoot -Parent) 'game/AnimalTown.GameCube/AnimalTown.GameCube.csproj'
& dotnet restore $packageProject --locked-mode
if($LASTEXITCODE){throw 'Pinned package restore failed'}
$packageRoot=(& dotnet msbuild $packageProject -nologo -getProperty:_DndPackageRoot).Trim()
if($LASTEXITCODE -or !(Test-Path "$packageRoot/tools/compiler/DolphinDotNet.Compiler.dll")){throw 'Packaged compiler not resolved'}
$sdkRoot=$packageRoot
$sdkNative=Join-Path (Split-Path $PSScriptRoot -Parent) 'out/sdk-native'
New-Item -ItemType Directory -Force -Path $sdkNative|Out-Null
foreach($folder in @('include','source')){Copy-Item -LiteralPath "$sdkRoot/tools/compiler/native/$folder" -Destination $sdkNative -Recurse -Force}
# The host model admission audit must use the same policy as the shipped bundle.
& python3 (Join-Path $PSScriptRoot 'sdk_model_policy.py') $sdkNative
if($LASTEXITCODE){throw 'Pinned SDK model package policy patch failed'}

$packageCache=(& dotnet msbuild $packageProject -nologo -getProperty:NuGetPackageRoot).Trim()
if($LASTEXITCODE){throw 'NuGet cache resolution failed'}
[xml]$gameProject=Get-Content $packageProject -Raw
$engineVersion=([string]($gameProject.Project.ItemGroup.PackageReference|Where-Object Include -eq 'Capz.Hypercube.GameCube').Version).Trim('[',']')
$engineRoot=Join-Path $packageCache "capz.hypercube.gamecube/$engineVersion"
[xml]$engineMetadata=Get-Content (Join-Path $engineRoot 'capz.hypercube.gamecube.nuspec') -Raw
[xml]$sdkMetadata=Get-Content (Join-Path $sdkRoot 'dolphindotnet.sdk.nuspec') -Raw
$sdkVersion=[string]$sdkMetadata.package.metadata.version
$assetVersion=(Get-Content (Join-Path (Split-Path $PSScriptRoot -Parent) '.config/dotnet-tools.json') -Raw|ConvertFrom-Json).tools.'dolphindotnet.assets'.version
[xml]$toolsProject=Get-Content (Join-Path (Split-Path $PSScriptRoot -Parent) 'tools/AnimalTown.Tools/AnimalTown.Tools.csproj') -Raw
[xml]$musicProject=Get-Content (Join-Path $PSScriptRoot 'AnimalTown.Music/AnimalTown.Music.csproj') -Raw
if($assetVersion -ne $sdkVersion -or [string]$toolsProject.Project.PropertyGroup.DndAssetsVersion -ne $sdkVersion -or
   [string]$musicProject.Project.PropertyGroup.DndAssetsVersion -ne $sdkVersion){throw 'Compiler, Assets tool, Imaging and music converter must use the same DolphinDotNet version'}
$runtimeDependency=$engineMetadata.package.metadata.dependencies.group.dependency|Where-Object id -eq 'DolphinDotNet.GameCube'
if([string]$runtimeDependency.version -ne "[$sdkVersion]"){
    # Hypercube 28's SDK dependency is exact. SDK 326 retains the original
    # AddStage/capture ABI; rendering checks exercise the compiled engine too.
    # Require this explicit, reviewed override rather than accepting drift.
    $runtimeOverride=$gameProject.Project.ItemGroup.PackageReference|Where-Object Include -eq 'DolphinDotNet.GameCube'
    $legacyOverride=$engineVersion -eq '0.1.0-preview.28.1' -and [string]$runtimeDependency.version -eq '[0.1.0-preview.315.1]' -and $sdkVersion -eq '0.1.0-preview.326.1'
    # The reviewed SDK adds direct ARAM effects and bank offsets while retaining
    # Hypercube 55's graphics entry points and the shared Font APIs.
    # Keep the compiler, assets and additive runtime override explicitly pinned.
    $fontOverride=$engineVersion -eq '0.1.0-preview.55.1' -and [string]$runtimeDependency.version -eq '[0.1.0-preview.379.1]' -and $sdkVersion -eq '0.1.0-preview.433.1'
    if((!$legacyOverride -and !$fontOverride) -or
       [string]$runtimeOverride.Version -ne "[$sdkVersion]"){
        throw 'Engine/runtime mismatch without a verified explicit override'
    }
}
$engineCommit="$($engineMetadata.package.metadata.id) $($engineMetadata.package.metadata.version) ($($engineMetadata.package.metadata.repository.commit))"
$sdkCommit="$($sdkMetadata.package.metadata.id) $($sdkMetadata.package.metadata.version) ($($sdkMetadata.package.metadata.repository.commit))"
$sdkContentHash=(Get-Content (Join-Path $sdkRoot "dolphindotnet.sdk.$($sdkMetadata.package.metadata.version).nupkg.sha512") -Raw).Trim()
$engineContentHash=(Get-Content (Join-Path $engineRoot "capz.hypercube.gamecube.$engineVersion.nupkg.sha512") -Raw).Trim()
