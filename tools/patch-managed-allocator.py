"""Patch generated native copies only; reject a changed pinned runtime."""
from pathlib import Path
import re
import shutil
import sys
from sdk_model_policy import keep_original_model_package
from sdk_cmpr import patch_model_texture_format

root=Path(sys.argv[1])
header=root/'include/dnd_managed.h'
text=header.read_text()
assert text.count('    void *free_list;')==1, 'Pinned heap layout changed'
fields=text.index('\n',text.index('    void *free_list;'))
header.write_text(text[:fields]+'''
    void *allocation_tail;
    size_t qualification_occupied;
    size_t qualification_peak;
    uint32_t qualification_epoch;
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
    uint32_t qualification_gc_us;
    uint32_t qualification_gc_max_us;
    uint32_t qualification_ordinary_request;
#endif'''+text[fields:])
source=root/'source/managed_runtime.c'
text=source.read_text()
start=text.index('static void rebuild_free_list(DndManagedHeap *heap) {')
end=text.index('DndObject *dnd_object_new(',start)
region=text[start:end]
legacy=region.count('rebuild_free_list(heap);')==1 and 'block->next = *pending;' not in text
# The SDK's read-only heap statistics walk precedes the allocator. Count
# only the two collector passes that clear marks and reclaim dead blocks.
collector=text[end:]
worklist=(region.count('rebuild_free_list(heap);')==0
          and collector.count('block->next = *pending;')==1
          and collector.count('pending = block->next;')==1
          and collector.count('block = next_block(heap, block)')==2)
assert legacy or worklist, 'Pinned collector/allocator boundary changed'
# Time the entire collector, including explicit calls, stress collections and
# the last free-list rebuild. Never instrument just the allocator retry sites.
entry='void dnd_gc_collect(DndManagedHeap *heap, const DndRootSet *roots) {\n    if (!heap) return;\n    heap->collections++;'
assert collector.count(entry)==1, 'Pinned collector entry changed'
begin=collector.index(entry)
finish=collector.index('\n}',begin)
assert collector[begin:finish].endswith('    rebuild_free_list(heap);'), 'Pinned collector exit changed'
assert 'return' not in collector[begin+len(entry):finish], 'Pinned collector now exits early'
collector=collector[:finish]+'''
#if defined(ANIMALTOWN_MEMORY_DIAGNOSTICS) && defined(GEKKO)
    town_gc_finished(heap,town_gc_start);
#endif'''+collector[finish:]
collector=collector.replace(entry,entry+'''
#if defined(ANIMALTOWN_MEMORY_DIAGNOSTICS) && defined(GEKKO)
    uint32_t town_gc_start=(uint32_t)dnd_timing_now();
#endif''')
source.write_text(text[:start]+'#include "native-managed-allocator.inc"\n\n'+collector)

here=Path(__file__).resolve().parent
for name in ('native-managed-allocator.inc','native-qualification-memory.inc','native-frame-counters.h','native-terrain-mesh.inc','native-ground-ring.inc','native-terrain-archive.inc','native-terrain-regions.inc','native-mesh-diagnostics.inc'):
    shutil.copyfile(here/name,root/'include'/name)
shutil.copyfile(here/'native-frame-counters.c',root/'source/animaltown_frame_counters.c')
# Read the SDK's existing presentation serial; do not add another per-frame
# counter or confuse loading-screen presentations with missed VI retraces.
graphics_source=root/'source/graphics_gx.c'
if graphics_source.exists():
    graphics=graphics_source.read_text()
    # The immediate path only stages triangles and overlay glyphs. Flush at
    # a multiple of both primitive sizes, retaining the normal Draw2D batch.
    limits=('immediate_vertices[1536]', 'immediate_count==1536',
            'glyph_vertices+4>1536', 'glyph_vertices+6>1536')
    for limit in limits:
        assert graphics.count(limit)==1, 'Pinned immediate vertex bound changed: '+limit
        graphics=graphics.replace(limit,limit.replace('1536','TOWN_IMMEDIATE_VERTICES'))
    graphics=graphics.replace('static DndDrawVertex immediate_vertices[',
        '#define TOWN_IMMEDIATE_VERTICES 384\nstatic DndDrawVertex immediate_vertices[')
    assert graphics.count('static unsigned overlay_serial;')==1 and graphics.count('    overlay_serial++;')==1, 'Pinned presentation boundary changed'
    graphics_source.write_text(graphics.replace('static unsigned overlay_serial;', 'static unsigned overlay_serial;\nuint32_t animaltown_graphics_presentations(void){return overlay_serial;}'))
