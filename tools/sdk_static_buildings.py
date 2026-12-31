"""Guard the opt-in static file loader against changes to the pinned SDK."""
import json
from pathlib import Path
import re
import shutil


def static_assets(root):
    # The patcher also runs in AOT-only tests without any cooked content.
    # Those builds must fail at compile time if they request this candidate.
    catalog = root.parent / 'building-assets.json'
    names = []
    if catalog.exists():
        for stem in sorted(json.loads(catalog.read_text())):
            if stem.endswith('-exterior-closed'):
                continue
            if not re.fullmatch(r'[A-Za-z0-9_-]+', stem):
                raise ValueError('Unsafe building asset name: ' + stem)
            for suffix in ('-tex128', '-vertex-color'):
                names.append(stem + suffix + '.dndmodel')
        rooms = root.parent / 'room-assets.txt'
        if rooms.exists():
            for name in rooms.read_text().splitlines():
                if not re.fullmatch(r'(?:interior-[0-3]-[0-3]|furniture-[0-9]+)\.dndmodel', name):
                    raise ValueError('Unsafe room asset name: ' + name)
                names.append(name)
    rows = []
    for name in names:
        path = root.parent / 'disc' / name
        if not path.is_file():
            return '#error Missing cooked building part: ' + name + '\n'
        data = path.read_bytes()
        if data[:8] != b'DNDM\x00\x00\x00\x03':
            raise ValueError(f'{path} must be recooked as DNDM v3')
        value = 2166136261
        for byte in data:
            value = ((value ^ byte) * 16777619) & 0xffffffff
        rows.append(f'    {{"{name}",{len(data)}u,0x{value:08x}u}},\n')
    return ''.join(rows) or '#error Static building loads require the cooked building catalog\n'


def patch_static_buildings(root, model):
    here = Path(__file__).resolve().parent
    shutil.copyfile(here / 'native-static-buildings.inc', root / 'include/native-static-buildings.inc')
    (root / 'include/native-static-assets.inc').write_text(static_assets(root))

    def patch(old, candidate, keep=True):
        nonlocal model
        if model.count(old) != 1:
            raise ValueError('Pinned static building hook changed: ' + old)
        guard = '#if defined(ANIMALTOWN_STATIC_RETAIN_CANDIDATE) && ANIMALTOWN_STATIC_RETAIN_CANDIDATE\n'
        if keep:
            block = guard + candidate + '\n#endif\n' + old
        else:
            block = guard + candidate + '\n#else\n' + old + '\n#endif'
        model = model.replace(old, block)

    patch('static bool texture_acquire(DndModel *m, DndTexture *t, const void *data) {',
          '#include "native-static-buildings.inc"')
    patch('''  void *copy = dnd_model_alloc(t->size, &texture_cache_bytes, DND_MODEL_LIMIT);
  if (!copy)
    return false;
  memcpy(copy, data, t->size);''', '''  TownStaticLoad *load=town_static_load(m);
  void *copy;
  if(load){
    if(!load->pixels||data!=load->pixels||load->atlas_bytes!=t->size)return false;
    copy=load->pixels;load->pixels=NULL;
  }else{
    copy=dnd_model_alloc(t->size,&texture_cache_bytes,DND_MODEL_LIMIT);
    if(!copy)return false;
    memcpy(copy,data,t->size);
  }''', False)
    patch('#ifdef DND_FEATURE_MODEL_FILES\n  int file = m->file;\n  m->file = 0;\n#endif\n  drop_textures(m);', '  town_static_cleanup(m);')
    patch('  Reader r[6];', '  TownStaticLoad *load=town_static_load(m);')
    patch('''    if (type != i + 1 || off % 32 || off < last || off > m->length ||''',
          '''    if(load){
      const unsigned char *p;unsigned bytes;
      if(!town_static_section(m,load,i,off,len,dnd_model_u32(d+12),&p,&bytes))return false;
      r[i]=(Reader){p,p+bytes,true};
      continue;
    }''')
    patch('''    const unsigned char *data = take(&r[3], size);
    if (!r[3].ok)
      return false;
    t->package_offset = (unsigned)(data - package);''',
          '''    const unsigned char *data;
    if(load){
      if(!r[3].ok||size!=load->atlas_bytes||!load->pixels)return false;
      data=load->pixels;t->package_offset=load->atlas;
      m->budget+=(size+63u)&~31u;
    }else{
      data=take(&r[3],size);
      if(!r[3].ok)return false;
      t->package_offset=(unsigned)(data-package);
    }''', False)
    patch('  DCFlushRange(package,m->length);', '  if(load)DCFlushRange(m->package,load->mesh_bytes);else')
    patch('  m->package = dnd_model_alloc(m->length, &m->bytes, m->budget);',
          '''  const TownStaticAsset *asset=town_static_asset(path);
  if(asset){
    if(!town_static_begin(m,asset)){free(m);dnd_fs_close(file);return 0;}
    dnd_models[slot]=m;
    return m->token;
  }''')
    patch('  unsigned n = m->length - m->position;',
          '''  TownStaticLoad *load=town_static_load(m);
  if(load)return town_static_step(m,load);''')
    # Pending metadata occupies the staged pointer but is never a writable
    # package. A failed static load must also stay terminal until disposal.
    patch('  unsigned char *p = write ? m->staged : m->package;',
          '  if(m->residency_disabled)return -1;')
    patch('  if (!m || m->residency || m->residency_offsets || m->ready || m->restoring || m->file)',
          '  if(m&&m->residency_disabled)return -1;')
    # A retained mesh never has a DNMD directory to inspect for tint trailers.
    patch('  if (!m->ready || !m->package || m->length < 288 || m->authored) return NULL;',
          '  if(town_building_retained(m))return NULL;')
    return model
