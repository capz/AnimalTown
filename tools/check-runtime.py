"""Audit AnimalTown's generated code and final GameCube image on the build host."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess

# Match instrumentation type boundaries. ProfileCodec and ProfilePicker are gameplay.
FORBIDDEN = re.compile(
    r'(?:^|_)(?:FrameProfile|ProfileCapture|ProfileMemoryTrace|ProfileQualificationExport|'
    r'AaStudy|PathProfile|RenderTelemetry|RenderCounters|TelemetryRuns|GpuProfiler)(?:_|$)'
    r'|animaltown_(?:frame_dump|frame_capture|frame_snapshot|online_probe|network_profile|profile_clock)'
    r'|dnd_async_(?:poll_calls|poll_stat|timer_late|wait_stat|wait_skipped)|dnd_debug(?:ger)?_heartbeat'
    r'|dnd_performance_(?:render_stat|frame_waits|drawing_api|material|begin_copy|gate_wait|add_draw)'
    r'|town_frame_counters|animaltown_water_probe|animaltown_residency_trace'
)
MARKERS = ('ANIMALTOWN QUALIFICATION', 'ANIMALTOWN PROFILE', 'Export profiling capture', 'SDK performance overlay',
           'ANIMALTOWN MEMORY PRESSURE')


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def audit_generated(root):
    make = (root / 'Makefile').read_text()
    require('-DDND_NO_TELEMETRY' not in make, 'The /stats command requires the SDK overlay')
    require('DND_SAMPLE_CONTROLS' not in make and 'DND_DEBUG_TELEMETRY' not in make,
            'No sample shortcuts or debugger transport in game builds')
    require('DND_HEAP_STORAGE := dynamic' in make, 'Managed heap storage must be dynamic')
    require('DND_MANAGED_HEAP_BYTES ?= 5373952' in make, 'Incorrect managed heap capacity')
    program = root / 'source/generated_program.c'
    counts = dict(shared=0, compact=0, overlay=0)
    owner = previous = ''
    setters = []
    visibility_callers = []
    with program.open() as stream:
        for index, line in enumerate(stream, 1):
            match = FORBIDDEN.search(line)
            require(not match, f'{program}:{index} contains instrumentation')
            if 'intptr_t dnd_value_' in line and ') {' in line:
                owner = line.split('intptr_t dnd_value_', 1)[1].split('(', 1)[0]
            if '(void)dnd_value_' in line and '_TownGame_ApplyStatsVisibility_' in line:
                if '_TownGame_RunDebugCommand_' in owner:
                    visibility_callers.append('command')
                elif '_TownGame_Input_' in owner:
                    visibility_callers.append('settings')
                else:
                    raise ValueError(f'Unexpected visibility request from {owner}')
            if '(void)dnd_value_' in line and '_DebugOverlay_set_PerformanceVisible_' in line:
                argument = re.search(r'PerformanceVisible_\w+\((v\d+)\);', line)
                require(argument, 'Unexpected SDK overlay call')
                if '_TitleScreen_SubmitFramePart_' in owner:
                    require(previous.strip() == argument[1] + ' = 0;', 'Title may only reset the overlay')
                    setters.append('reset')
                elif '_TownGame_ApplyStatsVisibility_' in owner:
                    setters.append('visibility')
                else:
                    raise ValueError(f'Unexpected SDK overlay caller {owner}')
            previous = line
            counts['overlay'] += line.count('dnd_performance_set_visible(')
            counts['shared'] += line.count('dnd_application_poll();')
            counts['compact'] += line.count('dnd_gc_frame_push_compact(')
    require(counts['shared'] and counts['compact'], 'Generated code lacks shared checks or compact roots')
    require(counts['overlay'] == 1 and sorted(setters) == ['reset', 'visibility'] and
            sorted(visibility_callers) == ['command', 'settings'],
            'SDK overlay needs one command handler and one title reset')
    return counts


def audit_flags(root):
    # The generated Makefile permits environment overrides. Audit the flags
    # actually used to build every object, including cached objects.
    flags = (root / 'build/.dnd-native-flags').read_text().splitlines()[1]
    heap = re.findall(r'(?:^|\s)-D\s*DND_MANAGED_HEAP_BYTES=([^\s]+)', flags)
    require(heap == ['5373952'], 'Effective compiler flags override the managed heap')
    for feature in ('DND_NO_TELEMETRY', 'DND_SAMPLE_CONTROLS', 'DND_DEBUG_TELEMETRY'):
        require(feature not in flags, f'Unexpected game feature {feature}')
    return int(heap[0])


def audit_image(root):
    capacity = audit_flags(root)
    nm = shutil.which('powerpc-eabi-nm')
    if not nm:
        nm = Path(os.environ['DEVKITPRO']) / 'devkitPPC/bin/powerpc-eabi-nm'
    symbols = subprocess.check_output([nm, '-nS', root / 'Game.elf'], text=True)
    helpers = re.findall(r'^[0-9a-f]+ [0-9a-f]+ [Tt] dnd_application_poll(?:\.\S+)?$', symbols, re.M)
    require(len(helpers) == 1, 'Expected exactly one out-of-line application poll helper')
    for line in symbols.splitlines():
        require(not FORBIDDEN.search(line), 'Linked instrumentation in ' + line)
    (root / 'Game.symbols.txt').write_text(symbols)
    image = (root / 'Game.dol').read_bytes()
    for marker in MARKERS:
        for encoding in ('ascii', 'utf-16-be', 'utf-16-le'):
            require(marker.encode(encoding) not in image, 'DOL contains ' + marker)
    header = struct.unpack_from('>64I', image)
    sections = [(addr, addr + size) for offset, addr, size in
                zip(header[:18], header[18:36], header[36:54]) if size and
                256 <= offset <= len(image) - size]
    require(len(sections) == sum(bool(n) for n in header[36:54]) and sections,
            'Invalid DOL section bounds')
    if header[55]:
        sections.append((header[54], header[54] + header[55]))
    return dict(sha256=hashlib.sha256(image).hexdigest(), dol_bytes=len(image),
                static_span=max(end for _, end in sections) - min(start for start, _ in sections),
                sections=[dict(start=start, end=end) for start, end in sections],
                bss_bytes=header[55], bss_end=header[54] + header[55], managed_heap_bytes=capacity)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bundle', type=Path)
    parser.add_argument('--linked', action='store_true')
    args = parser.parse_args()
    result = audit_generated(args.bundle)
    if args.linked:
        result.update(audit_image(args.bundle))
        (args.bundle / 'Game.runtime.json').write_text(json.dumps(result, indent=2) + '\n')
    print(json.dumps(result))