# Retain exact resident geometry/skin/animation while dropping source textures.
# All streaming/copy operations must reject the opt-in compact representation.
patch_model_texture_format(root)
model_source=root/'source/model.c'
model=keep_original_model_package(model_source.read_text())
anchor='/* Texture payloads are immutable and shared across independently loaded models.'
assert model.count(anchor)==1, 'Pinned model retention anchor changed'
model=model.replace(anchor,'#include "native-building-retained.inc"\n'+anchor)
model=model.replace('void *dnd_model_alloc_uninitialized(', '#include "native-model-memory.inc"\nvoid *dnd_model_alloc_uninitialized(',1)
start=model.index('void *dnd_model_alloc_uninitialized(')
end=model.index('\n}',start)
allocation=model[start:end]
assert allocation.count('    return NULL;')==3, 'Pinned model allocation guards changed'
allocation=allocation.replace('if (size > UINT_MAX - 63)\n    return NULL;', 'if (size > UINT_MAX - 63) {town_model_allocation_failed("overflow",size,*used,budget);return NULL;}')
allocation=allocation.replace('if (total > budget || *used > budget - total)\n    return NULL;', 'if (total > budget || *used > budget - total) {town_model_allocation_failed("budget",total,*used,budget);return NULL;}')
allocation=allocation.replace('if (!p)\n    return NULL;', 'if (!p) {town_model_allocation_failed("malloc",total,*used,budget);return NULL;}')
model=model[:start]+allocation+model[end:]
assert model.count('  *used += total;')==1 and model.count('  *used -= p[0];')==1, 'Pinned model allocation accounting changed'
model=model.replace('  *used += total;', '  *used += total;town_model_allocated(total);')
model=model.replace('  *used -= p[0];', '  *used -= p[0];atomic_fetch_sub_explicit(&town_model_live,p[0],memory_order_relaxed);')
shutil.copyfile(here/'native-model-memory.inc',root/'include/native-model-memory.inc')
for name in ('dnd_model_copy','dnd_model_unload'):
    start=model.index('int '+name+'(')
    end=model.index('\n}',start)+2
    body=model[start:end]
    lookup='DndModel *m = dnd_model_find(token, false);'
    assert body.count(lookup)==1, 'Pinned resident building lookup changed: '+name
    body=body.replace(lookup,lookup+'\n  if (!m || town_building_retained(m)) return -1;')
    model=model[:start]+body+model[end:]
model_source.write_text(model)
shutil.copyfile(here/'native-building-retained.inc',root/'include/native-building-retained.inc')
# The focused AOT fixture has no game renderer, ground-ring hooks or
# AnimalTown native bridges. Exercise the exact allocator and model hooks above.
if sys.argv[2:] == ['--mem1-fixture']:
    assert root.name == 'mem1-smoke', 'Expected the isolated MEM1 smoke bundle'
    sys.exit(0)

resource=root/'source/draw_resources.c'
text=resource.read_text()
def replace(old,new):
    global text
    assert text.count(old)==1, 'Pinned resource hook changed: '+old[:60]
    text=text.replace(old,new)
text='#include "native-frame-counters.h"\n'+text
replace('int holds,geometry,extra_bytes;','int holds,geometry,extra_bytes,terrain_parent,terrain_entry;')
# Both ordinary resources and shared font handles commit their slot here.
replace('r->generation++;r->kind=kind;r->levels=1;',
'''r->generation++;r->kind=kind;r->levels=1;
    if(kind==MESH){TOWN_COUNT(TOWN_MESH_CREATES);}
    if(kind==TEXTURE){TOWN_COUNT(TOWN_TEXTURE_CREATES);}''')
