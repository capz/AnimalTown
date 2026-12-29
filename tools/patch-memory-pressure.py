"""Instrument bundled allocation calls and bind system MEM1 sampling."""
from pathlib import Path
import re
import shutil
import sys


def replace_once(path, anchor, replacement):
    text = path.read_text()
    if text.count(anchor) != 1:
        raise SystemExit(f'Pinned memory overlay anchor changed in {path.name}: {anchor}')
    path.write_text(text.replace(anchor, replacement))


def patch_overlay(root, here):
    header = root / 'include/dnd_performance.h'
    source = root / 'source/performance.c'
    replace_once(header, '#define DND_PERFORMANCE_ROWS 9', '#define DND_PERFORMANCE_ROWS 13')
    shutil.copyfile(here / 'native-memory-overlay.inc', root / 'include/native-memory-overlay.inc')
    replace_once(source, 'static int visible;', 'static int visible;\nstatic bool town_memory_ready;')
    replace_once(source, '  visible = !!enabled;', '  visible = !!enabled;\n  town_memory_ready = false;')
    replace_once(source, 'int dnd_performance_format(',
                 '#include "native-memory-overlay.inc"\nint dnd_performance_format(')
    replace_once(source, '  int row = 4;', '''  int row = 4;
  if (town_memory_ready) {
    memcpy(lines + row, town_memory_lines, sizeof(town_memory_lines));
    row += 4;
  }''')
    # Cache slots held by a pending DMA are unavailable even before ta_live
    # reflects the incoming mesh. The initial staging buffer is also in use.
    replace_once(root / 'include/native-terrain-archive.inc', 'int animaltown_terrain_stat(int kind){',
                 '''unsigned animaltown_terrain_idle_bytes(void) {
    if (!ta_cache || !ta_sealed) return 0;
    return ta_capacity - ta_live - ta_pending_blocks * TA_BLOCK;
}
int animaltown_terrain_stat(int kind){''')


def patch(root):
    sources = [source for source in (root / 'source').glob('*.c')
               if source.name != 'animaltown_memory_pressure.c']
    include = '#include "native-memory-pressure.h"\n'
    for source in sources:
        if include in source.read_text():
            raise SystemExit(f'Native memory instrumentation was applied twice: {source.name}')
    generated_path = root / 'source/generated_program.c'
    generated = generated_path.read_text()
    pattern = (r'intptr_t (dnd_value_AnimalTown_GameCube_NativeMemory_Read_[a-z0-9]+)'
               r'\(intptr_t (\w+)\) \{.*?\r?\n\}')
    if len(re.findall(pattern, generated, re.S)) != 1:
        raise SystemExit('Native MEM1 sampler bridge changed: NativeMemory.Read')
    generated = re.sub(pattern,
                       r'intptr_t \1(intptr_t \2) { return animaltown_memory_read((DndArray*)\2); }',
                       generated, flags=re.S)
    overlay = pattern.replace('NativeMemory_Read_', 'NativeMemory_Overlay_')
    if len(re.findall(overlay, generated, re.S)) != 1:
        raise SystemExit('Native memory overlay bridge changed: NativeMemory.Overlay')
    generated = re.sub(overlay,
                       r'intptr_t \1(intptr_t \2) { dnd_async_require_application_thread(); '
                       r'animaltown_overlay_memory(dnd_value_heap,(unsigned)\2);return 0; }',
                       generated, flags=re.S)
    generated = ('#include "dnd_managed.h"\n'
                 'extern int animaltown_memory_read(DndArray*);\n'
                 'extern void animaltown_overlay_memory(DndManagedHeap*,unsigned);\n' + generated)
    generated_path.write_text(generated)
    here = Path(__file__).resolve().parent
    patch_overlay(root, here)
    shutil.copyfile(here / 'native-memory-pressure.h', root / 'include/native-memory-pressure.h')
    shutil.copyfile(here / 'native-memory-diagnostics.inc', root / 'include/native-memory-diagnostics.inc')
    shutil.copyfile(here / 'native-memory-pressure.c', root / 'source/animaltown_memory_pressure.c')
    for source in sources:
        text = source.read_text()
        # C feature macros must precede all system headers, including the
        # libc declarations used by the diagnostic free alias.
        feature = re.search(r'(?m)^#define _POSIX_C_SOURCE [^\n]+\n', text)
        at = feature.end() if feature else 0
        source.write_text(text[:at] + include + text[at:])
    print('MEM1: actual free libc/arena bytes and allocation failures; no allocation probes')


if __name__ == '__main__':
    if len(sys.argv) == 3 and sys.argv[2] == '--diagnostics':
        from sdk_memory_owners import patch_owners
        patch_owners(Path(sys.argv[1]))
    else:
        patch(Path(sys.argv[1]))
