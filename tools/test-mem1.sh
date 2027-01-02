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
    dotnet build "$project" -c Release -p:RestoreLockedMode=true -v quiet
    assembly="$project/bin/Release/net8.0/AnimalTown.Mem1Smoke.dll"
    dotnet "$assembly"
    sdk=$(dotnet msbuild game/AnimalTown.GameCube -nologo -getProperty:_DndPackageRoot)
    # Exercise compact GC without the optional visible overlay in this host fixture.
    dotnet "$sdk/tools/compiler/DolphinDotNet.Compiler.dll" --bundle "$assembly" "$native" --native-features model-residency,model-files --no-telemetry
    grep -q 'dnd_gc_frame_push_compact(' "$native/source/generated_program.c" || {
        echo 'Expected compact GC roots in the MEM1 smoke program' >&2
        exit 1
    }
    python3 tools/patch-managed-allocator.py "$native" --mem1-fixture
    python3 tools/patch-native-model-io.py "$native"
fi
src="$native/source"
flags=(-std=c11 -DDND_NO_TELEMETRY -O2 -Wall -Wextra -Werror -I"$native/include")
link=(-Wl,--gc-sections -lm)
sections=(-ffunction-sections -fdata-sections)
if [[ ${1:-} == --buildings ]]; then
    cc "${flags[@]}" "${sections[@]}" -DANIMALTOWN_STATIC_RETAIN_CANDIDATE=1 -I"$src" \
        tools/test-native-static-buildings.c "$src"/{model_animation,verified_copy,aram}.c \
        "${link[@]}" -o out/native-static-buildings
    out/native-static-buildings out/disc > out/mem1-static-peak.csv
    if "$staged"; then exit 0; fi
fi
cc "${flags[@]}" "${sections[@]}" tests/native-managed-allocator.c "$src/managed_runtime.c" \
    "${link[@]}" -o out/native-managed-allocator-check
out/native-managed-allocator-check
cc "${flags[@]}" -Itests/memory-pressure-sdk tests/native-memory-pressure.c -o out/native-memory-pressure-check
out/native-memory-pressure-check
if ! "$staged"; then
    cc -std=c11 -D_DEFAULT_SOURCE -DDND_NO_TELEMETRY -O1 -fno-strict-aliasing -pthread \
        "${sections[@]}" -I"$native/include" tools/test-native-mem1-smoke.c \
        "$src"/{generated_program,managed_runtime,async_runtime,text,numeric,bcl}.c \
        "${link[@]}" -o out/native-mem1-smoke
    out/native-mem1-smoke
fi