replace('static void release(Resource *r) {','static void terrain_detach(Resource *r);\nstatic void release(Resource *r) {\n    if(r->terrain_entry)terrain_detach(r);')
replace('int parent=r->geometry;','if(r->kind==MESH)TOWN_COUNT(TOWN_MESH_RELEASES);\n    int parent=r->geometry,terrain_parent=r->terrain_parent;')
replace('if(base&&--base->holds==0&&base->pending)release(base);','if(base&&--base->holds==0&&base->pending)release(base);\n    if(terrain_parent)(void)dnd_buffer_unhold(terrain_parent);')
replace('dnd_draw_backend_flush(r->data,count,2);','dnd_draw_backend_flush(r->data,count,2);TOWN_COUNT(TOWN_TEXTURE_UPDATES);')
replace('dnd_draw_backend_flush(texture->data,count,2);','dnd_draw_backend_flush(texture->data,count,2);TOWN_COUNT(TOWN_TEXTURE_UPDATES);')
assert text.count('dnd_draw_backend_flush(r->data,count,0);return 0;')==2
text=text.replace('dnd_draw_backend_flush(r->data,count,0);return 0;','dnd_draw_backend_flush(r->data,count,0);TOWN_COUNT(TOWN_TEXTURE_UPDATES);return 0;')
replace('dnd_draw_backend_flush(r->data,r->bytes,2);return 0;', 'dnd_draw_backend_flush(r->data,r->bytes,2);TOWN_COUNT(TOWN_TEXTURE_UPDATES);return 0;')
replace('mesh_color(r);dnd_draw_backend_flush(r->data,r->bytes,0);dnd_draw_backend_mesh_changed();return 0;', 'mesh_color(r);dnd_draw_backend_flush(r->data,r->bytes,0);dnd_draw_backend_mesh_changed();TOWN_COUNT(TOWN_MESH_UPDATES);return 0;')
replace('#include "dnd_mesh_streams.inc"','#include "native-terrain-mesh.inc"\n#include "native-terrain-archive.inc"\n#include "native-ground-ring.inc"\n#include "dnd_mesh_streams.inc"')
# A failed Mesh token otherwise collapses invalid data, frame misuse and MEM1
# exhaustion into one managed message. Keep each pinned guard and its result;
# only the failing branches emit evidence (including the allocator's reason).
replace('static DndDrawVertex staging[768];','static DndDrawVertex staging[768];\n#include "native-mesh-diagnostics.inc"')
replace('static int create(int kind,int bytes,int alignment) {',
        'static int create(int kind,int bytes,int alignment) {\n    town_mesh_malloc_failed=0;')
# Preserve the SDK's shared allocator, including private copies of font
# textures. Classify failures only for the create path that knows the kind.
assert text.count('if(bytes<=0 || bytes>BUDGET-total_bytes || alignment<32 || alignment>4096 || (alignment&(alignment-1)))return false;')==1
assert text.count('if(!base)return false;')==1
replace('if(!r||!allocate_data(r,bytes,alignment))return 0;',
'''if(!r)return town_mesh_resource_failure(kind,dnd_raw_depth()?"raw-scope":"resource-slots",bytes);
    if(!allocate_data(r,bytes,alignment)){
        if(bytes<=0)return town_mesh_resource_failure(kind,"allocation-size",bytes);
        if(bytes>BUDGET-total_bytes)return town_mesh_resource_failure(kind,"draw-budget",bytes);
        if(alignment<32 || alignment>4096 || (alignment&(alignment-1)))return town_mesh_resource_failure(kind,"alignment",bytes);
        town_mesh_malloc_failed=kind==MESH;
        return town_mesh_resource_failure(kind,"malloc",bytes);
    }''')
replace('int dnd_mesh_create_range(DndArray *a,int n,DndArray *indices,int m,int format,int dynamic) {',
        'int dnd_mesh_create_range(DndArray *a,int n,DndArray *indices,int m,int format,int dynamic) {\n    town_mesh_malloc_failed=0;')
replace('if(dnd_device_active() || !a || n<1 || n>65535 || !array_range(a,0,n) || m<0 || (!indices && m) || !vertex_size(format)) return 0;',
'''if(dnd_device_active())return town_mesh_failure("active-frame",n,m,format,-1);
    if(!a || n<1 || n>65535 || !array_range(a,0,n))return town_mesh_failure("vertex-range",n,m,format,-1);
    if(m<0 || (!indices && m))return town_mesh_failure("index-range-envelope",n,m,format,-1);
    if(!vertex_size(format))return town_mesh_failure("vertex-format",n,m,format,-1);''')
replace('if((m?m:n)%3 || m>3*65535 || (indices && (!array_range(indices,0,m)||indices->element_size!=2))) return 0;',
'''if((m?m:n)%3 || m>3*65535)return town_mesh_failure("triangle-count",n,m,format,-1);
    if(indices && (!array_range(indices,0,m)||indices->element_size!=2))return town_mesh_failure("index-layout",n,m,format,-1);''')
replace('int token=create(MESH,n*(int)sizeof(DndDrawVertex)+m*2,32);Resource *r=find(token,MESH);if(!r)return 0;',
'''int token=create(MESH,n*(int)sizeof(DndDrawVertex)+m*2,32);Resource *r=find(token,MESH);
    if(!r)return town_mesh_failure("mesh-resource",n,m,format,n*(int)sizeof(DndDrawVertex)+m*2);''')
replace('if(!vertices(a,0,n,format,(DndDrawVertex*)r->data)){release(r);return 0;}',
'''if(!vertices(a,0,n,format,(DndDrawVertex*)r->data)){
        release(r);return town_mesh_failure(a->element_size!=(uint32_t)vertex_size(format)?"vertex-layout":"non-finite-vertex",n,m,format,n*(int)sizeof(DndDrawVertex)+m*2);
    }''')
