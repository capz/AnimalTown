# Backport only the DNDM v3 runtime changes while the GameCube packages are
# pinned. Both host admission tests and console bundles use the same reader.
param([string]$NativeRoot)
$repo=Split-Path $PSScriptRoot -Parent
$relative=[IO.Path]::GetRelativePath($repo,$NativeRoot).Replace('\','/')
if(!$relative.StartsWith('out/')){throw 'Model format patch requires a staged SDK under out/'}
& git -C $repo apply "--directory=$relative" --whitespace=error tools/sdk-dndm-v3.patch
if($LASTEXITCODE){throw 'Pinned SDK model format changed'}
# Keep the loader and UV diagnostics small in permanent MEM1. Leave per-frame
# GX submission and pose evaluation on the normal speed-optimized path.
foreach($unit in @('model.c','model_uv_topology.c')){
    $path=Join-Path $NativeRoot "source/$unit"
    $cold="#if defined(__GNUC__) && (defined(__PPC__) || defined(__powerpc__))`n#pragma GCC optimize (`"Os`")`n#endif`n"
    [IO.File]::WriteAllText($path,$cold+[IO.File]::ReadAllText($path))
}
