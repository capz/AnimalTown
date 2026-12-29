"""Consume actual managed export packets emitted by model-memory-check."""
import json
import sys
from pathlib import Path
from mem1_profile import QualificationError, crc, decode, log_packets

packets = list(log_packets(Path('out/mem1-fixture.log')))
rows = decode(packets[::-1]+packets)
assert len(rows) == 5 and rows[0]['session'] == 0x12345678 and rows[0]['samples'] == 5
assert rows[0]['below_reserve_sampled_us'] == 250000 and rows[0]['mem1_largest'] is None
assert rows[1]['mem1_free'] == 131072 and rows[2]['largest_ordinary'] == 63488
assert rows[3]['reserved'] == 524288 and rows[4]['sequence'] == 101
assert rows[0]['at_peak_1_owner'] == 'source_package' and rows[0]['at_peak_10_bytes'] == 4096


def reject(sequence):
    try:
        decode(sequence)
    except QualificationError:
        return
    raise AssertionError('Invalid capture accepted')


reject(packets[:-1])
for field in (1, 2, 6, 7, 8, 9):
    bad = packets[0].copy()
    bad[field] ^= 0x100
    bad[15] = crc(bad[:15])
    reject(packets + [bad])
bad = packets[0].copy()
bad[10] ^= 1
reject([bad] + packets[1:])
def changed_word(index, value):
    changed = packets.copy()
    part, word = divmod(index, 3)
    packet = changed[part] = packets[part].copy()
    packet[9+2*word:11+2*word] = [value & 65535, value >> 16]
    packet[15] = crc(packet[:15])
    return changed


reject(changed_word(12+24, 1))  # No trustworthy physical sampler.
reject(changed_word(12+26, 0))  # Arena and libc no longer add up.
reject(changed_word(12+82, 16 << 20))  # More contiguous ARAM than free.
setup = decode(changed_word(12+100, 255 << 16))[0]
assert setup['scene'] is None and setup['reserved'] is None and setup['last_denial'] is None
if len(sys.argv) > 1:
    # Optional paired schema-2 fixture from the existing frame-profile suite.
    frames = json.loads(Path(sys.argv[1]).read_text())
    combined = decode(frames + packets)
    assert combined[0]['qualification_valid'] and combined[0]['p95_upper_us'] == 33499
    assert combined[0]['source_commit'] == '0123456789abcdef0123456789abcdef01234567'
    assert combined[0]['maximum_interval_us'] == 33333
    for frame in frames:
        frame[2] ^= 1
        frame[15] = crc(frame[:15])
    reject(frames + packets)
print('MEM1 log decoding, duplicate, truncation, corruption and identity checks passed')
