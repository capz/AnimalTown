"""Decode the optional MEM1 extension of one frozen FrameProfile capture.

Restore the pinned validation tools first. Pass either an OSReport log or
--video and an unmodified recording of the qualification band. Writes CSV.
"""
import argparse
import csv
import re
import subprocess
import sys
from pathlib import Path

from profile_wire import (QualificationAssembler, QualificationError, crc,
                          qualification_log_packet, qualification_report, u32)

OWNERS = ('other', 'source_package', 'retained_geometry', 'texture', 'mesh',
          'ui', 'save_storage', 'model_instance', 'terrain', 'dma_staging',
          'audio', 'managed_arena')
CAUSES = ('none', 'allocator', 'budget', 'slots', 'overflow')
DENIALS = ('none', 'backoff', 'budget_or_pressure', 'ticket_slots', 'overflow',
           'invalid_heap', 'managed_fragmentation')
WINDOWS = ('start', 'minimum_mem1', 'minimum_ordinary_block', 'peak_reserved', 'end')
SUMMARY = ('schema', 'invalid_flags', 'samples', 'below_reserve_sampled_us',
           'peak_query_us', 'peak_texture_charge', 'peak_building_charge',
           'peak_broker_pending_bytes', 'peak_waiting_bytes', 'peak_free_blocks',
           'peak_aram_slots', 'peak_broker_requests')
FIELDS = (
    'heap_schema', 'heap_flags', 'occupied', 'extent', 'capacity', 'free_payload',
    'largest_ordinary', 'largest_save', 'protected_reserve', 'mem1_free', 'mem1_used',
    'mem1_largest', 'clock_low_us', 'query_us', 'heap_epoch', 'occupied_peak',
    'ordinary_available', 'unused_tail', 'free_blocks', 'protected_free', 'collections',
    'gc_total_us', 'gc_max_us', 'largest_ordinary_request', 'tracker_flags',
    'libc_free', 'arena_free', 'failure_sequence', 'failed_bytes', 'failed_alignment',
    'failed_owner', 'failed_cause', 'live_requested', 'peak_requested',
    'tracker_static_bytes', 'live_count',
    *(f'{owner}_{stat}' for owner in OWNERS for stat in ('live', 'peak')),
    *(f'at_peak_{rank}_{field}' for rank in range(1, 11) for field in ('owner', 'bytes')),
    'aram_total', 'aram_used', 'aram_largest', 'aram_slots', 'broker_requests',
    'broker_pending_bytes', 'broker_cancellations', 'terrain_sync_wait_us',
    'terrain_sync_reads', 'terrain_largest', 'texture_charge', 'building_charge',
    'reserved', 'waiting', 'denials', 'last_denial', 'denied_bytes',
    'mip_array_request', 'mip_largest_ordinary', 'sequence', 'phase', 'room')
PACKETS = (len(SUMMARY) + len(WINDOWS) * len(FIELDS)) // 3
MARKER = 'ANIMALTOWN MEM1 PACKET'


def log_packets(path):
    with path.open(errors='replace') as stream:
        for line in stream:
            if MARKER in line:
                words = line.split(MARKER, 1)[1].split()
                if len(words) != 16 or not all(re.fullmatch('[a-fA-F0-9]{4}', word) for word in words):
                    raise QualificationError('Malformed MEM1 packet')
                yield [int(word, 16) for word in words]
            else:
                packet = qualification_log_packet(line)
                if packet is not None:
                    yield packet


