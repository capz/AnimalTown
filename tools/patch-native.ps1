param([string]$Root,[string]$NativeDirectory='out/native',[switch]$SkipTests,[switch]$MemoryDiagnostics=$true,[switch]$StaticRetainCandidate=$true)
$ErrorActionPreference='Stop'
$nativeRoot=[IO.Path]::GetFullPath((Join-Path $Root $NativeDirectory))
if(!$nativeRoot.StartsWith([IO.Path]::GetFullPath($Root).TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar,[StringComparison]::Ordinal)){throw 'Native bundle must stay inside the workspace'}
# The game uses cooked models. Only the UV diagnostic needs the standalone
# topology helper from the SDK's source import module. The generated Makefile
# excludes unselected SDK filenames, so stage it as a game translation unit.
$uvSource=Join-Path $Root 'out/sdk-native/source/model_uv_topology.c'
Copy-Item -LiteralPath $uvSource -Destination (Join-Path $nativeRoot 'source/animaltown_uv_topology.c') -Force
# Keep the loader and UV diagnostics small in permanent MEM1. Pose evaluation
# and GX submission keep the normal speed optimizations.
foreach($unit in @('model.c','animaltown_uv_topology.c')){
    $path=Join-Path $nativeRoot "source/$unit"
    $cold="#if defined(__GNUC__) && (defined(__PPC__) || defined(__powerpc__))`n#pragma GCC optimize (`"Os`")`n#endif`n"
    [IO.File]::WriteAllText($path,$cold+[IO.File]::ReadAllText($path))
}
$generatedPath=Join-Path $nativeRoot 'source/generated_program.c'
# Forward sparse acceptance markers before the SDK's overlay truncates them.
& python3 (Join-Path $Root 'tools/patch-residency-trace.py') $nativeRoot
if($LASTEXITCODE){throw 'Pinned residency trace bridge patch failed'}
if($IsLinux -and !$SkipTests){
    $keyboardFixture=Join-Path $Root 'tools/AnimalTown.KeyboardChecks'
    $check=Join-Path $Root 'out/native-keyboard-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror "-I$keyboardFixture" (Join-Path $keyboardFixture 'native.c') -o $check
    if($LASTEXITCODE){throw 'Native keyboard fixture compilation failed'}
    & $check
    if($LASTEXITCODE){throw 'Native keyboard report queue checks failed'}
    foreach($target in @('host','gekko')){
        $check=Join-Path $Root "out/native-residency-trace-$target-check"
        [string[]]$traceFlags=@()
        if($target -eq 'gekko'){$traceFlags=@('-DGEKKO',"-I$(Join-Path $Root 'tests/residency-trace-sdk')")}
        & cc -std=c11 -O2 -Wall -Wextra -Werror -ffunction-sections -fdata-sections @traceFlags "-I$(Join-Path $nativeRoot 'include')" "-I$(Join-Path $nativeRoot 'source')" (Join-Path $Root 'tests/native-residency-trace.c') '-Wl,--gc-sections' -lm -o $check
        if($LASTEXITCODE){throw "Native residency trace $target compilation failed"}
        & $check
        if($LASTEXITCODE){throw "Native residency trace $target fixture failed"}
    }
}
# Keep the existing DNDREC01 format while allowing a bounded large mail archive.
$cardBlocks=Join-Path $nativeRoot 'include/dnd_card_blocks.inc'
$cardSource=[IO.File]::ReadAllText($cardBlocks)
if(([regex]::Matches($cardSource,'page>256|count>256')).Count -ne 2){throw 'Pinned card-container bounds changed'}
$cardSource=$cardSource.Replace('page>256','page>2048').Replace('count>256','count>2048')
[IO.File]::WriteAllText($cardBlocks,$cardSource)
if($IsLinux -and !$SkipTests){
    $check=Join-Path $Root 'out/native-job-card-growth-check'
    & cc -std=c11 -Wall -Wextra -Werror "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tests/native-job-card-growth.c') -o $check
    if($LASTEXITCODE){throw 'Extended card block bounds compilation failed'}
    & $check
    if($LASTEXITCODE){throw 'Extended card block bounds fixture failed'}
}
$generated=[IO.File]::ReadAllText($generatedPath)
$keyboardPattern='intptr_t (dnd_value_AnimalTown_GameCube_PhysicalKeyboard_Read_[a-z0-9]+)\(intptr_t (\w+)\) \{.*?\r?\n\}'
if([regex]::Matches($generated,$keyboardPattern,'Singleline').Count -ne 1){throw 'Pinned AOT keyboard bridge signature changed'}
$generated=[regex]::Replace($generated,$keyboardPattern,'intptr_t $1(intptr_t $2) { return animaltown_keyboard((int)$2); }','Singleline')
$generated="extern int animaltown_keyboard(int);`n"+$generated
[IO.File]::AppendAllText((Join-Path $nativeRoot 'source/input_gamecube.c'),"`n"+[IO.File]::ReadAllText((Join-Path $Root 'tools/native-keyboard.inc')))
$blockBridge='intptr_t (dnd_value_AnimalTown_GameCube_CardBlockBridge_Io_[a-z0-9]+)\(intptr_t (\w+), intptr_t (\w+), intptr_t (\w+), intptr_t (\w+), intptr_t (\w+), intptr_t (\w+)\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$blockBridge,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Card container bridge signature changed'}
$generated=[regex]::Replace($generated,$blockBridge,'intptr_t $1(intptr_t $2,intptr_t $3,intptr_t $4,intptr_t $5,intptr_t $6,intptr_t $7) { return dnd_card_blocks_io((int)$2,(DndString*)$3,(int)$4,(int)$5,(int)$6,(DndArray*)$7); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$generated="#include `"dnd_storage.h`"`nextern int dnd_card_blocks_io(int,DndString*,int,int,int,DndArray*);`n"+$generated
# The SDK normally restricts serial reads to the application executor. The
# worker validates the mounted session and uses a native-only IO window below.
$readSerialPattern='intptr_t dnd_value_DolphinDotNet_Core_Dolphin_Storage_MemoryCard_ReadSerialData_[a-z0-9]+\(intptr_t \w+, intptr_t \w+\) \{.*?\r?\n\}'
$readSerialMethod=[regex]::Matches($generated,$readSerialPattern,[Text.RegularExpressions.RegexOptions]::Singleline)
if($readSerialMethod.Count -ne 1 -or $readSerialMethod[0].Value -notmatch 'dnd_card_read_serials\('){throw 'Pinned SDK memory card serial reader changed'}
$serialGuard='(\b\w+ = )dnd_value_DolphinDotNet_Core_Dolphin_Threading_Tasks_Scheduler_get_IsApplicationThread_[a-z0-9]+\(\);'
if(([regex]::Matches($readSerialMethod[0].Value,$serialGuard)).Count -ne 1){throw 'Pinned SDK card serial executor guard changed'}
$generated=$generated.Replace($readSerialMethod[0].Value,[regex]::Replace($readSerialMethod[0].Value,$serialGuard,'${1}1;'))
# A direct float-to-byte expression currently retains a floating SSA type in
# the pinned compiler. On a byte[] that silently stores the low IEEE bits,
# producing an invisible shadow mask. The byte-returning Opacity boundary must
# keep BOTH atlas writes integer; check the real bundled native output.
foreach($mask in @('GroundShadow_Atlas','VillagerShadowPatch_Texture')){
    $atlasPattern='intptr_t dnd_value_AnimalTown_Domain_AnimalTown_'+$mask+'_[a-z0-9]+\(void\) \{.*?\r?\n\}'
    $atlasMatches=[regex]::Matches($generated,$atlasPattern,[Text.RegularExpressions.RegexOptions]::Singleline)
    if($atlasMatches.Count -ne 1 -or $atlasMatches[0].Value -match 'dnd_array_store_r[48]_fast' -or
       ([regex]::Matches($atlasMatches[0].Value,'dnd_array_store_u1_fast')).Count -ne 2){
        throw "Native shadow mask $mask requires two integer byte stores; preserve the Opacity byte-return boundary"
    }
}
# Cliff chunks contain only byte/boolean array writes. Keep them integer too.
$cliffPattern='intptr_t dnd_value_AnimalTown_Domain_AnimalTown_CliffShadowMap_Advance_[a-z0-9]+\(intptr_t \w+\) \{.*?\r?\n\}'
$cliffStores=[regex]::Matches($generated,$cliffPattern,[Text.RegularExpressions.RegexOptions]::Singleline)
if($cliffStores.Count -ne 1 -or $cliffStores[0].Value -match 'dnd_array_store_r[48]_fast' -or
   ([regex]::Matches($cliffStores[0].Value,'dnd_array_store_u1_fast')).Count -ne 2){
    throw 'Cliff shadow tiles require two integer byte stores'
}
$pattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeCalendar_Read_[a-z0-9]+)\(void\) \{.*?\r?\n\}'
$matchesFound=[regex]::Matches($generated,$pattern,[Text.RegularExpressions.RegexOptions]::Singleline)
if ($matchesFound.Count -ne 1) { throw 'Pinned AOT RTC bridge signature changed' }
$generated=[regex]::Replace($generated,$pattern,'intptr_t $1(void) { return (intptr_t)animaltown_calendar(); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$clockPattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeCalendar_ReadClock_[a-z0-9]+)\(void\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$clockPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Native UI clock bridge signature changed'}
$generated=[regex]::Replace($generated,$clockPattern,'intptr_t $1(void) { return (intptr_t)animaltown_clock(); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$generated="extern int animaltown_clock(void);`n"+$generated
$secondPattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeCalendar_ReadSecond_[a-z0-9]+)\(void\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$secondPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Native dated-second clock bridge signature changed'}
$generated=[regex]::Replace($generated,$secondPattern,'intptr_t $1(void) { return (intptr_t)animaltown_clock_second(); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$generated="extern int animaltown_clock_second(void);`n"+$generated
$errorPattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeCalendar_CardError_[a-z0-9]+)\(void\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$errorPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Pinned AOT card diagnostic signature changed'}
$generated=[regex]::Replace($generated,$errorPattern,'intptr_t $1(void) { return (intptr_t)animaltown_card_debug; }',[Text.RegularExpressions.RegexOptions]::Singleline)
foreach($diagnostic in @(@('CardMountError','animaltown_card_mount_error'),@('CardRecoveryError','animaltown_card_recovery_error'))){
    $diagnosticPattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeCalendar_'+$diagnostic[0]+'_[a-z0-9]+)\(void\) \{.*?\r?\n\}'
    if(([regex]::Matches($generated,$diagnosticPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Pinned AOT card mount diagnostic signature changed'}
    $generated=[regex]::Replace($generated,$diagnosticPattern,('intptr_t $1(void) { return (intptr_t)'+$diagnostic[1]+'; }'),[Text.RegularExpressions.RegexOptions]::Singleline)
    $generated='extern int '+$diagnostic[1]+";`n"+$generated
}
$generated="extern int animaltown_calendar(void);`nextern int animaltown_card_debug;`n"+$generated
[IO.File]::WriteAllText($generatedPath,$generated)
$uvPattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeRenderProbe_Uv_[a-z0-9]+)\(intptr_t (\w+)\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$uvPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Native UV diagnostic bridge signature changed'}
$generated=[regex]::Replace($generated,$uvPattern,'intptr_t $1(intptr_t $2) { return animaltown_uv_mode((int)$2); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$generated="extern int animaltown_uv_mode(int);`n"+$generated
[IO.File]::WriteAllText($generatedPath,$generated)
# Pinned, game-owned coverage union bridge. All buffers use SDK resource
# accounting; shader hooks shade existing ground geometry exactly once.
$shadowArgs=@{Init=3;Cloud=1;CloudMask=1;Snow=15;SnowView=9;Lights=3;Points=2;Objects=1;Environment=2;Shutdown=0;Terrain=3;Begin=3;Mesh=5;Active=3;Prepare=1;Scope=1;Stats=1}
foreach($method in $shadowArgs.Keys){
    $n=$shadowArgs[$method];$argsPattern=if($n){((1..$n|ForEach-Object {'intptr_t (\w+)'}) -join ', ')}else{'void'}
    $p='intptr_t (dnd_value_AnimalTown_GameCube_NativeShadows_'+$method+'_[a-z0-9]+)\('+$argsPattern+'\) \{.*?\r?\n\}'
    if(([regex]::Matches($generated,$p,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw "Pinned shadow union bridge changed: $method"}
    $m=$method.ToLowerInvariant()
    $generated=[regex]::Replace($generated,$p,[Text.RegularExpressions.MatchEvaluator]{param($hit)
        $a=@();for($i=0;$i -lt $n;$i++){$cast=if(($method -in @('Init','Cloud','CloudMask')) -or ($method -eq 'Snow' -and $i -lt 5) -or ($method -in @('Terrain','Lights','Points') -and $i -eq 0) -or ($method -eq 'Mesh' -and $i -ge 3) -or ($method -eq 'Active' -and $i -eq 2)){'(DndArray*)'}else{'(int)'};$a+=$cast+$hit.Groups[$i+2].Value}
        'intptr_t '+$hit.Groups[1].Value+'('+$(if($n){((0..($n-1)|ForEach-Object {'intptr_t '+$hit.Groups[$_+2].Value}) -join ', ')}else{'void'})+') { return animaltown_shadows_'+$m+'('+($a -join ',')+'); }'
    },[Text.RegularExpressions.RegexOptions]::Singleline)
}
$generated=@'
#include "dnd_managed.h"
extern int animaltown_shadows_init(DndArray*,DndArray*,DndArray*);
extern int animaltown_shadows_cloud(DndArray*);
extern int animaltown_shadows_cloudmask(DndArray*);
extern int animaltown_shadows_snow(DndArray*,DndArray*,DndArray*,DndArray*,DndArray*,int,int,int,int,int,int,int,int,int,int);
extern int animaltown_shadows_snowview(int,int,int,int,int,int,int,int,int);
extern int animaltown_shadows_lights(DndArray*,int,int);
extern int animaltown_shadows_points(DndArray*,int);
extern int animaltown_shadows_objects(int);
extern int animaltown_shadows_environment(int,int);
extern int animaltown_shadows_shutdown(void);
extern int animaltown_shadows_terrain(DndArray*,int,int);
extern int animaltown_shadows_begin(int,int,int);
extern int animaltown_shadows_mesh(int,int,int,DndArray*,DndArray*);
extern int animaltown_shadows_active(int,int,DndArray*);
extern int animaltown_shadows_prepare(int);
extern int animaltown_shadows_scope(int);
extern int animaltown_shadows_stats(int);
'@+"`n"+$generated
[IO.File]::WriteAllText($generatedPath,$generated)
$pathPattern='intptr_t (dnd_value_AnimalTown_GameCube_NativePaths_Prepare_[a-z0-9]+)\(intptr_t ([a-zA-Z0-9_]+), intptr_t ([a-zA-Z0-9_]+), intptr_t ([a-zA-Z0-9_]+), intptr_t ([a-zA-Z0-9_]+), intptr_t ([a-zA-Z0-9_]+)\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$pathPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Native path mask bridge signature changed'}
$generated=[regex]::Replace($generated,$pathPattern,'intptr_t $1(intptr_t $2, intptr_t $3, intptr_t $4, intptr_t $5, intptr_t $6) { return animaltown_paths_prepare((DndArray*)$2,(DndArray*)$3,(int)$4,(int)$5,(int)$6); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$generated="#include `"dnd_managed.h`"`nextern int animaltown_paths_prepare(DndArray*,DndArray*,int,int,int);`n"+$generated
[IO.File]::WriteAllText($generatedPath,$generated)
Copy-Item (Join-Path $Root 'tools/native-path-mask.c') (Join-Path $nativeRoot 'source/animaltown_path_mask.c') -Force
Copy-Item (Join-Path $Root 'tools/native-path-mask.h') (Join-Path $nativeRoot 'include/animaltown_path_mask.h') -Force
Copy-Item (Join-Path $Root 'tools/native-shadow-union.c') (Join-Path $nativeRoot 'source/animaltown_shadow_union.c') -Force
Copy-Item (Join-Path $Root 'tools/native-shadow-union.h') (Join-Path $nativeRoot 'include/animaltown_shadow_union.h') -Force
Copy-Item (Join-Path $Root 'tools/native-shadow-union-gx.inc') (Join-Path $nativeRoot 'source/animaltown_shadow_union_gx.inc') -Force
Copy-Item (Join-Path $Root 'tools/native-shadow-snow-rim.h') (Join-Path $nativeRoot 'include/native-shadow-snow-rim.h') -Force
Copy-Item (Join-Path $Root 'tools/native-world-diagnostics.inc') (Join-Path $nativeRoot 'source/animaltown_world_diagnostics.inc') -Force
foreach($method in @('View','PrepareEdges','EdgePass')){
    $count=if($method -eq 'View'){4}else{1}
    $argsPattern=((1..$count|ForEach-Object {'intptr_t (\w+)'}) -join ', ')
    $pattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeWorldDiagnostics_'+$method+'_[a-z0-9]+)\('+$argsPattern+'\) \{.*?\r?\n\}'
    if(([regex]::Matches($generated,$pattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw "Native world diagnostic bridge changed: $method"}
    $native='animaltown_diagnostics_'+$method.ToLowerInvariant()
    $types=((1..$count|ForEach-Object {'int'}) -join ',')
    $generated=[regex]::Replace($generated,$pattern,[Text.RegularExpressions.MatchEvaluator]{param($hit)
        $args=2..($count+1)|ForEach-Object {$hit.Groups[$_].Value}
        'intptr_t '+$hit.Groups[1].Value+'('+((@($args)|ForEach-Object {'intptr_t '+$_}) -join ',')+') { return '+$native+'('+((@($args)|ForEach-Object {'(int)'+$_}) -join ',')+'); }'
    },[Text.RegularExpressions.RegexOptions]::Singleline)
    $generated="extern int $native($types);`n"+$generated
}
[IO.File]::WriteAllText($generatedPath,$generated)
$gxPath=Join-Path $nativeRoot 'source/graphics_gx.c';$gx=[IO.File]::ReadAllText($gxPath)
$gxSignature='void dnd_draw_backend_vertices(const DndDrawVertex *v,int count,int primitive,const DndDrawTexture *texture,const DndDrawMaterial *material,const float *world) {'
if(([regex]::Matches($gx,[regex]::Escape($gxSignature))).Count -ne 1){throw 'Pinned shadow ground scope changed'}
$gx=$gx.Replace($gxSignature,"#include `"animaltown_shadow_union_gx.inc`"`nextern void animaltown_shadows_model_reset(void);`n#include `"animaltown_world_diagnostics.inc`"`n"+$gxSignature)
$gxHook='    if(!draw_state(texture,material,world,&state))return;'
if(([regex]::Matches($gx,[regex]::Escape($gxHook))).Count -ne 1){throw 'Pinned direct ground shadow hook changed'}
$gx=$gx.Replace($gxHook,$gxHook+"`n    town_shadow_ground(v,NULL,count,texture,material,world,&state.bindings);`n    if(town_debug_collecting&&primitive==GX_TRIANGLES&&!(material->flags&27))animaltown_diagnostics_capture(v,sizeof(*v),NULL,0,count,&state.modelview[0][0],town_debug_mirrored(world),1);")
$directEnd="    GX_End();`n}`n#include `"dnd_indexed_mesh.inc`""
if(([regex]::Matches($gx,[regex]::Escape($directEnd))).Count -ne 1){throw 'Pinned direct diagnostic geometry hook changed'}
$gx=$gx.Replace($directEnd,"    GX_End();`n    if(primitive==GX_TRIANGLES)town_debug_overlay(v,NULL,count,state.modelview);`n}`n#include `"dnd_indexed_mesh.inc`"")
[IO.File]::WriteAllText($gxPath,$gx)
$meshPath=Join-Path $nativeRoot 'include/dnd_indexed_mesh.inc';$mesh=[IO.File]::ReadAllText($meshPath)
$meshHook='    if(!draw_state(texture,material,world,&state))return true;'
if(([regex]::Matches($mesh,[regex]::Escape($meshHook))).Count -ne 1){throw 'Pinned indexed ground shadow hook changed'}
$mesh=$mesh.Replace($meshHook,$meshHook+"`n    town_shadow_ground(vertices,indices,count,texture,material,world,&state.bindings);`n    if(town_debug_collecting&&!(material->flags&27))animaltown_diagnostics_capture(vertices,sizeof(*vertices),indices,indices?2:0,count,&state.modelview[0][0],town_debug_mirrored(world),0);")
$indexedEnd='    /* Preserve material state across indexed draws.'
if(([regex]::Matches($mesh,[regex]::Escape($indexedEnd))).Count -ne 1){throw 'Pinned indexed diagnostic geometry hook changed'}
$mesh=$mesh.Replace($indexedEnd,"    town_debug_overlay(vertices,indices,count,state.modelview);`n"+$indexedEnd)
[IO.File]::WriteAllText($meshPath,$mesh)
$modelGraphicsPath=Join-Path $nativeRoot 'source/model_graphics.c'
$modelGraphics=[IO.File]::ReadAllText($modelGraphicsPath)
$modelEdgeHook='    GX_SetCullMode(mat->two          ? GX_CULL_NONE'
if(([regex]::Matches($modelGraphics,[regex]::Escape($modelEdgeHook))).Count -ne 1){throw 'Pinned obstructed model edge hook changed'}
$modelGraphics=$modelGraphics.Replace($modelEdgeHook,"    if(!translucent)animaltown_diagnostics_capture(mesh->skin>=0?(const void*)in->vertices[mi]:(const void*)mesh->data,mesh->skin>=0?24:mesh->stride,mesh->index,mesh->small_indices?2:4,mesh->indices,&matrix[0][0],determinant<0,0);`n"+$modelEdgeHook)
$modelGraphics="extern void animaltown_diagnostics_capture(const void*,unsigned,const void*,unsigned,unsigned,const float*,int,int);`n"+$modelGraphics
$modelGraphics=$modelGraphics.Replace('int dnd_model_state_cache(int enabled){',"#include `"animaltown_shadow_union_gx.inc`"`nvoid animaltown_shadows_model_reset(void){batch_model=NULL;batch_material=NULL;model_batch_vertex_ready=false;}`nint dnd_model_state_cache(int enabled){")
$shadowModelHook='    if(!reuse)dnd_draw_backend_tev(selected, mat->texture >= 0);'
if(([regex]::Matches($modelGraphics,[regex]::Escape($shadowModelHook))).Count -ne 1){throw 'Pinned interior shadow hook changed'}
$modelGraphics=$modelGraphics.Replace($shadowModelHook,$shadowModelHook+"`n    if(animaltown_shadows_mode()==2)town_shadow_apply(object[12]+2*object[0]+2*object[8],object[14]+2*object[2]+2*object[10],object,selected,&bindings);")
# Environment and local diffuse lighting follow the authored material directly.
# No view-angle rim lookup, extra texgen or additive rim TEV stage is installed.
$environmentHook=$shadowModelHook
$modelGraphics=$modelGraphics.Replace($environmentHook,$environmentHook+"`n    town_points_prepare(object,frame_view);`n    if(animaltown_shadows_mode()!=2){int next=town_environment_apply(selected,selected?selected->count:1);town_point_tev(mat->texture>=0,next);}")
# Local diffuse light uses channel 1 and the existing texture, preserving the
# indexed model path and channel 0's ordinary ambient/headlight behavior.
$modelGraphics=$modelGraphics.Replace('#include "dnd_indexed_model.inc"',"#include `"animaltown_point_lights_gx.inc`"`n#include `"dnd_indexed_model.inc`"")
$pointHooks=@{
    '    if(custom_scene){'='    if(custom_scene||town_points_active()){'
    '      dnd_draw_backend_scene(!(mat->mode&2),frame_view);'='      if(custom_scene)dnd_draw_backend_scene(!(mat->mode&2),frame_view);'
    'if(!(mat->mode&2)){Mtx n;'='if(town_points_active()||!(mat->mode&2)){Mtx n;'
    '    for (unsigned first = 0; first < mesh->indices;)'=@'
    town_point_channels(GX_SRC_VTX,(GXColor){255,255,255,255});
    if(town_points_active()){GX_SetVtxDesc(GX_VA_CLR1,GX_DIRECT);GX_SetVtxAttrFmt(GX_VTXFMT0,GX_VA_CLR1,GX_CLR_RGBA,GX_RGBA8,0);}
    for (unsigned first = 0; first < mesh->indices;)
'@
    '        if(authored||(custom_scene&&!(mat->mode&2)))GX_Normal3f32(v[3],v[4],v[5]);'=@'
        if(town_points_active()){
          float n[3];for(int r=0;r<3;r++)n[r]=normal[r*4]*v[3]+normal[r*4+1]*v[4]+normal[r*4+2]*v[5];
          float length=sqrtf(n[0]*n[0]+n[1]*n[1]+n[2]*n[2]);float scale=length>0?1/length:0;
          GX_Normal3f32(v[3]*scale,v[4]*scale,v[5]*scale);
        }else if(authored||(custom_scene&&!(mat->mode&2)))GX_Normal3f32(v[3],v[4],v[5]);
'@
    '        GX_Color4u8(color[0], color[1], color[2], color[3]);'=@'
        GX_Color4u8(color[0], color[1], color[2], color[3]);
        if(town_points_active()){
          u8 reflectance[4];for(int c=0;c<4;c++)reflectance[c]=(u8)(fminf(1,fmaxf(0,dnd_mesh_color(mesh,src,c)*mat->color[c]))*255);
          GX_Color4u8(reflectance[0],reflectance[1],reflectance[2],reflectance[3]);
        }
'@
}
foreach($hook in $pointHooks.Keys){
    if(([regex]::Matches($modelGraphics,[regex]::Escape($hook))).Count -ne 1){throw "Pinned model point lighting hook changed: $hook"}
    $modelGraphics=$modelGraphics.Replace($hook,$pointHooks[$hook])
}
Copy-Item (Join-Path $Root 'tools/native-point-lights-gx.inc') (Join-Path $nativeRoot 'source/animaltown_point_lights_gx.inc') -Force
Copy-Item (Join-Path $Root 'tools/native-point-lights.h') (Join-Path $nativeRoot 'source/native-point-lights.h') -Force
$indexedPath=Join-Path $nativeRoot 'include/dnd_indexed_model.inc'
$indexed=[IO.File]::ReadAllText($indexedPath)
$pointIndexedHooks=@{
    # Projected floor shadows consume positions in metres before modelview.
    '  if (lit && mm)'='  if (packed && animaltown_shadows_mode()==2) return false;'+[Environment]::NewLine+'  if (lit && mm)'
    # Channel 1 needs a second reflectance stream for nonuniform point lighting.
    '  if (colors) {'='  if (colors && town_points_active()) return false;'+[Environment]::NewLine+'  if (colors) {'
    '  bool lit=!(material->mode&2);'='  bool material_lit=!(material->mode&2),lit=material_lit||town_points_active();'
    'GX_SetChanCtrl(GX_COLOR0,lit?GX_ENABLE:GX_DISABLE'='GX_SetChanCtrl(GX_COLOR0,material_lit?GX_ENABLE:GX_DISABLE'
    'lit?GX_LIGHT0:GX_LIGHTNULL,lit?GX_DF_CLAMP:GX_DF_NONE'='material_lit?GX_LIGHT0:GX_LIGHTNULL,material_lit?GX_DF_CLAMP:GX_DF_NONE'
    '  GX_ClearVtxDesc();if(!model_batch_active'="  town_point_channels(GX_SRC_REG,tint);`n  GX_ClearVtxDesc();if(!model_batch_active"
}
foreach($hook in $pointIndexedHooks.Keys){
    if(([regex]::Matches($indexed,[regex]::Escape($hook))).Count -ne 1){throw "Pinned indexed point lighting hook changed: $hook"}
    $indexed=$indexed.Replace($hook,$pointIndexedHooks[$hook])
}
[IO.File]::WriteAllText($indexedPath,$indexed)
$drawSignature='static int draw_model_selected(DndInstance *in,const float world[16],const DndDrawEffect *effect,int filter,int only) {'
if(([regex]::Matches($modelGraphics,[regex]::Escape($drawSignature))).Count -ne 1){throw 'Pinned model UV diagnostic hook changed'}
$modelGraphics=$modelGraphics.Replace($drawSignature,$drawSignature.Replace('draw_model_selected(','draw_model_selected_base('))
$modelGraphics+="`n#include `"animaltown_uv_debug.inc`"`n"
[IO.File]::WriteAllText($modelGraphicsPath,$modelGraphics)
Copy-Item -LiteralPath (Join-Path $Root 'tools/native-uv-debug.inc') -Destination (Join-Path $nativeRoot 'source/animaltown_uv_debug.inc') -Force
$entryPath=Join-Path $nativeRoot 'source/main.c'
$entrySource=[IO.File]::ReadAllText($entryPath)
# Reserve the full heap at startup, after the IPL has transferred control.
# A six-MiB static BSS reservation would overlap the disc apploader as the
# executable grows. Allocate before platform setup to keep it contiguous.
$heapArray='static uint8_t managed_heap_memory[DND_MANAGED_HEAP_BYTES];'
$heapInit='dnd_managed_heap_init(&heap,managed_heap_memory,sizeof(managed_heap_memory));'
foreach($signature in @('dnd_platform_init();',$heapArray,$heapInit)){
    if(([regex]::Matches($entrySource,[regex]::Escape($signature))).Count -ne 1){throw "Pinned native entry signature changed: $signature"}
}
$startup=@'
uint8_t *managed_heap_memory = calloc(1, DND_MANAGED_HEAP_BYTES);
    dnd_platform_init();
    if (!managed_heap_memory) {
        dnd_console_set_visible(1);
        dnd_console_write_line("Insufficient memory for AnimalTown.");
        return 1;
    }
    dnd_console_set_visible(0);
'@
$entrySource=$entrySource.Replace($heapArray,'').Replace('dnd_platform_init();',$startup)
$entrySource=$entrySource.Replace($heapInit,'dnd_managed_heap_init(&heap,managed_heap_memory,DND_MANAGED_HEAP_BYTES);')
$makePath=Join-Path $nativeRoot 'Makefile'
$makeSource=[IO.File]::ReadAllText($makePath)
$heapSetting='DND_MANAGED_HEAP_BYTES ?= 262144'
if(([regex]::Matches($makeSource,[regex]::Escape($heapSetting))).Count -ne 1){throw 'Pinned SDK managed heap setting changed'}
# Maximum text mail plus two-card transfer readback is qualified at 6 MiB.
$heapFlags='DND_MANAGED_HEAP_BYTES ?= 6291456'
if($MemoryDiagnostics){$heapFlags+="`nCFLAGS += -DANIMALTOWN_MEMORY_DIAGNOSTICS=1"}
if($StaticRetainCandidate){$heapFlags+="`nCFLAGS += -DANIMALTOWN_STATIC_RETAIN_CANDIDATE=1"}
$makeSource=$makeSource.Replace($heapSetting,$heapFlags)
# Generated managed exceptions and GC use explicit runtime frames, not the C
# unwinder. Suppress C unwind tables when compiling and discard the remaining
# tables from prebuilt archives at link time. Keep ordinary debug info.
foreach($flags in @('CFLAGS += -O3 -flto -fno-strict-aliasing','LDFLAGS += -flto')){
    if(([regex]::Matches($makeSource,[regex]::Escape($flags))).Count -ne 1){throw 'Pinned SDK native optimization flags changed'}
    $makeSource=$makeSource.Replace($flags,$flags+' -fno-asynchronous-unwind-tables -fno-unwind-tables')
}
$linkFlags='LDFLAGS := -g $(MACHDEP) -Wl,-Map,$(notdir $@).map'
if(([regex]::Matches($makeSource,[regex]::Escape($linkFlags))).Count -ne 1){throw 'Pinned SDK link flags changed'}
$linkTarget='$(OUTPUT).elf: $(OFILES) .dnd-native-flags'
if(([regex]::Matches($makeSource,[regex]::Escape($linkTarget))).Count -ne 1){throw 'Pinned SDK link target changed'}
$unwindScript='$(VPATH)/animaltown-unwind.ld'
# Give GCC's LTO output independent sections so unused SDK code and data
# (including unreferenced numeric tables) do not occupy permanent MEM1.
$makeSource=$makeSource.Replace($linkFlags,$linkFlags+' -ffunction-sections -fdata-sections -Wl,--gc-sections -T "'+$unwindScript+'" -T "$(DEVKITPPC)/powerpc-eabi/lib/ogc.ld" -Wl,--no-eh-frame-hdr')
$makeSource=$makeSource.Replace($linkTarget,$linkTarget+' '+$unwindScript)
Copy-Item -LiteralPath (Join-Path $Root 'tools/native-unwind.ld') -Destination (Join-Path $nativeRoot 'source/animaltown-unwind.ld') -Force
$loaderCheck='python3 boot/gamecube/pack.py apploader.elf apploader.img --dol "$(OUTPUT).dol"'
if(([regex]::Matches($makeSource,[regex]::Escape($loaderCheck))).Count -ne 1){throw 'Pinned SDK apploader verification changed'}
$makeSource=$makeSource.Replace($loaderCheck,'powerpc-eabi-size "$(OUTPUT).elf"'+"`n`t"+$loaderCheck)
[IO.File]::WriteAllText($makePath,$makeSource)
[IO.File]::WriteAllText($entryPath,$entrySource)
# Keep the generated managed code below the disc apploader. GCC retains this size optimization through LTO. Native GX,
# audio, TLS and terrain kernels retain their existing optimization.
$generated=[IO.File]::ReadAllText($generatedPath)
$generated="#if defined(__GNUC__) && (defined(__PPC__) || defined(__powerpc__))`n#pragma GCC optimize (`"Os`")`n#endif`n"+$generated
[IO.File]::WriteAllText($generatedPath,$generated)
# Keep the SDK's 16 MiB byte budget; the wider terrain prefetch pool needs more
# small mesh handles. The ten-bit token index supports at most 1023 slots.
$resourcePath=Join-Path $nativeRoot 'source/draw_resources.c'
$resourceSource=[IO.File]::ReadAllText($resourcePath)
if(([regex]::Matches($resourceSource,'#define SLOTS 512')).Count -ne 1){throw 'Pinned native resource table changed'}
$resourceSource=$resourceSource.Replace('#define SLOTS 512',"#include `"native-resource-limits.h`"`n#define SLOTS ANIMALTOWN_DRAW_RESOURCE_SLOTS")
[IO.File]::WriteAllText($resourcePath,$resourceSource)
Copy-Item -LiteralPath (Join-Path $Root 'tools/native-resource-limits.h') -Destination (Join-Path $nativeRoot 'include/native-resource-limits.h') -Force
Copy-Item -LiteralPath (Join-Path $Root 'tools/native-frame-counters.h') -Destination (Join-Path $nativeRoot 'include/native-frame-counters.h') -Force
if($IsLinux -and !$SkipTests){
    $resourceCheck=Join-Path $Root 'out/native-resource-slots-check'
    & cc -std=c11 -Wall -Wextra -Werror -ffunction-sections -fdata-sections "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tests/native-resource-slots.c') $resourcePath '-Wl,--gc-sections' -lm -o $resourceCheck
    if($LASTEXITCODE){throw 'Native resource-slot fixture compilation failed'}
    & $resourceCheck
    if($LASTEXITCODE){throw 'Native resource-slot fixture failed'}
}
Copy-Item -LiteralPath (Join-Path $Root 'tools/native-calendar.c') -Destination (Join-Path $nativeRoot 'source/animaltown_calendar.c') -Force
Copy-Item -LiteralPath (Join-Path $Root 'tools/native-texture-pages.c') -Destination (Join-Path $nativeRoot 'source/animaltown_texture_pages.c') -Force
$pagePattern='intptr_t (dnd_value_AnimalTown_GameCube_AnimalTown_GameCube_NativeTexturePages_PlatformPage_[a-z0-9]+)\(intptr_t (\w+), intptr_t (\w+), intptr_t (\w+)\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$pagePattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Native platform font page bridge signature changed'}
$generated=[regex]::Replace($generated,$pagePattern,'intptr_t $1(intptr_t $2, intptr_t $3, intptr_t $4) { return animaltown_platform_page((int)$2,(DndArray*)$3,(DndArray*)$4); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$collectPattern='intptr_t (dnd_value_AnimalTown_GameCube_AnimalTown_GameCube_NativeTexturePages_Collect_[a-z0-9]+)\(void\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$collectPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Native texture collection bridge signature changed'}
$generated=[regex]::Replace($generated,$collectPattern,'intptr_t $1(void) { dnd_gc_collect(dnd_value_heap,NULL); return 0; }',[Text.RegularExpressions.RegexOptions]::Singleline)
$probePattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeRenderProbe_Indexed_[a-z0-9]+)\(intptr_t (\w+)\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$probePattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Native model comparison bridge signature changed'}
$generated=[regex]::Replace($generated,$probePattern,'intptr_t $1(intptr_t $2) { return dnd_model_indexed_path((int)$2); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$batchPattern='intptr_t (dnd_value_AnimalTown_GameCube_NativeRenderProbe_Batch_[a-z0-9]+)\(intptr_t (\w+)\) \{.*?\r?\n\}'
if(([regex]::Matches($generated,$batchPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Native batch comparison bridge signature changed'}
$generated=[regex]::Replace($generated,$batchPattern,'intptr_t $1(intptr_t $2) { return dnd_model_state_cache((int)$2); }',[Text.RegularExpressions.RegexOptions]::Singleline)
$generated="#include `"dnd_model.h`"`n"+$generated
$generated="#include `"dnd_managed.h`"`nextern int animaltown_platform_page(int,DndArray*,DndArray*);`n"+$generated
[IO.File]::WriteAllText($generatedPath,$generated)
# A new libogc directory entry has 0xff artwork fields. Clear those before
# committing the transaction journal's ready flag; CARD_SetStatus validates
# artwork formats even though this temporary journal has no artwork.
$cardPath=Join-Path $nativeRoot 'source/storage_gamecube.c'
$cardSource=[IO.File]::ReadAllText($cardPath)
$mountPattern='bool dnd_gc_card_mount\(int device, const char \*game, const char \*company\) \{.*?\r?\n\}'
if(([regex]::Matches($cardSource,$mountPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Pinned SDK card mount changed'}
$replacementMount=[IO.File]::ReadAllText((Join-Path $Root 'tools/native-card-mount.c.inc'))
$cardSource=[regex]::Replace($cardSource,$mountPattern,[Text.RegularExpressions.MatchEvaluator]{param($match) $replacementMount},[Text.RegularExpressions.RegexOptions]::Singleline)
$readPattern='int dnd_gc_card_read\(int device, const char \*name, void \*data, int capacity\) \{.*?\r?\n\}'
if(([regex]::Matches($cardSource,$readPattern,[Text.RegularExpressions.RegexOptions]::Singleline)).Count -ne 1){throw 'Pinned SDK card reader changed'}
$replacementReader=[IO.File]::ReadAllText((Join-Path $Root 'tools/native-card-read.c.inc'))
$cardSource=[regex]::Replace($cardSource,$readPattern,[Text.RegularExpressions.MatchEvaluator]{param($match) $replacementReader},[Text.RegularExpressions.RegexOptions]::Singleline)
$readyMarker='status.comment_addr = 0;'
if(([regex]::Matches($cardSource,[regex]::Escape($readyMarker))).Count -ne 1){throw 'Pinned SDK card journal marker changed'}
$cardSource=$cardSource.Replace($readyMarker,'status.comment_addr = 0; status.banner_fmt = CARD_BANNER_NONE; status.icon_fmt = CARD_ICON_NONE; status.icon_speed = 0; status.icon_addr = UINT32_MAX;')
$cardSource="extern int animaltown_card_debug;`n"+$cardSource
$cardHeader='#include <ogc/card.h>'
if(([regex]::Matches($cardSource,[regex]::Escape($cardHeader))).Count -ne 1){throw 'Pinned SDK card API include changed'}
Copy-Item -LiteralPath (Join-Path $Root 'tools/native-card-background.inc') -Destination (Join-Path $nativeRoot 'include/native-card-background.inc') -Force
$cardSource=$cardSource.Replace($cardHeader,$cardHeader+"`n"+'#include "native-card-background.inc"')
$serialSnapshot='return card_serial_snapshot(slot,workareas[slot],fields,&card_removed[slot],output);'
if(([regex]::Matches($cardSource,[regex]::Escape($serialSnapshot))).Count -ne 1){throw 'Pinned SDK card serial snapshot changed'}
$cardSource=$cardSource.Replace($serialSnapshot,'return ANIMALTOWN_CARD_IO(card_serial_snapshot(slot,workareas[slot],fields,&card_removed[slot],output));')
$stage=0
foreach($operation in @('txn_read','txn_write','txn_ready','txn_metadata')) {
    $stage++
    $operationPattern="static int $operation\([^\{]+\) \{"
    $cardSource=[regex]::Replace($cardSource,$operationPattern,"`$0 animaltown_card_debug=$stage;")
}
[IO.File]::WriteAllText($cardPath,$cardSource)
$storagePath=Join-Path $nativeRoot 'source/storage.c'
$storageSource="extern int animaltown_card_debug;`n"+[IO.File]::ReadAllText($storagePath)
if(([regex]::Matches($storageSource,'bool dnd_card_mount\(')).Count -ne 1){throw 'Pinned card container native hook changed'}
$cardBarrier=@'
#ifdef DND_GAMECUBE_STORAGE
extern void animaltown_card_wait_io(void);
#else
static void animaltown_card_wait_io(void) {}
#endif
'@
$storageSource=$cardBarrier+"`n"+$storageSource
foreach($function in @('card_arguments','dnd_card_mount','dnd_card_entries','dnd_card_read_serials','dnd_storage_unmount')){
    $start='\b'+$function+'\([^{};]*\) \{'
    if($function -eq 'dnd_storage_unmount'){$start+='\s+storage_barrier\(\);'}
    if(([regex]::Matches($storageSource,$start)).Count -ne 1){throw "Pinned SDK card operation changed: $function"}
    $wait=if($function -eq 'dnd_storage_unmount'){'if(d==4||d==5)animaltown_card_wait_io();'}else{'animaltown_card_wait_io();'}
    $storageSource=[regex]::Replace($storageSource,$start,[Text.RegularExpressions.MatchEvaluator]{param($match) $match.Value+"`n  "+$wait})
}
$storageSource=$storageSource.Replace('fail(-rc, "Memory card write failed.");','{ animaltown_card_debug=animaltown_card_debug*1000-rc; fail(-rc, "Memory card write failed."); }')
# Only the APIs that issue tokens need to own the large static tables. The
# linker can then discard both arrays when those APIs are unused. If linked,
# capacity and lifetime are unchanged, with no allocation during storage I/O.
# Writers are always accessed through a live token. Directory scans also run
# before the first open, including on removal of a mounted device.
$mountPath=Join-Path $nativeRoot 'source/storage_mounts.inc'
$mountSource=[IO.File]::ReadAllText($mountPath)
$tableEdits=[ordered]@{
    'static DirectoryHandle directories[HANDLE_CAP];'='static DirectoryHandle *directories;'
    'static DndContiguousWriter contiguous_writers[DND_DEVICE_COUNT];'='static DndContiguousWriter *contiguous_writers;'
    'int device=resolve(path, canonical, native);'="static DirectoryHandle handles[HANDLE_CAP];`n  directories=handles;`n  int device=resolve(path, canonical, native);"
    'int rc=dnd_contiguous_begin(&contiguous_writers[d],root,native,'="static DndContiguousWriter writers[DND_DEVICE_COUNT];`n  contiguous_writers=writers;`n  int rc=dnd_contiguous_begin(&contiguous_writers[d],root,native,"
    'n += directories[i].token'='n += directories && directories[i].token'
    '(directories[i].token && directories[i].dir &&'='(directories && directories[i].token && directories[i].dir &&'
    'if (directories[i].token) dnd_fs_dir_close'='if (directories && directories[i].token) dnd_fs_dir_close'
    'if (token && directories[i].token == token)'='if (directories && token && directories[i].token == token)'
    'if(token&&directories[i].token==token'='if(directories&&token&&directories[i].token==token'
}
foreach($edit in $tableEdits.GetEnumerator()){
    if([regex]::Matches($storageSource,[regex]::Escape($edit.Key)).Count -ne 1){throw "Pinned storage table use changed: $($edit.Key)"}
    $storageSource=$storageSource.Replace($edit.Key,$edit.Value)
}
$removedDirectory='if(directories[i].token&&directories[i].device==d&&directories[i].dir)'
if([regex]::Matches($mountSource,[regex]::Escape($removedDirectory)).Count -ne 1){throw 'Pinned directory removal hook changed'}
$mountSource=$mountSource.Replace($removedDirectory,'if(directories&&directories[i].token&&directories[i].device==d&&directories[i].dir)')
[IO.File]::WriteAllText($mountPath,$mountSource)
[IO.File]::WriteAllText($storagePath,$storageSource)
if($IsLinux -and !$SkipTests){
    $cardBackgroundCheck=Join-Path $Root 'out/native-card-background-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tools/test-native-card-background.c') -o $cardBackgroundCheck
    if($LASTEXITCODE){throw 'Background memory-card fixture compilation failed'}
    & $cardBackgroundCheck
    if($LASTEXITCODE){throw 'Background memory-card fixture failed'}
    & python3 (Join-Path $Root 'tests/profile-capture-size.py') --source-root $Root --native-root $nativeRoot --output "$nativeRoot-capture-size-proof"
    if($LASTEXITCODE){throw 'Capture PPC layout/constructor storage proof failed'}
}
& python3 (Join-Path $Root 'tools/patch-managed-allocator.py') $nativeRoot
if($LASTEXITCODE){throw 'Pinned allocation/frame profiling patch failed'}
& python3 (Join-Path $Root 'tools/patch-native-model-io.py') $nativeRoot
if($LASTEXITCODE){throw 'Pinned owned DNMD I/O patch failed'}
if($IsLinux -and !$SkipTests){
    & bash (Join-Path $Root 'tools/test-mem1.sh') --staged $nativeRoot
    if($LASTEXITCODE){throw 'MEM1 allocator, owner or frame bridge checks failed'}
    $modelIoCheck=Join-Path $Root 'out/native-model-io-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror -pthread "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tests/native-model-io.c') -o $modelIoCheck
    if($LASTEXITCODE){throw 'DNMD I/O concurrency fixture compilation failed'}
    & $modelIoCheck
    if($LASTEXITCODE){throw 'DNMD I/O concurrency fixture failed'}
    & python3 (Join-Path $Root 'tests/managed-compile-policy.py')
    if($LASTEXITCODE){throw 'Managed live-query compile policy fixture failed'}
    $ringCheck=Join-Path $Root 'out/native-ground-ring-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tools/test-native-ground-ring.c') -o $ringCheck
    if($LASTEXITCODE){throw 'Native ground ring fixture compilation failed'}
    & $ringCheck
    if($LASTEXITCODE){throw 'Native ground ring fixture failed'}
    foreach($fixture in @('managed-allocator','mesh-allocation','terrain-recycle','terrain-archive','terrain-reset','profile')){
        $check=Join-Path $Root "out/native-$fixture-check"
        [string[]]$extra=@()
        if($fixture -eq 'managed-allocator'){$extra=@((Join-Path $nativeRoot 'source/managed_runtime.c'))}
        if($fixture -eq 'terrain-archive'){$extra=@((Join-Path $nativeRoot 'source/aram.c'))}
        if($fixture -eq 'profile'){$extra=@((Join-Path $nativeRoot 'source/animaltown_frame_counters.c'))}
        & cc -std=c11 -O2 -Wall -Wextra -Werror -ffunction-sections -fdata-sections "-I$(Join-Path $nativeRoot 'include')" "-I$(Join-Path $nativeRoot 'source')" (Join-Path $Root "tests/native-$fixture.c") @extra '-Wl,--gc-sections' -lm -o $check
        if($LASTEXITCODE){throw "Native $fixture compilation failed"}
        if($fixture -eq 'profile'){
            $profileDump=Join-Path $Root 'out/native-profile.log'
            & $check | Set-Content -LiteralPath $profileDump
            if($LASTEXITCODE){throw 'Native profiling fixture failed'}
            & python3 (Join-Path $Root 'tools/read-profile-dump.py') $profileDump --platform unknown | Set-Content -LiteralPath (Join-Path $Root 'out/native-profile.json')
        }else{& $check}
        if($LASTEXITCODE){throw "Native $fixture checks failed"}
    }
}

& python3 (Join-Path $Root 'tools/patch-face-culling.py') $nativeRoot
if($LASTEXITCODE){throw 'Pinned backface culling patch failed'}
if($IsLinux -and !$SkipTests){
    & cc -std=c11 -Wall -Wextra -Werror "-I$(Join-Path $Root 'tools')" (Join-Path $Root 'tests/native-face-culling.c') -o (Join-Path $Root 'out/native-face-culling-check')
    if($LASTEXITCODE){throw 'Face culling fixture compilation failed'}
    & (Join-Path $Root 'out/native-face-culling-check')
    if($LASTEXITCODE){throw 'Face culling fixture failed'}
}

# Exercise the SDK's outgoing libogc argv handoff. The game no longer reads
# incoming loader arguments to choose an update image.
if($IsLinux -and !$SkipTests){
    foreach($fixture in @('launch-arguments','launch-handoff')){
        $check=Join-Path $Root "out/native-$fixture-check"
        [string[]]$extra=@();if($fixture -eq 'launch-handoff'){$extra=@((Join-Path $nativeRoot 'source/dol.c'))}
        & cc -std=c11 -Wall -Wextra -Werror -ffunction-sections -fdata-sections "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root "tests/native-$fixture.c") @extra '-Wl,--gc-sections' -o $check
        if($LASTEXITCODE){throw "Native $fixture compilation failed"}
        & $check
        if($LASTEXITCODE){throw "Native $fixture checks failed"}
    }
}

& python3 (Join-Path $Root 'tools/patch-ui-noise.py') $nativeRoot
if($LASTEXITCODE){throw 'Pinned UI noise bridge patch failed'}
if($IsLinux -and !$SkipTests){
    $uiNoiseCheck=Join-Path $Root 'out/native-ui-noise-check'
    & cc -std=c11 -Wall -Wextra -Werror -ffunction-sections -fdata-sections "-I$(Join-Path $nativeRoot 'include')" "-I$(Join-Path $nativeRoot 'source')" (Join-Path $Root 'tests/native-ui-noise.c') '-Wl,--gc-sections' -lm -o $uiNoiseCheck
    if($LASTEXITCODE){throw 'UI grain fixture compilation failed'}
    & $uiNoiseCheck
    if($LASTEXITCODE){throw 'UI grain checks failed'}
}

if($IsLinux -and !$SkipTests){
    $uiNoiseGxCheck=Join-Path $Root 'out/native-ui-noise-gx-check'
    & cc -std=c11 -Wall -Wextra -Werror "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tests/native-ui-noise-gx.c') -lm -o $uiNoiseGxCheck
    if($LASTEXITCODE){throw 'UI grain GX fixture compilation failed'}
    & $uiNoiseGxCheck
    if($LASTEXITCODE){throw 'UI grain GX checks failed'}
}

& python3 (Join-Path $Root 'tools/patch-water-optics.py') $nativeRoot
if($LASTEXITCODE){throw 'Pinned water optics bridge patch failed'}
if($IsLinux -and !$SkipTests){
    & python3 (Join-Path $Root 'tools/check-water-optics.py') $nativeRoot
    if($LASTEXITCODE){throw 'Water optics production GX/capture fixture failed'}
}

& python3 (Join-Path $Root 'tools/patch-water-probe.py') $nativeRoot
if($LASTEXITCODE){throw 'Pinned water draw probe patch failed'}
if($IsLinux -and !$SkipTests){
    $waterProbeCheck=Join-Path $Root 'out/native-water-probe-check'
    & cc -std=c11 -Wall -Wextra -Werror "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tests/native-water-probe.c') -lm -o $waterProbeCheck
    if($LASTEXITCODE){throw 'Water probe forwarding fixture compilation failed'}
    & $waterProbeCheck
    if($LASTEXITCODE){throw 'Water probe forwarding fixture failed'}
}

# Apply after the pinned host fixtures: console allocations report failures to
# the system-pressure controller, without altering their owning resource APIs.
& python3 (Join-Path $Root 'tools/patch-memory-pressure.py') $nativeRoot
if($LASTEXITCODE){throw 'Native MEM1 sampling/instrumentation patch failed'}
& python3 (Join-Path $Root 'tools/patch-network-profile.py') $nativeRoot
if($LASTEXITCODE){throw 'Native network resource instrumentation patch failed'}
if($IsLinux -and !$SkipTests){
    $networkProfileCheck=Join-Path $Root 'out/native-network-profile-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror -DDND_TLS "-I$(Join-Path $Root 'tools')" "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tests/native-network-profile.c') -o $networkProfileCheck
    if($LASTEXITCODE){throw 'Native network resource fixture compilation failed'}
    foreach($scenario in @('normal','wrappers','overflow','unknown-free','clock','calloc-overflow')){
        & $networkProfileCheck $scenario
        if($LASTEXITCODE){throw "Native network resource $scenario fixture failed"}
    }
    & python3 (Join-Path $Root 'tests/test-network-profile-patch.py') $Root (Join-Path $Root 'out/sdk-native') (Join-Path $nativeRoot 'scripts/build_tls.py')
    if($LASTEXITCODE){throw 'Native network resource binding fixture failed'}
}
if($IsLinux){
    $overlayCheck=Join-Path $Root 'out/native-memory-overlay-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror -ffunction-sections -fdata-sections "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tools/test-memory-overlay.c') (Join-Path $nativeRoot 'source/performance.c') (Join-Path $nativeRoot 'source/managed_runtime.c') '-Wl,--gc-sections' -lm -o $overlayCheck
    if($LASTEXITCODE){throw 'Memory overlay fixture compilation failed'}
    & $overlayCheck
    if($LASTEXITCODE){throw 'Memory overlay fixture failed'}
    $memoryCheck=Join-Path $Root 'out/native-memory-pressure-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror "-I$(Join-Path $Root 'tests/memory-pressure-sdk')" "-I$(Join-Path $Root 'tools')" "-I$(Join-Path $nativeRoot 'include')" (Join-Path $Root 'tests/native-memory-pressure.c') -o $memoryCheck
    if($LASTEXITCODE){throw 'Native MEM1 fixture compilation failed'}
    & $memoryCheck
    if($LASTEXITCODE){throw 'Native MEM1 fixture failed'}
    $memoryWrappingCheck=Join-Path $Root 'out/native-memory-wrapping-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror (Join-Path $Root 'tests/native-memory-wrapping.c') -o $memoryWrappingCheck
    if($LASTEXITCODE){throw 'Native MEM1 allocation alias fixture compilation failed'}
    & $memoryWrappingCheck
    if($LASTEXITCODE){throw 'Native MEM1 allocation alias fixture failed'}
}

& python3 (Join-Path $Root 'tools/patch-model-textures.py') $nativeRoot
if($LASTEXITCODE){throw 'Villager mip streaming patch failed'}

& python3 (Join-Path $Root 'tools/patch-texture-preload.py') $nativeRoot
if($LASTEXITCODE){throw 'GX texture residency patch failed'}
if($IsLinux -and !$SkipTests){
    $tmemCheck=Join-Path $Root 'out/native-tmem-layout-check'
    & cc -std=c11 -O2 -Wall -Wextra -Werror (Join-Path $Root 'tests/native-tmem-layout.c') -o $tmemCheck
    if($LASTEXITCODE){throw 'TMEM layout fixture compilation failed'}
    & $tmemCheck
    if($LASTEXITCODE){throw 'TMEM layout fixture failed'}
}

if($IsLinux -and !$SkipTests){
    $tintCheck=Join-Path $nativeRoot 'test-villager-tints'
    & cc -std=c11 -O1 -Wall -Wextra -Werror -ffunction-sections -fdata-sections "-I$(Join-Path $nativeRoot 'include')" "-I$(Join-Path $nativeRoot 'source')" (Join-Path $Root 'tools/test-native-tints.c') '-Wl,--gc-sections' -lm -o $tintCheck
    if($LASTEXITCODE){throw 'Villager tint fixture compilation failed'}
    & $tintCheck
    if($LASTEXITCODE){throw 'Villager tint fixture failed'}
}

if($MemoryDiagnostics){
    & python3 (Join-Path $Root 'tools/patch-memory-pressure.py') $nativeRoot --diagnostics
    if($LASTEXITCODE){throw 'Native MEM1 ownership attribution patch failed'}
}
