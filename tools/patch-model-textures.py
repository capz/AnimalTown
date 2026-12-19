"""Opt-in coarse-first texture publication on the pinned model runtime."""
from pathlib import Path
import re, shutil, sys
root=Path(sys.argv[1]);here=Path(__file__).resolve().parent
def replace(path,old,new,count=1):
    s=path.read_text();assert s.count(old)==count,(path.name,old,s.count(old));path.write_text(s.replace(old,new))
header=root/'include/dnd_model_internal.h'
replace(header,'  struct DndModelResidency *residency;','  struct DndModelResidency *residency;\n  struct TownModelTextures *town_textures;')
replace(header,'  float *draw_depth;', '  float *draw_depth;\n  int town_first_frame;\n  unsigned town_tint;')
replace(header,'#endif','extern int animaltown_villager_tint;\nDndTexture *animaltown_model_texture(DndInstance *instance,unsigned texture);\n#endif')
model=root/'source/model.c'
replace(model,'static void drop_textures(DndModel *m) {','#include "native-model-textures.inc"\nstatic void drop_textures(DndModel *m) {')
replace(model,'      DndTexture *t = &m->texture[i];','      DndTexture *t = &m->texture[i];\n      town_model_texture_drop(m);')
replace(model,'  dnd_model_free(m->texture, &m->bytes);','  dnd_model_free(m->texture, &m->bytes);\n  dnd_model_free(m->town_textures, &m->bytes);')
replace(model,'    ALLOC(clip, m->clips, DndClip);','    ALLOC(clip, m->clips, DndClip);\n    if(!town_model_textures_init(m,package))return false;')
residency=root/'source/model_residency.inc'
replace(residency,'    DndTexture *t=&m->texture[w->texture++];','    DndTexture *t=&m->texture[w->texture++];\n    town_model_texture_drop(m);')
graphics=root/'source/model_graphics.c'
# Per-pass sequence and mesh indices are zero-based. The SDK checks the
# total mesh count before insertion. Keep the full sort depth and tie-break.
replace(graphics,'typedef struct {unsigned object,mesh,sequence;float depth;} ModelSubmission;',
        'typedef struct {unsigned object:8,mesh:12,sequence:12;float depth;} ModelSubmission;')
replace(graphics,'static ModelSubmission submissions[MODEL_SUBMISSION_LIMIT];',"""
_Static_assert(DND_INSTANCE_SLOTS<=256 && MODEL_SUBMISSION_LIMIT<=4096,"Model submission index range");
_Static_assert(sizeof(ModelSubmission)==8,"Model submission storage");
static ModelSubmission submissions[MODEL_SUBMISSION_LIMIT];""")
# Instances sharing a material can now use different textures in one batch.
replace(graphics,'static const DndMaterial *batch_material;', 'static const DndMaterial *batch_material;\nstatic const DndTexture *town_batch_texture;\nstatic unsigned town_batch_tint;')
replace(graphics,'    bool reuse=!authored&&model_batch_active',"""    DndTexture *town_texture=mat->texture>=0?animaltown_model_texture(in,(unsigned)mat->texture):NULL;
    bool reuse=town_batch_tint==in->town_tint&&town_batch_texture==town_texture&&!authored&&model_batch_active""")
replace(graphics,'DndTexture *tx = &model->texture[mat->texture];','DndTexture *tx = town_texture;')
replace(graphics,'DndTexture *tx=&model->texture[mat->secondary];','DndTexture *tx=animaltown_model_texture(in,(unsigned)mat->secondary);')
replace(graphics,'    batch_model=authored?', '    town_batch_tint=in->town_tint;town_batch_texture=town_texture;\n    batch_model=authored?')
hook='#include "animaltown_shadow_union_gx.inc"'
replace(graphics,hook,hook+'\n#if defined(DND_GAMECUBE_STORAGE) || defined(DND_MODEL_GX_TEST)\n#include "native-villager-tint.inc"\n#endif')
replace(graphics,'town_point_tev(mat->texture>=0,next);}',"""town_point_tev(mat->texture>=0,next);
      if(animaltown_villager_tint&&model->town_textures&&town_texture)
        town_villager_tint(next+town_points_active(),town_texture->width);
      else if(in->town_tint){
        unsigned c=in->town_tint;
        town_body_mix(next+town_points_active(),(GXColor){c>>24,(c>>16)&255,(c>>8)&255,c&255});
      }
    }""")
shutil.copyfile(here/'native-villager-tint.inc',root/'include/native-villager-tint.inc')
shutil.copyfile(here/'native-model-textures.inc',root/'include/native-model-textures.inc')
generated=root/'source/generated_program.c';s=generated.read_text()
pattern=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeModelTextures_Tint_[a-z0-9]+)\(intptr_t a0\) \{.*?\n\}'
s,count=re.subn(pattern,r'intptr_t \1(intptr_t a0) { return animaltown_villager_tint=(a0!=0); }',s,flags=re.S)
assert count==1,'Villager tint bridge changed'
# ModelInstance has two managed references before Token. Verify the pinned
# field offset against the compiler's own NativeBytes accessor on each build.
offset=re.search(r'ModelInstance_get_NativeBytes_[a-z0-9]+\(intptr_t a0\) \{.*?block_0:.*?memcpy\(&value,\(\(uint8_t\*\)v\d+\+sizeof\(DndObject\)\+0\+(\d+)\)',s,re.S)
assert offset and int(offset[1])==16,'Instance token layout changed'
for method,args,call in (
    ('SetTint','intptr_t a0, intptr_t a1, intptr_t a2','animaltown_model_tint(token,(int)a1,(unsigned)a2)'),
    ('Eyes','intptr_t a0, intptr_t a1','animaltown_model_eyes(token,(DndArray*)a1)'),
    ('State','intptr_t a0, double a1, intptr_t a2','animaltown_model_texture_state(token,a1,(DndArray*)a2)'),
    ('Apply','intptr_t a0, intptr_t a1, intptr_t a2','animaltown_model_texture_apply(token,(int)a1,(DndArray*)a2)')):
    pattern=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeModelTextures_'+method+r'_[a-z0-9]+)\('+re.escape(args)+r'\) \{.*?\n\}'
    assert len(re.findall(pattern,s,re.S))==1,'Texture bridge changed: '+method
    body='intptr_t \\1('+args+') { int32_t token=0;if(!a0)return -1;memcpy(&token,(uint8_t*)a0+sizeof(DndObject),4);return '+call+'; }'
    if method=='SetTint':body=body.replace('sizeof(DndObject),','sizeof(DndObject)+16,')
    s=re.sub(pattern,body,s,flags=re.S)
s='#include "dnd_model.h"\nextern int animaltown_model_tint(int,int,unsigned);\nextern int animaltown_model_eyes(int,DndArray*);\nextern int animaltown_villager_tint;\nextern int animaltown_model_texture_state(int,float,DndArray*);\nextern int animaltown_model_texture_apply(int,int,DndArray*);\n'+s
generated.write_text(s)
print('Model textures: coarse reloads, optional cache leases, GX publication and ARAM-safe retirement patched')
