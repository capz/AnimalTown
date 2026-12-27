"""Build the nine catalogue meshes. Local Y is up, +Z is front, one tile is one metre."""
import argparse
import json
from math import cos, sin, pi, hypot, atan2
from pathlib import Path
from struct import pack, unpack_from

BANK = Path(__file__).resolve().parents[1] / 'assets/models/furniture/furniture.bin'
PINE, HONEY, END, BARK = 'd78a48', 'edaf61', 'a45831', '613824'
CREAM, MINT, TEAL, FOREST = 'ffebbb', '91d2a3', '398b76', '225854'
BRASS, GOLD, CORAL, IRON = 'd39040', 'ffcb54', 'e7613b', '393334'


class Mesh:
    def __init__(self, number, name, width=1, depth=1):
        self.id, self.name = number, name
        self.tiles = width, depth
        self.points = {}
        self.indices = []

    def face(self, points, color, shade=1):
        rgb = tuple(min(255, round(v * shade)) for v in bytes.fromhex(color))
        ids = []
        for point in points:
            key = tuple(round(v * 1000) for v in point) + rgb
            ids.append(self.points.setdefault(key, len(self.points)))
        for i in range(2, len(ids)):
            self.indices.extend((ids[0], ids[i-1], ids[i]))

    def box(self, x, y, z, w, h, d, color, roll=0, pitch=0):
        """Centred in X/Z, measured from the base in Y. Tilts about its centre."""
        pt = []
        for a,b,c in ((-1,-1,-1),(1,-1,-1),(1,1,-1),(-1,1,-1),
                      (-1,-1,1),(1,-1,1),(1,1,1),(-1,1,1)):
            u,v,t = a*w/2, b*h/2, c*d/2
            u,v = u*cos(roll)-v*sin(roll), u*sin(roll)+v*cos(roll)
            v,t = v*cos(pitch)-t*sin(pitch), v*sin(pitch)+t*cos(pitch)
            pt.append((x+u, y+h/2+v, z+t))
        for corners,shade in (((0,3,2,1),.68),((4,5,6,7),.87),((0,4,7,3),.95),
                              ((1,2,6,5),.72),((3,7,6,2),1.08),((0,1,5,4),.52)):
            self.face([pt[i] for i in corners],color,shade)

    def lathe(self, x, z, profile, colors, n=8, pleats=False):
        """Stack rings from bottom to top. Bake warm, directional facet colours."""
        prev = None
        for k,(y,r) in enumerate(profile):
            ring = [(x+r*cos(2*pi*i/n), y, z+r*sin(2*pi*i/n)) for i in range(n)]
            if prev is None:
                self.face(ring,colors[0],.65)
            else:
                for i in range(n):
                    f = .92-.12*cos(2*pi*(i-.5)/n)
                    if pleats and i%2: f *= .88
                    self.face([prev[i-1],ring[i-1],ring[i],prev[i]],colors[k-1],f)
            prev = ring
        self.face(ring[::-1],colors[-1],1.08)

    def beam(self, x1,y1,x2,y2,z, thick, color):
        self.box((x1+x2)/2,(y1+y2-thick)/2,z,hypot(x1-x2,y1-y2)+thick*.45,
                 thick,thick,color,atan2(y2-y1,x2-x1))


def chair():
    m = Mesh(10,'Pine chair')
    for x in (-.31,.31):
        for z in (-.30,.30):
            m.box(x,0,z,.095,.43 if z>0 else 1.12,.10,END)
            m.box(x,.04,z,.10,.045,.11,HONEY)
        m.box(x,.17,0,.052,.065,.63,PINE)
    m.box(0,.35,0,.77,.13,.77,PINE)
    m.box(0,.48,.015,.67,.075,.65,TEAL)
    m.box(0,.555,.015,.61,.025,.59,MINT)
    m.box(0,.635,-.30,.58,.10,.074,HONEY)
    m.box(0,.83,-.30,.78,.245,.11,PINE)
    m.box(0,1.075,-.30,.82,.055,.15,HONEY)
    m.box(0,.897,-.236,.11,.11,.015,CREAM,pi/4)
    for x in (-.30,.30):
        m.box(x,.92,-.235,.046,.046,.02,BARK)
    return m


