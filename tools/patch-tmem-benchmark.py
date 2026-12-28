"""GX texture residency for the standalone benchmark and gameplay profiles.

Do not silently adapt to changed SDK internals: the verified anchors must
match the bundled SDK before any console candidate can be built.
"""
from pathlib import Path
import re
import shutil
import sys

root=Path(sys.argv[1])
here=Path(__file__).resolve().parent

def replace_once(path,old,new):
    s=path.read_text()
    assert s.count(old)==1,(str(path),old,s.count(old))
    path.write_text(s.replace(old,new,1))

for name in ('native-tmem-benchmark.h','native-tmem-layout.h','dnd_gx_preload.h','dnd_gx_profile.h'):
    shutil.copyfile(here/name,root/'include'/name)
shutil.copyfile(here/'native-tmem-benchmark.c',root/'source/animaltown_tmem_benchmark.c')

resource=root/'source/draw_resources.c'
replace_once(resource,'#include "dnd_draw.h"','#include "dnd_draw.h"\n#include "native-tmem-benchmark.h"')
replace_once(resource,'static void release(Resource *r) {', '''/* The explicit immutable benchmark owner alone may retire native pixels.
 * Keep the logical byte count and token/generation for material and atlas
 * metrics, but native draw_total_bytes is actual outstanding payload bytes. */
int animaltown_tmem_promote_token(int token) {
    Resource *r=find(token,TEXTURE);
    if(!r||!r->allocation||r->platform_font||r->holds||r->io_busy||
       r->levels!=1||dnd_device_active()||dnd_raw_depth())return 0;
    unsigned char *key=animaltown_tmem_preload(r->data,r->bytes,r->width,r->height,r->format);
    if(!key)return 0;
    free(r->allocation);r->allocation=NULL;r->data=key;
    total_bytes-=r->bytes;
    dnd_draw_backend_invalidate_cache();
    return r->bytes;
}
static void release(Resource *r) {''')
replace_once(resource,'if(!r->platform_font || --platform_atlas->references==0){',
             'if(animaltown_tmem_release(r->data)){ /* Pixel allocation was already retired. */ }\n    else if(!r->platform_font || --platform_atlas->references==0){')
replace_once(resource,'static bool detach_font(Resource *r) {',
             'static bool detach_font(Resource *r) {\n    if(animaltown_tmem_key(r->data))return false;')
replace_once(resource,'if(!r || r->platform_font || !payload ||',
             'if(!r || !r->allocation || r->platform_font || !payload ||')
replace_once(resource,'if(!r||r->platform_font||offset<0||count!=r->bytes)',
             'if(!r||!r->allocation||r->platform_font||offset<0||count!=r->bytes)')
# Explicit native immutable promotion excludes RGBA8 (and all mip chains).
# Do not let the generic RGBA replacement path accidentally change that rule.
replace_once(resource,'if(dnd_device_active()||dnd_raw_depth()||!r||(r->format!=6&&r->format!=4)',
             'if(dnd_device_active()||dnd_raw_depth()||!r||!r->allocation||(r->format!=6&&r->format!=4)')

gx=root/'source/graphics_gx.c'
replace_once(gx,'#include "animaltown_water_probe.inc"','#include "native-tmem-benchmark.h"\n#include "animaltown_water_probe.inc"')
# Preserve the water probe's actual map observations for both kinds of
# binding. The dedicated optics pass also uses promoted water images.
probe=root/'source/animaltown_water_probe.inc'
replace_once(probe,'''static void town_water_load_texture(GXTexObj *texture,unsigned map){
    GX_LoadTexObj(texture,map);''','''static void town_water_load_texture(GXTexObj *texture,const void *key,unsigned map){
    animaltown_tmem_bind(texture,key,(u8)map);''')
replace_once(probe,'#define GX_LoadTexObj town_water_load_texture','')
replace_once(gx,'GX_LoadTexObj(&tex,GX_TEXMAP0);','town_water_load_texture(&tex,texture->data,GX_TEXMAP0);')
replace_once(gx,'GX_LoadTexObj(&tex,GX_TEXMAP1);','town_water_load_texture(&tex,secondary->data,GX_TEXMAP1);')
replace_once(root/'source/animaltown_water_optics.inc','GX_LoadTexObj(&object,(u8)map);',
             'town_water_load_texture(&object,texture->data,(u8)map);')
replace_once(gx,'const unsigned char *destination=texture->data;',
             'if(animaltown_tmem_key(texture->data)){dnd_exception_throw(DND_EXCEPTION_INVALID_OPERATION,"Cannot capture to an immutable TMEM benchmark texture.");return;}\n    const unsigned char *destination=texture->data;')

if '--game' in sys.argv:
    shutil.copyfile(here/'native-tmem-overlay.inc',root/'include/native-tmem-overlay.inc')
    with (root/'source/animaltown_tmem_benchmark.c').open('a') as source:
        source.write('\n#ifdef DND_GAMECUBE_STORAGE\n#include "native-tmem-overlay.inc"\n#endif\n')
    replace_once(gx,'    overlay_serial++;',
                 '    animaltown_tmem_overlay_frame(dnd_performance_visible());\n    overlay_serial++;')
    replace_once(root/'include/dnd_performance.h','#define DND_PERFORMANCE_ROWS 13','#define DND_PERFORMANCE_ROWS 15')
    panel=root/'source/performance.c'
    replace_once(panel,'#include "native-memory-overlay.inc"',
                 '#include "native-memory-overlay.inc"\n#include "native-tmem-benchmark.h"')
    replace_once(panel,'  int row = 4;', '''  int row = 4;
#ifdef DND_GAMECUBE_STORAGE
  animaltown_tmem_overlay_lines(lines[row],lines[row+1],DND_PERFORMANCE_COLUMNS);
  row += 2;
#endif''')

# This namespace-free game type uses the same pinned AOT object ABI as the
# existing native model bridges: Texture2D.Token is its first 32-bit field.
generated=root/'source/generated_program.c'
s=generated.read_text()
for method,args,body in (
    ('Configure','intptr_t a0','return animaltown_tmem_configure((int)a0);'),
    ('Promote','intptr_t a0','int32_t token=0;if(!a0)return 0;memcpy(&token,(uint8_t*)a0+sizeof(DndObject),4);return animaltown_tmem_promote_token(token);'),
    ('Stats','intptr_t a0','DndArray *a=(DndArray*)a0;if(!a||a->element_size!=4||a->elements_are_references)return -1;return animaltown_tmem_stats((int*)a->data,(int)a->length);'),
    ('Stop','void','return animaltown_tmem_stop();')):
    if "--game" in sys.argv and method in ("Stats","Stop"):continue
    # Generated parameter names can change; normalize the bridge signature.
    signature=r'void' if args=='void' else r'intptr_t \w+'
    pattern=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeTmemBenchmark_'+method+r'_[a-z0-9]+)\('+signature+r'\) \{.*?\n\}'
    s,count=re.subn(pattern,lambda m:'intptr_t '+m.group(1)+'('+args+') { '+body+' }',s,flags=re.S)
    assert count==1,('TMEM AOT bridge changed',method,count)
s='#include "dnd_managed.h"\n#include "native-tmem-benchmark.h"\nextern int animaltown_tmem_promote_token(int);\n'+s
generated.write_text(s)
print('Experimental TMEM benchmark: explicit native preload, release, bind and mutation guards')
