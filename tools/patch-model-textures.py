"""Opt-in coarse-first texture publication on the pinned model runtime."""
from pathlib import Path
import re, shutil, sys
root=Path(sys.argv[1]);here=Path(__file__).resolve().parent
def replace(path,old,new,count=1):
    s=path.read_text();assert s.count(old)==count,(path.name,old,s.count(old));path.write_text(s.replace(old,new))
header=root/'include/dnd_model_internal.h'
replace(header,'  struct DndModelResidency *residency;','  struct DndModelResidency *residency;\n  struct TownModelTextures *town_textures;')
replace(header,'#endif','DndTexture *animaltown_model_texture(DndModel *model,unsigned texture);\n#endif')
model=root/'source/model.c'
replace(model,'static void drop_textures(DndModel *m) {','#include "native-model-textures.inc"\nstatic void drop_textures(DndModel *m) {')
replace(model,'      DndTexture *t = &m->texture[i];','      DndTexture *t = &m->texture[i];\n      town_model_texture_drop(m);')
replace(model,'  dnd_model_free(m->texture, &m->bytes);','  dnd_model_free(m->texture, &m->bytes);\n  dnd_model_free(m->town_textures, &m->bytes);')
replace(model,'    ALLOC(clip, m->clips, DndClip);','    ALLOC(clip, m->clips, DndClip);\n    if(!town_model_textures_init(m,package))return false;')
replace(model,'    if (!texture_acquire(m, t, data))\n      return false;','    if (!texture_acquire(m, t, data))\n      return false;\n    if(!restoring)town_model_share_mid(m);')
residency=root/'source/model_residency.inc'
replace(residency,'    DndTexture *t=&m->texture[w->texture++];','    DndTexture *t=&m->texture[w->texture++];\n    town_model_texture_drop(m);')
graphics=root/'source/model_graphics.c'
replace(graphics,'DndTexture *tx = &model->texture[mat->texture];','DndTexture *tx = animaltown_model_texture(model,(unsigned)mat->texture);')
replace(graphics,'DndTexture *tx=&model->texture[mat->secondary];','DndTexture *tx=animaltown_model_texture(model,(unsigned)mat->secondary);')
shutil.copyfile(here/'native-model-textures.inc',root/'include/native-model-textures.inc')
generated=root/'source/generated_program.c';s=generated.read_text()
for method,args,call in (
    ('State','intptr_t a0, double a1, intptr_t a2','animaltown_model_texture_state(token,a1,(DndArray*)a2)'),
    ('Apply','intptr_t a0, intptr_t a1, intptr_t a2','animaltown_model_texture_apply(token,(int)a1,(DndArray*)a2)')):
    pattern=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeModelTextures_'+method+r'_[a-z0-9]+)\('+re.escape(args)+r'\) \{.*?\n\}'
    assert len(re.findall(pattern,s,re.S))==1,'Texture bridge changed: '+method
    body='intptr_t \\1('+args+') { int32_t token=0;if(!a0)return -1;memcpy(&token,(uint8_t*)a0+sizeof(DndObject),4);return '+call+'; }'
    s=re.sub(pattern,body,s,flags=re.S)
s='#include "dnd_model.h"\nextern int animaltown_model_texture_state(int,float,DndArray*);\nextern int animaltown_model_texture_apply(int,int,DndArray*);\n'+s
generated.write_text(s)
print('Model textures: coarse reloads, optional cache leases, GX publication and ARAM-safe retirement patched')