replace('if(m){memcpy(index,indices->data,(size_t)m*2);for(int i=0;i<m;i++)if(index[i]>=n){release(r);return 0;}}',
'''if(m){memcpy(index,indices->data,(size_t)m*2);for(int i=0;i<m;i++)if(index[i]>=n){
        release(r);return town_mesh_failure("index-out-of-range",n,m,format,n*(int)sizeof(DndDrawVertex)+m*2);
    }}''')
# Route only explicitly initialized ground rings through the compact index path.
replace('DndDrawMaterial material={color,flags,cutoff,effect,secondary?&extra:NULL};',
        'DndDrawMaterial material={color,flags,cutoff,effect,secondary?&extra:NULL};\n    if(r->dynamic==2)return ground_ring_submit(r,tex,tx,&material,transform);')
resource.write_text(text)

# Native indexed/direct shadow hooks originally sampled the first triangle
# within each draw. Ring compaction must not change that legacy page anchor.
for target,old,replacement in (
    ('source/graphics_gx.c','town_shadow_ground(v,NULL,count,texture,material,world,&state.bindings);',
     'const DndDrawVertex *ring_anchor=animaltown_ground_ring_anchor();town_shadow_ground(ring_anchor?ring_anchor:v,NULL,ring_anchor?3:count,texture,material,world,&state.bindings);'),
    ('include/dnd_indexed_mesh.inc','town_shadow_ground(vertices,indices,count,texture,material,world,&state.bindings);',
     'const DndDrawVertex *ring_anchor=animaltown_ground_ring_anchor();town_shadow_ground(ring_anchor?ring_anchor:vertices,ring_anchor?NULL:indices,ring_anchor?3:count,texture,material,world,&state.bindings);')):
    file=root/target;body=file.read_text()
    assert body.count(old)==1, 'Pinned ground ring shadow hook changed: '+target
    body=body.replace(old,replacement)
    # The GX source declares the type after its headers, before both hooks.
    if target=='source/graphics_gx.c':
        marker='void dnd_draw_backend_vertices(const DndDrawVertex *v,int count,int primitive,const DndDrawTexture *texture,const DndDrawMaterial *material,const float *world) {'
        assert body.count(marker)==1, 'Pinned ground ring anchor declaration changed'
        body=body.replace(marker,'extern const DndDrawVertex *animaltown_ground_ring_anchor(void);\n'+marker)
    file.write_text(body)

