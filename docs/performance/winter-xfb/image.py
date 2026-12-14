"""Pack a disposable Dolphin image from the matching compact release and instrumented DOL."""
import argparse
import hashlib
from pathlib import Path
import struct


def align(data, boundary=32):
    data.extend(bytes(-len(data) % boundary))


def pack(source, bundle):
    if hashlib.sha256(source).hexdigest() != '002aae42d6e5a7716a011dd286a42762740b0f2d9886b1ba9ac0ed2d4823722b':
        raise ValueError('Expected v0.156.0+10a08d3c777d compact image')
    dol, offset, size = struct.unpack_from('>III', source, 0x420)
    table = bytearray(source[offset:offset+size])
    count, = struct.unpack_from('>I', table, 8)
    data = bytearray(source[:0x2440])
    data[0x200:0x240] = bytes(64)
    data.extend((bundle/'apploader.img').read_bytes())
    data.extend(bytes(dol-len(data)))
    data.extend((bundle/'Game.dol').read_bytes())
    align(data, 32768)
    fst = len(data)
    struct.pack_into('>I', data, 0x424, fst)
    data.extend(table)
    for i in range(1, count):
        name, start, length = struct.unpack_from('>III', table, 12*i)
        if name >> 24:
            raise ValueError('Expected flat filesystem')
        filename = table[12*count+name:].split(b'\0', 1)[0]
        payload = source[start:start+length]
        if filename == b'content.id':
            payload = b'ANIMALTOWN-CONTENT-1\ndevelopment\n'
        align(data)
        struct.pack_into('>II', data, fst+12*i+4, len(data), len(payload))
        data.extend(payload)
    align(data, 32768)
    return data


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('release', 'bundle', 'output'):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    with args.output.open('xb') as output:
        output.write(pack(args.release.read_bytes(), args.bundle))
