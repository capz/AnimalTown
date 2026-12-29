"""Tag the opt-in diagnostic bundle after the regular SDK patches have run.

Pass owner IDs at each allocation site. The service executor and app can
overlap native work, so a mutable 'current owner' would be unsafe.
"""


def replace(path, old, new, count=1):
    source = path.read_text()
    if source.count(old) != count:
        raise SystemExit(f'Pinned memory owner anchor changed in {path.name}: {old}')
    path.write_text(source.replace(old, new))


def model_owners(root):
    model = root / 'source/model.c'
    animation = root / 'source/model_animation.c'
    residency = root / 'source/model_residency.inc'
    # Keep both public allocator signatures. Add the owner to the internal
    # implementation only, before budget checks and the actual aligned request.
    for name in ('alloc', 'alloc_uninitialized'):
        replace(model, f'void *dnd_model_{name}(unsigned size,',
                f'void *town_model_{name}(unsigned owner,unsigned size,')
    replace(model, 'dnd_model_alloc_uninitialized(size, used, budget)',
            'town_model_alloc_uninitialized(owner,size,used,budget)')
    replace(model, 'unsigned *p = memalign(32, total);',
            'unsigned *p = TOWN_MEMALIGN(owner,32,total);')
    replace(model, 'static unsigned texture_cache_bytes;', '''static unsigned texture_cache_bytes;
void *dnd_model_alloc(unsigned size,unsigned *used,unsigned budget){
    return town_model_alloc(used==&texture_cache_bytes?TOWN_MEM_TEXTURE:TOWN_MEM_OTHER,size,used,budget);
}
void *dnd_model_alloc_uninitialized(unsigned size,unsigned *used,unsigned budget){
    return town_model_alloc_uninitialized(used==&texture_cache_bytes?TOWN_MEM_TEXTURE:TOWN_MEM_OTHER,size,used,budget);
}''')
    for reason, size in (('overflow', 'size'), ('budget', 'total')):
        hook = f'town_model_allocation_failed("{reason}",{size},'
        replace(model, hook, f'TOWN_REJECT(owner,TOWN_MEM_{reason.upper()},{size},32);' + hook)
    for field in ('package', 'staged'):
        replace(model, f'm->{field} = dnd_model_alloc(',
                f'm->{field} = town_model_alloc(TOWN_MEM_PACKAGE,', 2 if field == 'package' else 1)
    replace(residency, 'm->staged=dnd_model_alloc_uninitialized(',
            'm->staged=town_model_alloc_uninitialized(TOWN_MEM_PACKAGE,')
    replace(residency, 'w->copy_buffer=dnd_model_alloc(',
            'w->copy_buffer=town_model_alloc(TOWN_MEM_DMA,')
    replace(root / 'include/native-building-retained.inc', 'compact=dnd_model_alloc(',
            'compact=town_model_alloc(TOWN_MEM_RETAINED,')
    replace(root / 'include/native-static-buildings.inc', 'm->package=dnd_model_alloc_uninitialized(',
            'm->package=town_model_alloc_uninitialized(TOWN_MEM_RETAINED,')
    replace(animation, '#include "dnd_model_internal.h"', '''#include "dnd_model_internal.h"
extern void *town_model_alloc(unsigned,unsigned,unsigned *,unsigned);
extern void *town_model_alloc_uninitialized(unsigned,unsigned,unsigned *,unsigned);
#define dnd_model_alloc(...) town_model_alloc(TOWN_MEM_INSTANCE,__VA_ARGS__)
#define dnd_model_alloc_uninitialized(...) town_model_alloc_uninitialized(TOWN_MEM_INSTANCE,__VA_ARGS__)''')
    for path, owner, guard in (
        (model, 'PACKAGE', 'if (slot < 0) return 0;'),
        (model, 'PACKAGE', 'if (slot < 0)\n    return 0;'),
        (animation, 'INSTANCE', 'if (slot < 0)\n    return 0;'),
    ):
        replace(path, guard, f'if (slot < 0) {{TOWN_REJECT(TOWN_MEM_{owner},TOWN_MEM_SLOTS,0,0);return 0;}}')
    # A shared cache hit can still reject the *logical* charge. These
    # rejections never become an allocator failure for memory admission.
    texture = root / 'include/native-model-textures.inc'
    static = root / 'include/native-static-buildings.inc'
    for path, cause, guard in (
        (model, 'BUDGET', 'if (charge > m->budget || m->bytes > m->budget - charge)\n    '),
        (model, 'SLOTS', 'if (slot < 0)\n    '),
        (texture, 'BUDGET', 'if(charge>m->budget||m->bytes>m->budget-charge)'),
        (texture, 'SLOTS', 'if(slot<0)'),
        (static, 'BUDGET', 'if(charge>m->budget-m->bytes)'),
        (residency, 'BUDGET', 'if (charge>m->budget || m->bytes>m->budget-charge) '),
        (residency, 'SLOTS', 'if (w->free_slot==UINT_MAX) '),
    ):
        result = 'residency_abort(w,-2);return 2;' if path == residency else 'return false;'
        original = guard + ('{' + result + '}' if path == residency else result)
        replace(path, original, guard + f'{{TOWN_REJECT(TOWN_MEM_TEXTURE,TOWN_MEM_{cause},charge,32);{result}}}')
    guard = 'if (length < 160 || length > DND_MODEL_LIMIT || length > budget) {'
    replace(model, guard, guard + """
    if(length>DND_MODEL_LIMIT || length>budget)
      TOWN_REJECT(TOWN_MEM_PACKAGE,TOWN_MEM_BUDGET,length>INT_MAX?INT_MAX:length,32);""")


