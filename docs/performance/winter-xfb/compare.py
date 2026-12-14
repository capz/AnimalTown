"""Check the two captured runs and print a comparison in guest time."""
import json
from pathlib import Path
import sys


def read_run(path, count):
    run = json.loads(Path(path).read_text())
    if (run['buffers'], run['aa'], run['width'], run['height']) != (count, 0, 640, 480):
        raise ValueError(f'{path} has the wrong video mode')
    if run['bytes'] != count * 640 * 480 * 2:
        raise ValueError(f'{path} has an unexpected XFB size')
    if run['ticks'] != 600 or not 300 <= run['moved'] <= 600:
        raise ValueError(f'{path} has insufficient outdoor movement')
    if run['snow'] != run['frames'] or run['frames'] <= 0:
        raise ValueError(f'{path} lacks snow on one or more frames')
    if run['vi'] <= 0 or run['avi_after'] <= run['avi_before']:
        raise ValueError(f'{path} lacks timing or capture data')
    return run


if __name__ == '__main__':
    if len(sys.argv) != 3:
        sys.exit('Usage: compare.py DOUBLE.json SINGLE.json')
    double = read_run(sys.argv[1], 2)
    single = read_run(sys.argv[2], 1)
    for run in (double, single):
        seconds = run['vi'] * 1001 / 60000
        print(f"{run['buffers']} XFB, {run['frames']/seconds:.2f} presentations/s, "
              f"{run['maxgap']*1001/60:.1f} ms maximum gap")
    print("XFB bytes saved", double['bytes']-single['bytes'])
    print("Sampled free bytes gained", single['minfree']-double['minfree'])
