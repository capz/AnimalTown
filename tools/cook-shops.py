"""Run python tools/cook-shops.py <directory with the four exported GLBs>. Requires Pillow."""
import io
import json
from pathlib import Path
import struct
import sys
from PIL import Image

output = Path('assets/models/interiors/shops')
output.mkdir(parents=True, exist_ok=True)


def texture(source):
    image = Image.open(io.BytesIO(source)).convert('RGB').resize((256, 256), Image.Resampling.LANCZOS)
    buf = bytearray()
    for y in range(0, 256, 4):
        for x in range(0, 256, 4):
            for j in range(4):
                for i in range(4):
                    r, g, b = image.getpixel((x+i, y+j))
                    buf.extend(struct.pack('>H', (r>>3)<<11 | (g>>2)<<5 | (b>>3)))
    return buf


def convert(name, size, number):
    data = (Path(sys.argv[1]) / (name+'.glb')).read_bytes()
    magic, version, total, length, kind = struct.unpack_from('<4sIII4s', data)
    assert (magic, version, total, kind) == (b'glTF', 2, len(data), b'JSON')
    gltf = json.loads(data[20:20+length])
    raw = data[28+length:]

    def view(index):
        v = gltf['bufferViews'][index]
        assert 'byteStride' not in v
        start = v.get('byteOffset', 0)
        return raw[start:start+v['byteLength']]

    def array(index):
        a = gltf['accessors'][index]
        assert not a.get('byteOffset')
        fmt = {5123:'H', 5125:'I', 5126:'f'}[a['componentType']]
        count = {'SCALAR':1, 'VEC2':2, 'VEC3':3}[a['type']]
        result = list(struct.iter_unpack('<'+str(count)+fmt, view(a['bufferView'])))
        assert len(result) == a['count']
        return result

    # Static floor and fixtures, rear, east, west. The open front is handled in-game.
    sections = [({}, []) for _ in range(4)]
    displays = []
    for node in gltf['nodes']:
        label = node['name']
        if label.startswith('Sample - '):
            continue
        assert not any(key in node for key in ('rotation','scale','matrix','children'))
        tx, ty, tz = node.get('translation', (0,0,0))
        tx += size/2
        tz += size/2
        if label.startswith('Daily display '):
            displays.append((round(tx, 2), round(tz, 2)))
        part = {'Rear wall and fascia':1, 'East wall':2, 'West wall':3}.get(label, 0)
        if label.startswith('Cold case '):
            part = 2
        if label == 'Wall rack':
            part = 3
        vertices, indices = sections[part]
        for prim in gltf['meshes'][node['mesh']]['primitives']:
            assert prim.get('mode',4) == 4
            pos, normals, uv = [array(prim['attributes'][key]) for key in ('POSITION','NORMAL','TEXCOORD_0')]
            remap = []
            for (x,y,z), (nx,ny,nz), (u,v) in zip(pos,normals,uv,strict=True):
                light = min(255, round(209+46*ny+19*nz-13*nx))
                if prim['material'] < len(gltf['materials']) and 'emissiveFactor' in gltf['materials'][prim['material']]:
                    light = 255
                key = struct.pack('<hhhHHB', round((x+tx)*1000), round((y+ty)*1000),
                                  round((z+tz)*1000), round(u*65535), round(v*65535), light)
                remap.append(vertices.setdefault(key,len(vertices)))
            indices.extend(remap[i] for i, in array(prim['indices']))

    # Cap the exposed edges beneath the cutaway so oblique cameras cannot see
    # through to the background between the upper slab and the descending treads.
    if number == 3:
        vertices, indices = sections[0]
        rim = [(7100,1750),(8700,1750),(8700,6300),(7100,6300)]
        for (x,z),(xx,zz) in zip(rim,rim[1:]+rim[:1]):
            corners = [(x,-2500,z),(xx,-2500,zz),(xx,-20,zz),(x,-20,z)]
            for i in (0,1,2,0,2,3):
                key = struct.pack('<hhhHHB', *corners[i], 53248, 45056, 184)
                indices.append(vertices.setdefault(key,len(vertices)))

    assert displays == [[(2.65,2.78)], [(2,3.1),(5,3.1),(3.5,4.6)],
                        [(2,3.45),(5,3.45),(3.5,5.65)],
                        [(1.5,2.55),(3.7,2.55),(5.9,2.55),(2.5,5.6),(5,5.6)]][number]
    result = bytearray(b'ATS1')
    triangles = 0
    for vertices, indices in sections:
        assert 3 <= len(vertices) <= 10000 and len(indices)%3 == 0
        triangles += len(indices)//3
        result.extend(struct.pack('<HH', len(vertices), len(indices)))
        result.extend(b''.join(vertices))
        result.extend(struct.pack('<'+'H'*len(indices), *indices))
    assert triangles <= 5000
    print(name, triangles, len(result))
    (output / ('shop%d.bin'%number)).write_bytes(result)
    return view(gltf['images'][0]['bufferView'])


names = ['CandyShop','ConvenienceStore','DepartmentGround','DepartmentUpper']
images = [convert(name, size, number) for number,(name,size) in enumerate(zip(names,[5,7,9,9]))]
assert len(set(images)) == 1
(output / 'shops.rgb').write_bytes(texture(images[0]))