def video_packets(path):
    # Same cells as read-frame-profile.py, limited to the frozen band.
    command = ['ffmpeg', '-v', 'error', '-i', str(path), '-vf',
               'scale=640:480:flags=neighbor,crop=640:16:0:368', '-pix_fmt', 'rgb24',
               '-f', 'rawvideo', '-']
    with subprocess.Popen(command, stdout=subprocess.PIPE) as process:
        while frame := process.stdout.read(640*16*3):
            if len(frame) != 640*16*3:
                raise QualificationError('Truncated video frame')
            words = [0]*16
            for bit in range(256):
                at = ((2 + bit//64*4)*640 + bit%64*10 + 5)*3
                if frame[at] > 128:
                    words[bit//16] |= 1 << (bit%16)
            if words[0] in (0x4148, 0x4151):
                yield words
        if process.wait():
            raise QualificationError('Video decoding failed')


def decode(packets):
    qualification = QualificationAssembler()
    parts, identity = {}, None
    for packet in packets:
        if packet[0] == 0x4151:
            qualification.add(packet)
            continue
        if (len(packet) != 16 or packet[:2] != [0x4148, 1] or
                packet[6] >= PACKETS or packet[7:9] != [PACKETS, 3] or
                crc(packet[:15]) != packet[15]):
            raise QualificationError('Invalid MEM1 schema, position or CRC')
        key = u32(packet, 2), u32(packet, 4)
        if identity is not None and key != identity:
            raise QualificationError('Mixed MEM1 captures')
        identity = key
        index = packet[6]
        triple = [u32(packet, at) for at in (9, 11, 13)]
        if parts.setdefault(index, triple) != triple:
            raise QualificationError('Conflicting MEM1 packets')
    if len(parts) != PACKETS:
        raise QualificationError(f'Missing {PACKETS-len(parts)} MEM1 packets')
    words = [word for index in range(PACKETS) for word in parts[index]]
    summary = dict(zip(SUMMARY, words))
    if summary['schema'] != 1 or not summary['samples']:
        raise QualificationError('No valid MEM1 observations')
    summary.update(session=identity[0], last_sequence=identity[1])
    if qualification.identity:
        if qualification.identity != identity:
            raise QualificationError('Qualification belongs to another capture')
        report = qualification_report(qualification)
        summary.update(source_commit=report['source_commit'], qualification_valid=report['valid'],
                       missed_retraces=report['summary']['missed_declared_retraces'],
                       maximum_interval_us=report['exact_maximum_interval_us'])
        for name, interval in report['frame_interval'].items():
            summary[name+'_upper_us'] = interval['maximum_us'] if interval else None
    rows = []
    for i, window in enumerate(WINDOWS):
        offset = len(SUMMARY) + i*len(FIELDS)
        row = dict(zip(FIELDS, words[offset:offset+len(FIELDS)]))
        if (row['heap_schema'] != 2 or row['heap_flags'] & 0x703 != 3 or
                row['tracker_flags'] & 9 != 9 or not row['heap_epoch'] or
                row['mem1_free'] != row['libc_free'] + row['arena_free'] or
                not row['largest_ordinary'] <= row['ordinary_available'] <= row['free_payload'] or
                row['aram_used'] + row['aram_largest'] > row['aram_total']):
            raise QualificationError('Inconsistent memory sample')
        if not row['heap_flags'] & 4:
            row['mem1_largest'] = None
        row['aram_free'] = row['aram_total'] - row['aram_used'] if row['aram_total'] else None
        if not row['aram_total']:
            for name in FIELDS[80:89]:
                row[name] = None
        phase = row.pop('phase')
        row.update(checkpoint=phase & 255, wait_kind=(phase >> 8) & 255, scene=(phase >> 16) & 255)
        if row['scene'] == 255:
            row['scene'] = None
            for name in FIELDS[91:99]:
                row[name] = None
        if row['mip_largest_ordinary'] == 0xffffffff or not row['mip_array_request']:
            row['mip_largest_ordinary'] = None
        if row['room'] == 0xffffffff:
            row['room'] = None
        try:
            row['failed_owner'] = OWNERS[row['failed_owner']] if row['failed_cause'] else None
            row['failed_cause'] = CAUSES[row['failed_cause']]
            if row['last_denial'] is not None:
                row['last_denial'] = DENIALS[row['last_denial']]
            for rank in range(1, 11):
                key = f'at_peak_{rank}_'
                row[key+'owner'] = OWNERS[row[key+'owner']] if row[key+'bytes'] else None
        except IndexError as exc:
            raise QualificationError('Unsupported owner or failure category') from exc
        rows.append(dict(summary, window=window, **row))
    return rows


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('capture', type=Path)
    parser.add_argument('--video', action='store_true')
    args = parser.parse_args()
    rows = decode((video_packets if args.video else log_packets)(args.capture))
    writer = csv.DictWriter(sys.stdout, fieldnames=rows[0].keys())
    writer.writeheader()
    writer.writerows(rows)
    if rows[0]['invalid_flags']:
        raise QualificationError('Invalid observations or incomplete attribution. See invalid_flags.')
    if rows[0].get('qualification_valid') is False:
        raise QualificationError('Paired frame qualification is invalid.')


if __name__ == '__main__':
    main()
