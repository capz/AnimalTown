# The validation dependency is content-verified. Keep its installed files
# intact and compile the v3-aware model probes from a separate build directory.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$stage=Join-Path $root 'out/model-validation'
New-Item -ItemType Directory -Force -Path $stage|Out-Null
foreach($file in @('building-closed-equivalence.py','native-model-winding.c','native-resident-models.c','native-building-assets.c','native-model-memory-peaks.c')){
    Copy-Item "$root/tests/$file" $stage -Force
}
& git -C $root apply --directory=out/model-validation --whitespace=error tools/model-validation.patch
if($LASTEXITCODE){throw 'Pinned model validation sources changed'}
