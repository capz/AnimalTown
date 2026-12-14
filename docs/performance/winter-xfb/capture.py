"""Run inside the repository's Dolphin test image with a disposable local-town card."""
import json
from pathlib import Path
import re
import sys
import time


def measure(context, expected, aa_mode):
    root = context['root']
    pad = context['os']
    clock = AviGuestClock(context['user']/'Dump/Frames')
    if aa_mode:
        # A partial AA copy can hide the top of the menu and defeat the
        # standard whole-screen color checks. Use game milestones instead.
        for marker, name in [('TITLE LAYOUT', 'title'), ('SETUP HEADER picker', 'picker'),
                             ('DAYLIGHT minute', 'spawn')]:
            deadline = time.monotonic() + 180
            while 'ANIMALTOWN '+marker not in context['runtime_log_text']():
                context['check_runtime_failure']()
                if context['p'].poll() is not None or time.monotonic() >= deadline:
                    raise RuntimeError('Did not reach '+marker)
                time.sleep(.2)
            time.sleep(1)
            context['screenshot'](name+'.png')
            if name != 'spawn':
                context['press']('A')
    else:
        context['wait_title']()
        context['press']('A')
        context['wait_profiles']('picker.png')
        context['press']('A')
        context['wait_onboarding']('world', 'spawn.png')
    time.sleep(3)
    start = clock.frames()
    deadline = time.monotonic() + 300
    pad.write(context['controller'], b'PRESS B\n')
    captured = False
    try:
        while time.monotonic() < deadline:
            context['check_runtime_failure']()
            if context['p'].poll() is not None:
                raise RuntimeError('Dolphin exited early')
            log = context['runtime_log_text']()
            if 'WINTER END' in log:
                break
            if not captured and clock.frames() > start + 360:
                context['screenshot']('running.png')
                captured = True
            time.sleep(.1)
        else:
            raise TimeoutError('No WINTER END marker')
    finally:
        pad.write(context['controller'], b'RELEASE B\n')
    result = {'avi_before': start, 'avi_after': clock.frames()}
    for marker in ('START', 'END'):
        line, = re.findall(r'WINTER '+marker+r' .*', log)
        print(line, flush=True)
        result.update({k: int(v) for k, v in re.findall(r'(\w+)=(\d+)', line)})
    (root/'measurement.json').write_text(json.dumps(result, indent=2)+'\n')
    context['screenshot']('finish.png')
    if result['buffers'] != expected or result['aa'] != aa_mode:
        raise AssertionError('Incorrect display configuration')
    if aa_mode == 2 and result['pairs'] != result['frames']:
        raise AssertionError('Expected two AA passes per presentation')
    if result['ticks'] != 600 or result['moved'] < 300:
        raise AssertionError('Insufficient running')
    if not result['frames'] or result['snow'] != result['frames']:
        raise AssertionError('Snow missing during route')
    if result['avi_after'] <= start:
        raise AssertionError('No captured frames')


if __name__ == '__main__':
    aa_mode = 2 if '--aa' in sys.argv else 0
    if aa_mode:
        sys.argv.remove('--aa')
    if len(sys.argv) != 4 or sys.argv[3] not in ('1', '2'):
        sys.exit('Usage: capture.py DISC RUN_DIRECTORY BUFFER_COUNT [--aa]')
    expected = int(sys.argv.pop())
    if not (Path(sys.argv[2])/'MemoryCardA.USA.raw').is_file():
        sys.exit('Copy the same disposable local-town card into each run directory')
    sys.argv.extend(['--season', 'winter', '--dsp-hle', '--runtime-profile'])
    repo = Path(__file__).resolve().parents[3]
    sys.path[:0] = [str(repo/'tools'), str(repo/'docs/performance')]
    from avi_guest_clock import AviGuestClock
    # Reuse the pinned script's Xvfb, input, RTC, video and logging setup.
    # It runs its scenario dispatch at import time, so replace only that tail.
    smoke = repo/'tools/iso-smoke.py'
    source = smoke.read_text()
    cut = source.index("        if '--loading' in sys.argv:", source.index("screenshot('display-ready.png')"))
    scenario = """        measure(globals(), expected, aa_mode)
    finally:
        stop_dolphin(p, timeout_seconds=30)
"""
    exec(compile(source[:cut]+scenario, str(smoke), 'exec'),
         {'__file__': str(smoke), '__name__': '__main__', 'measure': measure, 'expected': expected, 'aa_mode': aa_mode})
