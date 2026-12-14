"""Look for incomplete updates in the guest AVI between two input markers."""
import argparse
import json
from pathlib import Path
import subprocess

import numpy as np


def inspect(avi, run):
    # The pinned 640x480 video mode yields a 640x528 square-pixel AVI.
    # Sample each VI including zero-size repeated chunks.
    start = run['avi_before']
    count = run['avi_after'] - start
    command = ['ffmpeg', '-v', 'error', '-ss', str(start * 1001 / 60000),
               '-i', str(avi), '-vf', 'fps=60000/1001', '-frames:v', str(count),
               '-pix_fmt', 'gray', '-f', 'rawvideo', '-']
    stats = dict(samples=0, flat_top=0, flat_bottom=0, flat_upper_interior=0, top_only=0, bottom_only=0, longest_hold=0)
    previous = None
    hold = 0
    with subprocess.Popen(command, stdout=subprocess.PIPE) as process:
        for _ in range(count):
            frame = np.frombuffer(process.stdout.read(640*528), dtype=np.uint8).reshape(528, 640)
            # Ignore eight rows on each side of the midpoint for copy overlap.
            top, bottom = frame[:256], frame[272:]
            stats['flat_top'] += int(np.ptp(top) < 10)
            # A clear copy may leave a narrow strip at the very top.
            stats["flat_upper_interior"] += int(np.ptp(top[16:240]) < 10)
            stats['flat_bottom'] += int(np.ptp(bottom) < 10)
            hold += 1
            if previous is not None:
                changed_top = not np.array_equal(top, previous[:256])
                changed_bottom = not np.array_equal(bottom, previous[272:])
                stats['top_only'] += int(changed_top and not changed_bottom)
                stats['bottom_only'] += int(changed_bottom and not changed_top)
                if changed_top or changed_bottom:
                    hold = 1
            stats['longest_hold'] = max(stats['longest_hold'], hold)
            stats['samples'] += 1
            previous = frame
    if process.returncode or count <= 0:
        raise RuntimeError('Invalid video interval')
    return stats


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('avi', type=Path)
    parser.add_argument('measurement', type=Path)
    args = parser.parse_args()
    print(json.dumps(inspect(args.avi, json.loads(args.measurement.read_text())), indent=2))
