"""Patch generated native copies only; reject a changed pinned runtime."""
from pathlib import Path
import re
import shutil
import sys
from sdk_model_policy import keep_original_model_package
from sdk_save_staging import bind_save_staging

root=Path(sys.argv[1])
header=root/'include/dnd_managed.h'
text=header.read_text()
assert text.count('    void *free_list;')==1, 'Pinned heap layout changed'
header.write_text(text.replace('    void *free_list;', '    void *free_list;    void *allocation_tail;'))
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
source.write_text(text[:start]+'#include "native-managed-allocator.inc"\n\n'+collector)

here=Path(__file__).resolve().parent
for name in ('native-managed-allocator.inc','native-terrain-mesh.inc','native-ground-ring.inc','native-terrain-archive.inc','native-terrain-regions.inc'):
    shutil.copyfile(here/name,root/'include'/name)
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
    graphics_source.write_text(graphics)
# Retain exact resident geometry/skin/animation while dropping source textures.
# All streaming/copy operations must reject the opt-in compact representation.
model_source=root/'source/model.c'
model=keep_original_model_package(model_source.read_text())
anchor='/* Texture payloads are immutable and shared across independently loaded models.'
assert model.count(anchor)==1, 'Pinned model retention anchor changed'
model=model.replace(anchor,'#include "native-building-retained.inc"\n'+anchor)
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
    fixture=root/'source/generated_program.c'
    fixture.write_text(bind_save_staging(fixture.read_text()))
    sys.exit(0)

resource=root/'source/draw_resources.c'
text=resource.read_text()
def replace(old,new):
    global text
    assert text.count(old)==1, 'Pinned resource hook changed: '+old[:60]
    text=text.replace(old,new)
replace('int holds,geometry,extra_bytes;','int holds,geometry,extra_bytes,terrain_parent,terrain_entry;')
replace('static void release(Resource *r) {','static void terrain_detach(Resource *r);\nstatic void release(Resource *r) {\n    if(r->terrain_entry)terrain_detach(r);')
replace('int parent=r->geometry;','int parent=r->geometry,terrain_parent=r->terrain_parent;')
replace('if(base&&--base->holds==0&&base->pending)release(base);','if(base&&--base->holds==0&&base->pending)release(base);\n    if(terrain_parent)(void)dnd_buffer_unhold(terrain_parent);')
replace('#include "dnd_mesh_streams.inc"','#include "native-terrain-mesh.inc"\n#include "native-terrain-archive.inc"\n#include "native-ground-ring.inc"\n#include "dnd_mesh_streams.inc"')
# Keep the distinction between an allocator miss and a bad mesh. Only the
# former permits the caller to reclaim and retry with a smaller batch.
replace('static DndDrawVertex staging[768];','''static DndDrawVertex staging[768];
static int town_mesh_malloc_failed;
int animaltown_take_mesh_allocation_failure(void){
    int failed=town_mesh_malloc_failed;town_mesh_malloc_failed=0;return failed;
}''')
replace('static int create(int kind,int bytes,int alignment) {',
        'static int create(int kind,int bytes,int alignment) {\n    town_mesh_malloc_failed=0;')
assert text.count('if(bytes<=0 || bytes>BUDGET-total_bytes || alignment<32 || alignment>4096 || (alignment&(alignment-1)))return false;')==1
assert text.count('if(!base)return false;')==1
replace('if(!r||!allocate_data(r,bytes,alignment))return 0;',
'''if(!r)return 0;
    if(!allocate_data(r,bytes,alignment)){
        town_mesh_malloc_failed=kind==MESH&&bytes>0&&bytes<=BUDGET-total_bytes&&
            alignment>=32&&alignment<=4096&&!(alignment&(alignment-1));
        return 0;
    }''')
replace('int dnd_mesh_create_range(DndArray *a,int n,DndArray *indices,int m,int format,int dynamic) {',
        'int dnd_mesh_create_range(DndArray *a,int n,DndArray *indices,int m,int format,int dynamic) {\n    town_mesh_malloc_failed=0;')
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
    text=bind_save_staging(generated.read_text())
    bodies={
        'Service':(0,'dnd_async_service();return 0;'),
        'TakeMeshAllocationFailure':(0,'dnd_async_require_application_thread();return animaltown_take_mesh_allocation_failure();'),
        'Create':(4,'return dnd_mesh_create_range((DndArray*){0},(int){1},(DndArray*){2},(int){3},2,0);'),
        'Recycle':(5,'return animaltown_mesh_recycle((int){0},(DndArray*){1},(int){2},(DndArray*){3},(int){4});'),
        'StaticBuildings':(1,'dnd_async_require_application_thread();animaltown_static_buildings_enabled((int){0});return 0;'),
        'LargestOrdinary':(0,'dnd_async_require_application_thread();return dnd_device_active()?-1:animaltown_managed_largest_ordinary(dnd_value_heap);')}
    if 'dnd_value_AnimalTown_GameCube_NativeFrame_LargestOrdinary_' not in text:
        del bodies['LargestOrdinary']
    for method,(count,body) in bodies.items():
        pattern=r'intptr_t (dnd_value_AnimalTown_GameCube_NativeFrame_'+method+r'_[a-z0-9]+)\(([^)]*)\) \{.*?\n\}'
        matches=list(re.finditer(pattern,text,re.S));assert len(matches)==1, 'NativeFrame bridge changed: '+method
        m=matches[0];args=re.findall(r'intptr_t (\w+)',m[2]);assert len(args)==count
        text=text[:m.start()]+'intptr_t '+m[1]+'('+m[2]+') { '+body.format(*args)+' }'+text[m.end():]
    text='''#include "dnd_draw.h"
#include "dnd_async.h"
#if defined(ANIMALTOWN_STATIC_RETAIN_CANDIDATE) && ANIMALTOWN_STATIC_RETAIN_CANDIDATE
extern void animaltown_static_buildings_enabled(int);
#else
static inline void animaltown_static_buildings_enabled(int enabled){(void)enabled;}
#endif
extern int animaltown_managed_largest_ordinary(DndManagedHeap*);
extern int animaltown_take_mesh_allocation_failure(void);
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
        'get_CacheCapacityBytes':(0,'return animaltown_terrain_cache_capacity_bytes();'),
        'get_RegionWorkspaceBytes':(0,'return animaltown_terrain_region_workspace_bytes();')}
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
extern int animaltown_terrain_cache_capacity_bytes(void);
extern int animaltown_terrain_region_workspace_bytes(void);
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
    # Compact routing and tessellation. TownPaths
    # also contains live tile/coverage queries used by traffic, AI and rendering;
    # those helpers retain gameplay optimization alongside residency/drawing.
    paths=r'(?m)^(intptr_t dnd_value_(?:AnimalTown_Domain_AnimalTown_(?:TownPaths_(?!(?:At|Surface|Painted|Any)_)|(?:TownPathPlanner|PathShape)_)|AnimalTown_GameCube_TerrainSection__?AppendPath_)[^;\n]*\) \{)'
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