def draw_owners(root):
    resource = root / 'source/draw_resources.c'
    archive = root / 'include/native-terrain-archive.inc'
    replace(resource, 'static bool allocate_data(Resource *r,int bytes,int alignment)',
            'static bool allocate_data(Resource *r,int bytes,int alignment,unsigned owner)')
    replace(resource, 'malloc(padded+(unsigned)alignment-1)',
            'TOWN_MALLOC(owner,padded+(unsigned)alignment-1,alignment)')
    replace(resource, 'malloc(sizeof(*atlas))', 'TOWN_MALLOC(TOWN_MEM_UI,sizeof(*atlas),32)')
    replace(resource, 'allocate_data(r,r->bytes,32)', 'allocate_data(r,r->bytes,32,TOWN_MEM_UI)')
    replace(resource, 'allocate_data(r,bytes,alignment)', 'allocate_data(r,bytes,alignment,owner)')
    replace(resource, 'static int create(int kind,int bytes,int alignment) {',
            'static int create_owned(int kind,int bytes,int alignment,unsigned owner) {')
    replace(resource, 'if(!r)return town_mesh_resource_failure(kind,dnd_raw_depth()?',
            '''if(!r&&!dnd_raw_depth())TOWN_REJECT(owner,TOWN_MEM_SLOTS,bytes,alignment);
    if(!r)return town_mesh_resource_failure(kind,dnd_raw_depth()?''')
    hook = 'if(bytes>BUDGET-total_bytes)return town_mesh_resource_failure'
    replace(resource, hook, 'if(bytes>BUDGET-total_bytes)TOWN_REJECT(owner,TOWN_MEM_BUDGET,bytes,alignment);\n    ' + hook)
    replace(resource, '    return activate_slot(r,kind);\n}', '''    return activate_slot(r,kind);
}
static int create(int kind,int bytes,int alignment){
    unsigned owner=kind==TEXTURE?TOWN_MEM_TEXTURE:kind==MESH?TOWN_MEM_MESH:
                   kind==CANVAS?TOWN_MEM_UI:TOWN_MEM_OTHER;
    return create_owned(kind,bytes,alignment,owner);
}''')
    replace(archive, 'static int ta_buffer(int bytes){int token=create(BUFFER,bytes,32);if(token)ta_bytes+=bytes;return token;}',
            '''static int ta_owned_buffer(int bytes,unsigned owner){
    int token=create_owned(BUFFER,bytes,32,owner);if(token)ta_bytes+=bytes;return token;
}
static int ta_buffer(int bytes){return ta_owned_buffer(bytes,TOWN_MEM_TERRAIN);}''')
    replace(archive, 'malloc((size_t)bytes+31u)', 'TOWN_MALLOC(TOWN_MEM_TERRAIN,(size_t)bytes+31u,32)')
    replace(root / 'include/native-terrain-regions.inc', 'tr_input=ta_buffer(TR_STAGE);tr_output=ta_buffer(TR_STAGE);',
            'tr_input=ta_owned_buffer(TR_STAGE,TOWN_MEM_MESH);tr_output=ta_owned_buffer(TR_STAGE,TOWN_MEM_DMA);')


def patch_owners(root):
    model_owners(root)
    draw_owners(root)
    # Guard the startup allocation explicitly. Counting it as static BSS in
    # a different SDK would make the allocation cohort misleading.
    if (root / 'source/main.c').read_text().count('managed_heap_memory = calloc(1, DND_MANAGED_HEAP_BYTES);') != 1:
        raise SystemExit('Pinned managed arena allocation changed')
    # Card sectors and save containers are tagged by storage.c and
    # storage_gamecube.c. Do not count disc-mount bookkeeping as a save.
    replace(root / 'source/storage_gamecube.c', 'MountDiscGate *gate=calloc(1,sizeof(*gate));',
            'MountDiscGate *gate=TOWN_CALLOC(TOWN_MEM_OTHER,1,sizeof(*gate));')
    # The translation units with one dominant purpose need only a default
    # category. Unknown (system, network, etc.) deliberately remains Other.
    for path in (root / 'source').glob('*.c'):
        name = path.stem
        if name.startswith(('audio', 'platform_player', 'platform_mixer')):
            owner = 'AUDIO'
        elif name.startswith(('card_', 'storage')):
            owner = 'SAVE'
        elif name.startswith('platform_font'):
            owner = 'UI'
        elif name == 'model_animation':
            owner = 'INSTANCE'
        elif name == 'main':
            owner = 'MANAGED'
        elif name == 'draw_resources':
            owner = 'MESH'
        elif name == 'animaltown_texture_preload':
            owner = 'TEXTURE'
        else:
            continue
        text = path.read_text()
        include = '#include "native-memory-pressure.h"\n'
        if include not in text:
            text = include + text
        path.write_text(f'#define TOWN_MEMORY_OWNER TOWN_MEM_{owner}\n' + text)