def table():
    m = Mesh(11,'Garden table',2)
    for x in (-.79,.79):
        for z in (-.305,.305):
            m.box(x,0,z,.12,.685,.12,END)
            m.box(x,.035,z,.136,.075,.136,PINE)
        m.box(x,.18,0,.08,.08,.63,PINE)
    for z in (-.33,.33):
        m.box(0,.53,z,1.59,.138,.074,PINE)
    m.box(0,.20,0,1.6,.09,.07,END)
    for i in range(4):
        z=(i-1.5)*.229
        m.box(0,.66,z,1.91,.109,.222,[PINE,HONEY,'e9a057',HONEY][i])
        for x in (-.795,.795):
            m.face([(x-.021,.77,z-.021),(x-.021,.77,z+.021),
                    (x+.021,.77,z+.021),(x+.021,.77,z-.021)],END)
    return m


def chime():
    m=Mesh(12,'Clay chime')
    m.box(0,0,0,.57,.07,.5,BARK)
    m.box(0,.07,0,.50,.05,.43,PINE)
    for x in (-.215,.215):
        m.box(x,.11,0,.057,.665,.065,END)
        m.box(x,.11,0,.085,.09,.09,HONEY)
    m.box(0,.74,0,.60,.075,.27,FOREST)
    m.box(0,.815,0,.50,.065,.22,TEAL)
    m.box(0,.88,0,.35,.035,.15,MINT)
    m.box(0,.29,0,.015,.46,.015,IRON)
    m.lathe(0,0,[(.405,.162),(.45,.162),(.46,.13),(.59,.105),(.645,.04)],
            [BRASS,CREAM,CORAL,'ff9462'])
    m.box(0,.15,0,.094,.16,.022,MINT,.15)
    m.box(0,.205,.015,.044,.044,.01,TEAL,pi/4)
    return m


