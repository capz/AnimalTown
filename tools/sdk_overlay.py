"""Keep only SDK instrumentation displayed by DebugOverlay in AnimalTown."""
from pathlib import Path
import re
import sys


def patch(root):
    # The SDK's full diagnostics include counters that the panel never reads.
    # Select the SDK's lean branches except for presenting the panel and sampling
    # FPS, memory and networking. Triangle submission is independent of these guards.
    for name, count in [('include/dnd_async.h', 5), ('source/async_runtime.c', 12),
                        ('source/aram.c', 5), ('source/draw_resources.c', 5),
                        ('source/model_graphics.c', 2), ('source/graphics_gx.c', 11)]:
        path = root / name
        code = path.read_text()
        guard = '#ifndef DND_NO_TELEMETRY\n'
        if code.count(guard) != count:
            raise ValueError(f'Check SDK instrumentation guards in {name}')
        # There are no nested conditionals in any dropped section. An SDK
        # change introducing one requires review before it can build.
        def lean(match):
            body = match[1]
            if 'dnd_performance_visible()' in body:
                return match[0]
            if re.search(r'^\s*#(?:if|elif|else)', body, re.M):
                raise ValueError(f'Unexpected nested SDK condition in {name}')
            if 'output->bindings=' in body:
                return '        output->bindings=0;\n'
            return ''
        code = re.sub(guard + r'(.*?)^#endif\n', lean, code, flags=re.M | re.S)
        if code.count(guard) != (2 if name.endswith('graphics_gx.c') else 0):
            raise ValueError(f'Unexpected retained SDK counters in {name}')
        code = re.sub(r' *dnd_debug_heartbeat_tick\(.*?;\n', '', code)
        path.write_text(code)

    # Discard inaccessible counters at the producer, including their arguments.
    for name in ['source/draw_resources.c', 'source/model_graphics.c', 'source/graphics_gx.c',
                 'include/dnd_indexed_mesh.inc', 'include/dnd_indexed_model.inc']:
        path = root / name
        code = re.sub(r'dnd_performance_(?:material|drawing_api|add_draw)\([^;]*\);', '', path.read_text())
        path.write_text(code)
    path = root / 'source/performance.c'
    code = path.read_text()
    start = code.index('void dnd_performance_begin_frame(')
    end = code.index('void dnd_performance_add_triangles(', start)
    code = code[:start] + 'void dnd_performance_begin_frame(void) {stats.triangles=0;}\n' + code[end:]
    code = re.sub(r'^void dnd_performance_(?:begin_copy|gate_wait)\(.*\n', '', code, flags=re.M)
    code = code.replace('void dnd_performance_add_triangles(uint32_t triangles) {',
                        'void dnd_performance_add_triangles(uint32_t triangles) {\n  if(!visible)return;')
    path.write_text(code)
    program = root / 'source/generated_program.c'
    code = re.sub(r'^  dnd_async_(?:wait_skipped|timer_late)\([^;]*\);\n', '', program.read_text(), flags=re.M)
    program.write_text(code)
    make = root / 'Makefile'
    code = make.read_text()
    if 'DND_DEBUG_TELEMETRY' in code:
        raise ValueError('AnimalTown builds cannot include debugger telemetry')
    make.write_text(code.replace('SKIP_SOURCES := ', 'SKIP_SOURCES := source/debug_heartbeat.c '))


if __name__ == '__main__':
    patch(Path(sys.argv[1]))
