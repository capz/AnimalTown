"""Bind native headroom, the single failure consumer and updater admission."""
from pathlib import Path
import re
import shutil
import sys


def patch(root):
    sources = [source for source in (root / 'source').glob('*.c')
               if source.name != 'animaltown_memory_pressure.c']
    include = '#include "native-memory-pressure.h"\n'
    for source in sources:
        if include in source.read_text():
            raise SystemExit(f'Native memory policy was applied twice: {source.name}')
    generated_path = root / 'source/generated_program.c'
    generated = generated_path.read_text()
    for method, native in [('FreeBytes', 'free_bytes'), ('TakeFailure', 'take_failure')]:
        pattern = (r'intptr_t (dnd_value_AnimalTown_GameCube_NativeMemory_' + method +
                   r'_[a-z0-9]+)\(void\) \{.*?\r?\n\}')
        generated, count = re.subn(pattern, r'intptr_t \1(void) { dnd_async_require_application_thread(); '
                                   'return animaltown_memory_' + native + '(); }', generated, flags=re.S)
        if count != 1:
            raise SystemExit('Native MEM1 bridge changed: NativeMemory.' + method)
    generated_path.write_text(generated)

    # Preparation runs after the title is disposed, before bootstrap shutdown.
    # Retain the SDK's error handling, retries and DOL destination checks.
    dol = root / 'source/dol.c'
    if dol.exists():
        loader = dol.read_text()
        anchor = '        allocation=malloc(size);'
        if loader.count(anchor) != 1 or 'size_t size=required+padding;' not in loader:
            raise SystemExit('Pinned DOL staging allocation changed')
        dol.write_text(loader.replace(anchor, '''#ifdef DND_GAMECUBE_STORAGE
        allocation=animaltown_memory_stage(size);
#else
''' + anchor + '''
#endif'''))
    elif 'dnd_dol_begin(' in generated:
        raise SystemExit('Reachable DOL launcher missing its staging guard')

    here = Path(__file__).resolve().parent
    shutil.copyfile(here / 'native-memory-pressure.h', root / 'include/native-memory-pressure.h')
    shutil.copyfile(here / 'native-memory-pressure.c', root / 'source/animaltown_memory_pressure.c')
    for source in sources:
        text = source.read_text()
        feature = re.search(r'(?m)^#define _POSIX_C_SOURCE [^\n]+\n', text)
        at = feature.end() if feature else 0
        source.write_text(text[:at] + include + text[at:])


if __name__ == '__main__':
    patch(Path(sys.argv[1]))