generated=root/'source/generated_program.c'
if generated.exists():
    text=generated.read_text()
    bodies={
        'Reset':(1,'animaltown_frame_reset((int){0},dnd_value_heap);return 0;'),
        'Snapshot':(1,'animaltown_frame_snapshot((DndArray*){0},dnd_value_heap);return 0;'),
        'Service':(0,'animaltown_frame_service();return 0;'),
        'Memory':(1,'animaltown_frame_memory((DndArray*){0},dnd_value_heap);return 0;'),
        'TakeMeshAllocationFailure':(0,'dnd_async_require_application_thread();return animaltown_take_mesh_allocation_failure();'),
        'Dump':(6,'animaltown_frame_dump((DndArray*){0},(int){1},(int){2},(DndArray*){3},(uint32_t){4},(uint32_t){5});return 0;'),
        'DumpMetrics':(6,'animaltown_frame_dump_metrics((DndArray*){0},(DndArray*){1},(DndArray*){2},(int){3},(int){4},(uint32_t){5});return 0;'),
        'Create':(4,'return dnd_mesh_create_range((DndArray*){0},(int){1},(DndArray*){2},(int){3},2,0);'),
        'Recycle':(5,'return animaltown_mesh_recycle((int){0},(DndArray*){1},(int){2},(DndArray*){3},(int){4});')}
    if 'dnd_value_AnimalTown_GameCube_NativeFrame_OnlineProbe_' in text:
        bodies['OnlineProbe']=(1,'animaltown_online_probe((int){0});return 0;')
    if 'dnd_value_AnimalTown_GameCube_NativeFrame_QualificationMemory_' in text:
        bodies['QualificationMemory']=(1,'dnd_async_require_application_thread();return animaltown_frame_qualification_memory((DndArray*){0},dnd_value_heap);')
    qualification_bodies={
        'StaticBuildings':(1,'dnd_async_require_application_thread();animaltown_static_buildings_enabled((int){0});return 0;'),
        'LargestOrdinary':(0,'dnd_async_require_application_thread();return dnd_device_active()?-1:animaltown_managed_largest_ordinary(dnd_value_heap);'),
        'Retraces':(0,'return animaltown_frame_retraces();'),
        'Presentations':(0,'return animaltown_frame_presentations();'),
        'AllocationWindow':(1,'dnd_async_require_application_thread();animaltown_frame_allocation_window((int){0});return 0;'),
        'AllocationCount':(0,'dnd_async_require_application_thread();return animaltown_frame_allocation_count();'),
        'AllocationValid':(0,'dnd_async_require_application_thread();return animaltown_frame_allocation_valid();'),
        'CaptureStart':(4,'animaltown_frame_capture_start((uint32_t){0},(uint32_t){1},(uint32_t){2},(uint32_t){3});return 0;'),
        'QualificationEvent':(6,'animaltown_frame_qualification_event((uint32_t){0},(uint32_t){1},(uint32_t){2},(uint32_t){3},(uint32_t){4},(uint32_t){5});return 0;'),
        'NetworkWindow':(1,'dnd_async_require_application_thread();animaltown_network_profile_window((int){0});return 0;'),
        'NetworkSnapshot':(1,'dnd_async_require_application_thread();return animaltown_network_profile_snapshot((DndArray*){0});'),
        'NetworkMaximum':(0,'dnd_async_require_application_thread();return animaltown_network_profile_longest();'),
        'NetworkTimingValid':(0,'dnd_async_require_application_thread();return animaltown_network_profile_timing_valid();'),
        'DumpQualificationPacket':(1,'animaltown_frame_dump_qualification_packet((DndArray*){0});return 0;')}
    for method,body in qualification_bodies.items():
        if 'dnd_value_AnimalTown_GameCube_NativeFrame_'+method+'_' in text:bodies[method]=body
    for method,(count,body) in bodies.items():
        pattern=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeFrame_'+method+r'_[a-z0-9]+)\(([^)]*)\) \{.*?\n\}'
        matches=list(re.finditer(pattern,text,re.S));assert len(matches)==1, 'NativeFrame bridge changed: '+method
        m=matches[0];args=re.findall(r'intptr_t (\w+)',m[2]);assert len(args)==count
        text=text[:m.start()]+'intptr_t '+m[1]+'('+m[2]+') { '+body.format(*args)+' }'+text[m.end():]
    text='''#include "dnd_draw.h"
#include "dnd_async.h"
#include "native-network-profile.h"
extern void animaltown_frame_reset(int,DndManagedHeap*);
extern void animaltown_frame_snapshot(DndArray*,DndManagedHeap*);
extern void animaltown_frame_service(void);
extern void animaltown_online_probe(int);
extern void animaltown_frame_memory(DndArray*,DndManagedHeap*);
extern int animaltown_frame_qualification_memory(DndArray*,DndManagedHeap*);
#if defined(ANIMALTOWN_STATIC_RETAIN_CANDIDATE) && ANIMALTOWN_STATIC_RETAIN_CANDIDATE
extern void animaltown_static_buildings_enabled(int);
#else
static inline void animaltown_static_buildings_enabled(int enabled){(void)enabled;}
#endif
extern int animaltown_managed_largest_ordinary(DndManagedHeap*);
extern uint32_t animaltown_frame_retraces(void);
extern uint32_t animaltown_frame_presentations(void);
extern void animaltown_frame_allocation_window(int);
extern uint32_t animaltown_frame_allocation_count(void);
extern int animaltown_frame_allocation_valid(void);
extern void animaltown_frame_capture_start(uint32_t,uint32_t,uint32_t,uint32_t);
extern void animaltown_frame_qualification_event(uint32_t,uint32_t,uint32_t,uint32_t,uint32_t,uint32_t);
extern void animaltown_frame_dump_qualification_packet(DndArray*);
extern int animaltown_take_mesh_allocation_failure(void);
extern void animaltown_frame_dump(DndArray*,int,int,DndArray*,uint32_t,uint32_t);
extern void animaltown_frame_dump_metrics(DndArray*,DndArray*,DndArray*,int,int,uint32_t);
extern int animaltown_mesh_recycle(int,DndArray*,int,DndArray*,int);
'''+text
    generated.write_text(text)
    model_getter=re.search(r'intptr_t dnd_value_DolphinDotNet_GameCube_Dolphin_Graphics_Model_get_NativeBytes_[a-z0-9]+\(intptr_t a0\) \{.*?\n\}',text,re.S)
    assert model_getter and '+sizeof(DndObject)+0+0)' in model_getter[0], 'Pinned Model.Token layout changed'
    bridge=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeBuildings_Retain_[a-z0-9]+)\(intptr_t a0\) \{.*?\n\}'
    assert len(re.findall(bridge,text,re.S))==1, 'Pinned building retention bridge changed'
    text=re.sub(bridge,r'intptr_t \1(intptr_t a0) { int32_t token=0;if(!a0)return -1;memcpy(&token,(uint8_t*)a0+sizeof(DndObject),4);return animaltown_building_retain(token); }',text,flags=re.S)
    text='extern int animaltown_building_retain(int);\n'+text
    bridge=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeModels_Retain_[a-z0-9]+)\(intptr_t a0\) \{.*?\n\}'
    # ARAM paging keeps full packages and trims this unused permanent-retention
    # facade. Preserve strict validation when the facade is actually emitted.
    if 'dnd_value_AnimalTown_GameCube_NativeModels_Retain_' in text:
        assert len(re.findall(bridge,text,re.S))==1, 'Pinned resident model retention bridge changed'
        text=re.sub(bridge,r'intptr_t \1(intptr_t a0) { int32_t token=0;if(!a0)return -1;memcpy(&token,(uint8_t*)a0+sizeof(DndObject),4);return animaltown_model_retain(token); }',text,flags=re.S)
        text='extern int animaltown_model_retain(int);\n'+text
    generated.write_text(text)
    # Mesh.Token is an internal SDK field. Pin its actual generated getter
    # layout before exposing only the token to the game's archive bridge.
    getter=re.search(r'intptr_t dnd_value_DolphinDotNet_GameCube_Dolphin_Graphics_Mesh_get_NativeBytes_[a-z0-9]+\(intptr_t a0\) \{.*?\n\}',text,re.S)
    assert getter and '+sizeof(DndObject)+0+0)' in getter[0], 'Pinned Mesh.Token layout changed'
    for method,count,native in (('Update',4,'animaltown_ground_ring_update'),('Select',2,'animaltown_ground_ring_select')):
        pattern=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeGroundRing_'+method+r'_[a-z0-9]+)\(([^)]*)\) \{.*?\n\}'
        matches=list(re.finditer(pattern,text,re.S));assert len(matches)==1, 'NativeGroundRing bridge changed: '+method
        m=matches[0];args=re.findall(r'intptr_t (\w+)',m[2]);assert len(args)==count
        token='int32_t token=0;if(!'+args[0]+')return -1;memcpy(&token,(uint8_t*)'+args[0]+'+sizeof(DndObject),4);'
        rest=['(DndArray*)'+args[1],'(int)'+args[2],'(int)'+args[3]] if count==4 else ['(int)'+args[1]]
        body=token+'return '+native+'(token,'+','.join(rest)+');'
        text=text[:m.start()]+'intptr_t '+m[1]+'('+m[2]+') { '+body+' }'+text[m.end():]
    text='extern int animaltown_ground_ring_update(int,DndArray*,int,int);\nextern int animaltown_ground_ring_select(int,int);\n'+text
    # Ordinary travel, cold restores and post-save recovery all use BindStep
    # and explicit Suspend/Resume. Retire the unreachable managed Bind/Cache
    # facades instead of weakening signature checks for active native bridges.
    for retired in ('Bind','Cache'):
        assert 'dnd_value_AnimalTown_GameCube_NativeTerrain_'+retired+'_' not in text, 'Retired synchronous terrain facade emitted: '+retired
    archive={
        'Reset':(1,'return animaltown_terrain_reset((int){0});'),
        'Regions':(1,'return animaltown_terrain_regions((int){0});'),
        'BeginRegion':(1,'return animaltown_terrain_begin_region((int){0});'),
        'CancelRegion':(0,'return animaltown_terrain_cancel_region();'),
        'DropRegion':(1,'return animaltown_terrain_drop_region((int){0});'),
        'AppendIndexed':(6,'return animaltown_terrain_append_region((int){0},(int){1},(DndArray*){2},(int){3},(DndArray*){4},(int){5},2);'),
        'AppendColor':(4,'return animaltown_terrain_append_region((int){0},(int){1},(DndArray*){2},(int){3},NULL,0,1);'),
        'Append':(4,'int32_t token=0;if(!{2})return -1;memcpy(&token,(uint8_t*){2}+sizeof(DndObject),4);return animaltown_terrain_append((int){0},(int){1},token,(int){3});'),
        'Complete':(1,'return animaltown_terrain_complete((int){0});'),
        'Info':(2,'return animaltown_terrain_info((int){0},(int){1});'),
        'Kind':(1,'return animaltown_terrain_kind((int){0});'),
        'View':(0,'return animaltown_terrain_view();'),
        'BindStep':(2,'return animaltown_terrain_bind_step((int){0},(int){1});'),
        'CancelBind':(0,'return animaltown_terrain_cancel_bind();'),
        'Suspend':(0,'return animaltown_terrain_suspend();'),
        'Trim':(0,'return animaltown_terrain_trim();'),
        'Grow':(0,'return animaltown_terrain_grow();'),
        'Resume':(0,'return animaltown_terrain_resume();'),
        'Unbind':(1,'return animaltown_terrain_unbind((int){0});'),
        'Stat':(1,'return animaltown_terrain_stat((int){0});')}
    for method,(count,body) in archive.items():
        pattern=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeTerrain_'+method+r'_[a-z0-9]+)\(([^)]*)\) \{.*?\n\}'
        matches=list(re.finditer(pattern,text,re.S));assert len(matches)==1, 'NativeTerrain bridge changed: '+method
        m=matches[0];args=re.findall(r'intptr_t (\w+)',m[2]);assert len(args)==count
        text=text[:m.start()]+'intptr_t '+m[1]+'('+m[2]+') { '+body.format(*args)+' }'+text[m.end():]
    text='''extern int animaltown_terrain_reset(int);
extern int animaltown_terrain_append(int,int,int,int);
extern int animaltown_terrain_regions(int);
extern int animaltown_terrain_begin_region(int);
extern int animaltown_terrain_cancel_region(void);
extern int animaltown_terrain_drop_region(int);
extern int animaltown_terrain_append_region(int,int,DndArray*,int,DndArray*,int,int);
extern int animaltown_terrain_complete(int);
extern int animaltown_terrain_info(int,int);
extern int animaltown_terrain_kind(int);
extern int animaltown_terrain_view(void);
extern int animaltown_terrain_bind_step(int,int);
extern int animaltown_terrain_cancel_bind(void);
extern int animaltown_terrain_suspend(void);
extern int animaltown_terrain_resume(void);
extern int animaltown_terrain_trim(void);
extern int animaltown_terrain_grow(void);
extern int animaltown_terrain_unbind(int);
extern int animaltown_terrain_stat(int);
'''+text
    generated.write_text(text)
    # Persistence runs during blocking save/load screens. Keep these AOT
    # functions compact and out of gameplay's O3 inlining budget: their text
    # shares the same 24 MiB MEM1 as card buffers and the full GX cache.
    persistence=r'(?m)^(intptr_t dnd_value_AnimalTown_Domain_AnimalTown_(?:SaveCodec|SplitSaveCodec|ProfileCodec|SaveRepository|IncrementalSaveCodec)_[^;\n]*\) \{)'
    text,compact_count=re.subn(persistence,r'__attribute__((noinline,optimize("Os"))) \1',text)
    # Mail/transactions/dialogue run on explicit interactions or RTC events.
    # Their generated value-copy code is large at O3. Keep the fixed-step
    # availability clock, identity/RNG helpers and physical world loop optimized.
    jobs=r'(?m)^(intptr_t dnd_value_AnimalTown_Domain_AnimalTown_Jobs_(?!(?:NpcJobAvailability|TownJobState|JobIdentity|JobRandom)_|VillagerJobService_(?:TickWorld|RecordWorldEvidence)_)[^;\n]*\) \{)'
    text,job_count=re.subn(jobs,r'__attribute__((noinline,optimize("Os"))) \1',text)
    if 'dnd_type_AnimalTown_Jobs_OfflineJobLedger' in text:
        assert job_count>100, 'Missing compact resident-job service'
    assert compact_count>=30, 'Persistence AOT function boundaries changed'
    for codec in ('SaveCodec','SplitSaveCodec','ProfileCodec','SaveRepository','IncrementalSaveCodec'):
        assert re.search(r'__attribute__.*dnd_value_AnimalTown_Domain_AnimalTown_'+codec+r'_',text), 'Missing compact persistence codec: '+codec
    # Card, loading and explicit UI transactions share MEM1 with the winter
    # coverage map and model packages. Their O3 copies/inlining can cost more
    # RAM than the bounded job records. Keep free-play simulation/rendering,
    # shared text primitives and physical-object drawing at O3.
    console_cold=r'(?m)^(intptr_t dnd_value_AnimalTown_GameCube_(?:CardArchive|TownCardRecords|CardSaveStorage|SaveCards|ProfilePicker|ProfilePickerUi|OnboardingFlow|OnboardingUi|TownSession|OfflineTravelCards|OfflineTravelRecovery|DevConfigStorage|UserOptionsStorage|TitleScreen|TownGame_(?:InitializeJobs|JobNpcName|JobPlayerName|JobTitle|JobDescription|JobSay|ResetJobConversation|CloseJobDialogue|TryJobConversation|ShowJobOffer|JobInput|OpenJobLog|RefreshJobRows|OpenJobSelection|JobItemName|FindBoundJob|DrawJobUi|DrawMailUi|DrawTravelUi|MailUiInput|OpenMail|RefreshMail|Compose|Send|ReadJobMail|TakeMail|DiscardMail|OpenNotice|RefreshNotice|OpenTravel|RefreshTravel|ExecuteTravel|TravelInput|SaveFromMenu)_)[^;\n]*\) \{)'
    text,console_count=re.subn(console_cold,r'__attribute__((noinline,optimize("Os"))) \1',text)
    assert console_count>=60, 'Cold console transaction boundaries changed'
    # Custody transactions and text entry run on explicit interactions. Koban's
    # footprint queries also run through Town.At during movement and AI: leave
    # those tiny helpers eligible for normal gameplay optimization/inlining.
    custody=r'(?m)^(intptr_t dnd_value_AnimalTown_Domain_AnimalTown_(?:(?:TownItemActions|TownItemActor|TownLostAndFound|TownRecoveryRecord)_|KobanSite_(?!(?:Contains|get_X|get_Z|get_Enabled)_))[^;\n]*\) \{)'
    text,custody_count=re.subn(custody,r'__attribute__((noinline,optimize("Os"))) \1',text)
    koban_queries=r'dnd_value_AnimalTown_Domain_AnimalTown_KobanSite_(?:Contains|get_X|get_Z|get_Enabled)_[^;\n]*\) \{'
    assert not re.search(r'(?m)^__attribute__[^\n]*? intptr_t '+koban_queries,text), 'Live Koban query received cold attributes'
    koban_query_count=len(re.findall(r'(?m)^intptr_t '+koban_queries,text))
    if 'dnd_type_AnimalTown_TownLostAndFound' in text:
        assert custody_count+koban_query_count>=30, 'Custody function boundaries changed'
    entry=r'(?m)^(intptr_t dnd_value_AnimalTown_GameCube_TownGame_(?:KeyboardInput|DrawTextEntry)_[^;\n]*\) \{)'
    text,entry_count=re.subn(entry,r'__attribute__((noinline,optimize("Os"))) \1',text)
    print('Custody/text entry: '+str(custody_count+entry_count)+' interaction functions compiled for size')
    # Compact routing/tessellation and explicit path-profile captures. TownPaths
    # also contains live tile/coverage queries used by traffic, AI and rendering;
    # those helpers retain gameplay optimization alongside residency/drawing.
    paths=r'(?m)^(intptr_t dnd_value_(?:AnimalTown_Domain_AnimalTown_(?:TownPaths_(?!(?:At|Surface|Painted|Any)_)|(?:TownPathPlanner|PathShape)_)|AnimalTown_GameCube_(?:TerrainSection__?AppendPath_|PathProfile_))[^;\n]*\) \{)'
    text,path_count=re.subn(paths,r'__attribute__((noinline,optimize("Os"))) \1',text)
    path_queries=r'dnd_value_AnimalTown_Domain_AnimalTown_TownPaths_(?:At|Surface|Painted|Any)_[^;\n]*\) \{'
    assert not re.search(r'(?m)^__attribute__[^\n]*? intptr_t '+path_queries,text), 'Live path query received cold attributes'
    path_query_count=len(re.findall(r'(?m)^intptr_t '+path_queries,text))
    # The script also patches older fixture programs without the path feature.
    if 'dnd_type_AnimalTown_TownPaths' in text:
        assert path_count+path_query_count>=12, 'Path AOT boundaries changed'
        print('Paths: '+str(path_count)+' cold AOT functions compiled for size; live queries/residency/drawing retain O3')
    # The pinned backend suppresses unused-variable diagnostics with
    # (void)vN immediately after a volatile zero initialization. On PowerPC
    # that discarded expression emits a real stack load for every temporary.
    # Suppress the warning at the declaration instead. Keep the volatile
    # store, exception-frame lifetime, GC roots and every subsequent use.
    temporaries=r'(?m)^  volatile intptr_t (v[0-9]+) = 0; \(void\)\1;$'
    text,discarded=re.subn(temporaries,r'  volatile intptr_t \1 __attribute__((unused)) = 0;',text)
    print('Removed '+str(discarded)+' discarded AOT temporary loads')
    generated.write_text(text)
    print('Persistence: '+str(compact_count)+' cold AOT functions compiled for size; gameplay optimization retained')
    print('Resident jobs: '+str(job_count)+' event/transaction functions compiled for size; physical world and availability retain O3')
    print('Console transactions: '+str(console_count)+' card/loading/UI functions compiled for size; free-play simulation and rendering retain O3')