def stall():
    m=Mesh(13,'Market stall',2)
    for x in (-.82,.82):
        m.box(x,0,-.335,.105,1.77,.105,END)
        m.box(x,0,.335,.105,1.58,.105,END)
    m.box(0,.14,0,1.64,.52,.65,END)
    for i in range(5):
        m.box((i-2)*.30,.18,.342,.284,.45,.054,PINE if i%2==0 else HONEY)
    m.box(0,.11,.37,1.68,.084,.085,BARK)
    m.box(0,.65,0,1.93,.115,.9,HONEY)
    for x in (-.42,.42):
        m.box(x,.765,0,.77,.105,.62,BARK)
        m.box(x,.81,.31,.77,.10,.045,PINE)
        for i in range(6):
            u,v=x+(i%3-1)*.223,(i//3-.5)*.245
            m.lathe(u,v,[(.85,.075),(.93,.112),(1.014,.055)],
                    [CORAL,'ff8061'] if x<0 else [BRASS,GOLD],5)
    for i in range(8):
        x=(i-3.5)*.24
        c=TEAL if i%2==0 else MINT
        m.box(x,1.676,0,.241,.084,.97,c,pitch=.24)
        m.box(x,1.448,.442,.24,.14,.065,c)
        m.box(x,1.415,.442,.175,.038,.06,c)
    m.box(0,1.795,-.442,1.96,.07,.073,FOREST)
    return m


def lamp():
    m=Mesh(25,'Reading lamp')
    m.lathe(0,0,[(0,.19),(.052,.213),(.097,.174),(.114,.112),(.17,.067),
                 (.42,.043),(.495,.124)],[BARK,END,BRASS,TEAL,FOREST,BRASS],10)
    m.lathe(0,0,[(.415,.315),(.45,.315),(.764,.16),(.798,.16)],
            [GOLD,'ffeba1',BRASS],12,True)
    m.lathe(0,0,[(.798,.105),(.815,.083)],['fff5cd'],10)
    m.box(.13,.21,.04,.011,.217,.011,BARK)
    m.box(.13,.19,.04,.037,.037,.037,BRASS,pi/4)
    return m


def bedroll():
    m=Mesh(45,'Camp bedroll',1,3)
    m.box(0,0,0,.84,.105,2.7,BARK)
    m.box(0,.10,0,.89,.087,2.8,CREAM)
    for i in range(6):
        m.box(0,.183,1.2-i*.366,.91,.127,.352,['407467','578b70'][i%2])
    for z in (-.715,1.237):
        m.box(0,.304,z,.914,.025,.066,MINT)
    for z in (-.605,1.127):
        m.box(0,.31,z,.911,.011,.028,CREAM)
    m.box(0,.18,-1.076,.784,.155,.48,'f5ce8c')
    m.box(0,.335,-1.076,.689,.048,.39,CREAM)
    for x in (-.298,.298):
        m.box(x,.38,-1.076,.045,.01,.399,'ecaf6a')
    return m


def rug():
    m=Mesh(46,'Braided rug',2,2)
    n=24
    def point(r,i,y=.036):
        return r*cos(i*2*pi/n),y,r*sin(i*2*pi/n)
    colors=['e9a054',CREAM,END,HONEY,CREAM,'c06a39']
    radii=[.49,.535,.593,.724,.803,.86,.923]
    m.face([point(radii[0],i) for i in reversed(range(n))],'ffda91')
    for i in range(n):
        for j,c in enumerate(colors):
            a,b=radii[j:j+2]
            m.face([point(a,i),point(a,i+1),point(b,i+1),point(b,i)],c,.83 if j in (2,4) and i%2 else 1)
        m.face([point(.923,i),point(.923,i+1),point(.923,i+1,0),point(.923,i,0)],END)
        m.face([point(.63,i,.038),point(.68,i+.5,.038),point(.749,i,.038),point(.68,i-.5,.038)],CREAM)
    m.face([point(.923,i,0) for i in range(n)],BARK)
    return m


def crate():
    m=Mesh(47,'Camp crate')
    m.box(0,.03,0,.766,.585,.766,BARK)
    for i in range(3):
        for side in (-1,1):
            c=[PINE,END,'cd8048'][i]
            m.box(0,.075+i*.173,.39*side,.775,.162,.055,c)
            m.box(.39*side,.075+i*.173,0,.055,.162,.775,c)
        m.box((i-1)*.277,.615,0,.266,.062,.833,HONEY if i!=1 else PINE)
    for x in (-.36,.36):
        for z in (-.36,.36):
            m.box(x,0,z,.128,.624,.128,HONEY)
            for y in (.075,.535):
                m.box(x,y,z*1.188,.044,.044,.024,IRON)
    for z in (-.427,.427):
        m.beam(-.295,.105,.295,.548,z,.068,HONEY)
        m.box(0,.432,z,.186,.061,.041,BARK)
    return m


def lantern():
    m=Mesh(48,'Camp lantern')
    m.lathe(0,0,[(0,.182),(.066,.216),(.121,.174),(.16,.19),(.185,.16),
                 (.45,.161),(.5,.223),(.542,.187),(.587,.13),(.645,.092)],
            [IRON,BARK,BRASS,IRON,'ffe890',IRON,BARK,IRON,BRASS],10)
    for a in range(4):
        x,z=.13*cos(a*pi/2)*1.3,.13*sin(a*pi/2)*1.3
        m.box(x,.143,z,.026,.354,.026,IRON)
    for sign in (-1,1):
        m.beam(.20*sign,.474,.22*sign,.704,0,.03,IRON)
        m.beam(.22*sign,.704,.13*sign,.834,0,.03,IRON)
    m.box(0,.819,0,.267,.038,.045,BARK)
    m.box(0,.819,0,.15,.057,.052,HONEY)
    return m


def bank(meshes):
    data=bytearray(b'ATF2')
    for m in meshes:
        if len(m.points)>2048 or len(m.indices)>3600:
            raise ValueError(f'{m.name} exceeds console limits')
        data += pack('<HHH',m.id,len(m.points),len(m.indices))
        for point in m.points:
            x,y,z=point[:3]
            if abs(x)>500*m.tiles[0] or abs(z)>500*m.tiles[1] or y<0:
                raise ValueError(f'{m.name} exceeds its footprint at {point}')
            data += pack('<hhhBBB',*point)
        # GX uses the opposite front winding to glTF. AnimalTown always
        # culls backfaces in 3D, even for materials marked double-sided.
        for i in range(0,len(m.indices),3):
            a,b,c=m.indices[i:i+3]
            data += pack('<3H',a,c,b)
    return data


def export_glb(path, meshes, layout):
    """Use exactly the quantized positions and sRGB colours sent to GX."""
    doc = dict(asset=dict(version='2.0', generator='AnimalTown furniture'),
               scenes=[dict(nodes=list(range(len(meshes))))], scene=0,
               nodes=[], meshes=[], accessors=[], bufferViews=[],
               extensionsUsed=['KHR_materials_unlit'],
               materials=[dict(name='Baked colours', doubleSided=True,
                               extensions={'KHR_materials_unlit':{}},
                               pbrMetallicRoughness=dict(metallicFactor=0,roughnessFactor=1))])
    data=bytearray()

    def accessor(raw, size, kind, count, **props):
        while len(data)%4:
            data.append(0)
        index=len(doc['bufferViews'])
        doc['bufferViews'].append(dict(buffer=0,byteOffset=len(data),byteLength=len(raw),
                                       target=34963 if kind=='SCALAR' else 34962))
        doc['accessors'].append(dict(bufferView=index,componentType=size,type=kind,count=count,**props))
        data.extend(raw)
        return index

    def linear(channel):
        c=channel/255
        return c/12.92 if c<=.04045 else ((c+.055)/1.055)**2.4

    for idx,m in enumerate(meshes):
        x,y,z,turn=layout[m.id]
        doc['nodes'].append(dict(name=m.name,mesh=idx,translation=[x,y,z],
                                 rotation=[0,-sin(turn*pi/4),0,cos(turn*pi/4)],
                                 extras=dict(item=m.id,footprint=list(m.tiles))))
        vertices=[[v/1000 for v in vertex[:3]] for vertex in m.points]
        a=accessor(b''.join(pack('<3f',*v) for v in vertices),5126,'VEC3',len(vertices),
                   min=list(map(min,zip(*vertices))),max=list(map(max,zip(*vertices))))
        b=accessor(b''.join(pack('<3f',*map(linear,v[3:])) for v in m.points),5126,'VEC3',len(vertices))
        c=accessor(pack(f'<{len(m.indices)}H',*m.indices),5123,'SCALAR',len(m.indices))
        primitive=dict(attributes=dict(POSITION=a,COLOR_0=b),indices=c,material=0)
        doc['meshes'].append(dict(name=m.name,primitives=[primitive]))
    doc['buffers']=[dict(byteLength=len(data))]
    while len(data)%4:
        data.append(0)
    header=json.dumps(doc,separators=(',',':')).encode()
    header+=b' '*(-len(header)%4)
    path.write_bytes(pack('<4sIII4s',b'glTF',2,28+len(header)+len(data),len(header),b'JSON')
                     +header+pack('<I4s',len(data),b'BIN\0')+data)


def check_bank(data, meshes):
    """Exercise the runtime framing and check every triangle after quantizing."""
    at=4
    if data[:4]!=b'ATF2':
        raise ValueError('Bad header')
    for m in meshes:
        number,count,length=unpack_from('<HHH',data,at)
        at+=6
        if number!=m.id or length%3 or count!=len(m.points) or length!=len(m.indices):
            raise ValueError(f'Bad record for {m.name}')
        points=[unpack_from('<hhhBBB',data,at+9*i) for i in range(count)]
        at+=9*count
        if min(p[1] for p in points)!=0:
            raise ValueError(f'Floating base for {m.name}')
        if number in (11,47) and max(p[1] for p in points)!={11:770,47:677}[number]:
            raise ValueError(f'Incorrect surface height for {m.name}')
        for i in range(0,length,3):
            a,b,c=(points[j] for j in unpack_from('<3H',data,at+2*i))
            if [a,b,c]!=[points[m.indices[i+j]] for j in (0,2,1)]:
                raise ValueError(f'Incorrect GX winding in {m.name}')
            u=[b[k]-a[k] for k in range(3)]
            v=[c[k]-a[k] for k in range(3)]
            if all(u[k]*v[k-1]==v[k]*u[k-1] for k in range(3)):
                raise ValueError(f'Degenerate triangle in {m.name}')
        at+=2*length
    if at!=len(data):
        raise ValueError('Trailing furniture data')


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check', action='store_true',help='Verify the committed bank without writing it')
    parser.add_argument('--glb', type=Path, help='Also export a directory of individual GLBs and a test arrangement')
    args=parser.parse_args()
    meshes=[chair(),table(),chime(),stall(),lamp(),bedroll(),rug(),crate(),lantern()]
    data=bank(meshes)
    check_bank(data,meshes)
    if args.check:
        if BANK.read_bytes()!=data:
            raise ValueError('Stale furniture assets. Run python3 tools/furniture.py')
    else:
        BANK.parent.mkdir(parents=True,exist_ok=True)
        BANK.write_bytes(data)
    if args.glb:
        args.glb.mkdir(parents=True,exist_ok=True)
        for m in meshes:
            export_glb(args.glb/(m.name.lower().replace(' ','-')+'.glb'),[m],{m.id:(0,0,0,0)})
        export_glb(args.glb/'decorating-test.glb',meshes,{
            10:(-2.5,0,-.5,1), 11:(0,0,-.5,0), 12:(-1.5,0,-2.5,0),
            13:(2,0,-2.5,0), 25:(-.5,.77,-.5,0), 45:(-3.5,0,-1.5,0),
            46:(-2,0,1,0), 47:(2.5,0,-.5,0), 48:(2.5,.677,-.5,0)})
    print(f'{len(meshes)} furniture meshes, {sum(len(m.indices) for m in meshes)//3} triangles, {len(data)} bytes')


if __name__=='__main__':
    main()
