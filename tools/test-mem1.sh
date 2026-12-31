#!/usr/bin/env bash
# Run after restore-validation.ps1. The short AOT path is independent of
# console packaging. The full build also tests its own patched source tree.
set -euo pipefail
cd "$(dirname "$0")/.."
staged=false
if [[ ${1:-} == --staged ]]; then
    staged=true
    native=$2
    shift 2
else
    native=out/mem1-smoke
    project=tools/AnimalTown.Mem1Smoke
    dotnet build "$project" -c Release -p:RestoreLockedMode=true -p:MemoryDiagnostics=true -v quiet
    assembly="$project/bin/Release/net8.0/AnimalTown.Mem1Smoke.dll"
    dotnet "$assembly"
    sdk=$(dotnet msbuild game/AnimalTown.GameCube -nologo -getProperty:_DndPackageRoot)
    # The host harness links STW and GC sources outside managed reachability.
    dotnet "$sdk/tools/compiler/DolphinDotNet.Compiler.dll" --bundle "$assembly" "$native" --native-features full
    python3 tools/patch-managed-allocator.py "$native" --mem1-fixture
    python3 tools/patch-native-model-io.py "$native"
fi
src="$native/source"
flags=(-std=c11 -O2 -Wall -Wextra -Werror -I"$native/include")
link=(-Wl,--gc-sections -lm)
sections=(-ffunction-sections -fdata-sections)
if [[ ${1:-} == --buildings ]]; then
    cc "${flags[@]}" "${sections[@]}" -DANIMALTOWN_STATIC_RETAIN_CANDIDATE=1 -I"$src" \
        tools/test-native-static-buildings.c "$src"/{model_animation,verified_copy,aram}.c \
        "${link[@]}" -o out/native-static-buildings
    out/native-static-buildings out/disc > out/mem1-static-peak.csv
    if "$staged"; then exit 0; fi
fi
cc "${flags[@]}" -Itests/residency-trace-sdk -DGEKKO -DANIMALTOWN_MEMORY_DIAGNOSTICS \
    tools/test-native-managed-diagnostics.c "$src/managed_runtime.c" -o out/native-managed-diagnostics-check
out/native-managed-diagnostics-check
cc "${flags[@]}" -Itests/memory-pressure-sdk -Itools tools/test-native-memory-diagnostics.c \
    -o out/native-memory-diagnostics-check
out/native-memory-diagnostics-check
cc "${flags[@]}" "${sections[@]}" -DANIMALTOWN_MEMORY_DIAGNOSTICS tools/test-native-frame-memory.c \
    "$src/animaltown_frame_counters.c" "${link[@]}" -o out/native-frame-memory-check
out/native-frame-memory-check
if ! "$staged"; then
    cc -std=c11 -D_DEFAULT_SOURCE -O1 -fno-strict-aliasing -pthread -DANIMALTOWN_MEMORY_DIAGNOSTICS \
        "${sections[@]}" -I"$native/include" tools/test-native-mem1-smoke.c \
        "$src"/{generated_program,managed_runtime,async_runtime,stw,gc_stw,text,numeric,bcl,animaltown_frame_counters}.c \
        "${link[@]}" -o out/native-mem1-smoke
    out/native-mem1-smoke
fi
