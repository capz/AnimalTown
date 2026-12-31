# The engine pins an SDK release predating DNDM v3. Build the v3 writer
# against our existing SDK submodule in isolation from the package cache.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$stage=Join-Path $root 'out/model-converter'
$project='tools/DolphinDotNet.Assets'
$source=Join-Path $root "vendor/card-store-sdk/$project"
$target=Join-Path $stage $project
New-Item -ItemType Directory -Force -Path $target|Out-Null
Copy-Item "$source/*.cs" $target -Force
Remove-Item "$target/CompactGeometry.cs" -Force -ErrorAction SilentlyContinue
& git -C $root apply --directory=out/model-converter --whitespace=error tools/sdk-model-converter.patch
if($LASTEXITCODE){throw 'Pinned DNDM converter sources changed'}
# Use the same Imaging and Core binaries as the pinned Assets tool.
$version=(Get-Content "$root/.config/dotnet-tools.json" -Raw|ConvertFrom-Json).tools.'dolphindotnet.assets'.version
$assets=(& dotnet msbuild "$root/tools/AnimalTown.Tools" -nologo -getProperty:NuGetPackageRoot).Trim()
if($LASTEXITCODE){throw 'Could not locate restored converter dependencies'}
$assets=Join-Path $assets "dolphindotnet.assets/$version/tools/net8.0/any"
Copy-Item "$assets/*.dll" $stage -Force
Copy-Item "$assets/DolphinDotNet.Assets.*json" $stage -Force
Copy-Item "$assets/runtimes" $stage -Recurse -Force
Copy-Item "$PSScriptRoot/ModelConverter.csproj.in" "$target/ModelConverter.csproj" -Force
& dotnet build "$target/ModelConverter.csproj" -c Release -v quiet -o "$stage/built"
if($LASTEXITCODE){throw 'DNDM converter build failed'}
Copy-Item "$stage/built/DolphinDotNet.Assets.dll" $stage -Force
