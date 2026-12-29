param([string]$BaseRef='',[switch]$Full,[switch]$PlanOnly,[switch]$NativeInProcess,[string]$ValidationPlan='',[switch]$ConsoleCandidate)
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
if(!$ValidationPlan){
    & ./tools/select-validation.ps1 -BaseRef $BaseRef -Full:$Full -WorkingTree
    $ValidationPlan='out/validation-plan.json'
}
$plan=Get-Content -LiteralPath $ValidationPlan -Raw|ConvertFrom-Json
if($plan.schema -ne 4 -or $plan.commit -ne (& git rev-parse HEAD).Trim()){throw 'Test plan must match this source commit'}
if($PlanOnly){return}
$hasChecks=$plan.managed.Count -or $plan.rendering.Count -or $plan.resources.Count -or $plan.tooling.Count -or $plan.native.Count -or $plan.backend
if($hasChecks){
    & ./tools/restore-validation.ps1
    if($LASTEXITCODE){throw 'Pinned validation must verify before selected checks'}
}
# Managed/backend/docs checks do not need a GameCube SDK restore or native copy.
if(@($plan.native | Where-Object {$_ -in @('texture','voices','shadows','patched','content','jobs','online')}).Count){. ./tools/resolve-packages.ps1}
function Run([string]$file,[string[]]$arguments){& $file @arguments;if($LASTEXITCODE){throw "$file checks failed"}}
if('voices' -in $plan.native){
    if($IsLinux -and (Get-Command ffmpeg -ErrorAction SilentlyContinue)){
        Run python3 @('tools/AnimalTown.Music/checks/test.py')
    }else{
        Run dotnet @('build','tools/AnimalTown.Music','-c','Release')
    }
}
if($plan.rendering.Count){Run dotnet @('run','--project','tests/AnimalTown.RenderingChecks','-c','Release','--','--suites',($plan.rendering -join ','))}
if($plan.managed.Count){Run dotnet @('run','--project','tests/AnimalTown.Checks','-c','Release','--','--suites',($plan.managed -join ','))}
if('movement' -in $plan.managed){Run dotnet @('run','--project','tools/AnimalTown.MovementChecks','-c','Release')}
if('text' -in $plan.managed){Run dotnet @('run','--project','tools/AnimalTown.KeyboardChecks','-c','Release')}
if('ui' -in $plan.managed -or $plan.onlineCandidate){Run dotnet @('run','--project','tools/AnimalTown.UpdateChecks','-c','Release')}
if('release-bundle' -in $plan.native){& ./tests/release-publish.ps1}
$resourceProjects=@{
    memory='AnimalTown.MemoryChecks'
    floor='AnimalTown.FloorResidencyChecks'
    snow='AnimalTown.SnowResidencyChecks'
    visual='AnimalTown.VisualAllocationChecks'
}
foreach($suite in $plan.resources){
    if(!$resourceProjects.ContainsKey($suite)){throw "Unknown resource suite $suite"}
    Run dotnet @('run','--project',('tests/'+$resourceProjects[$suite]),'-c','Release')
}
if('card' -in $plan.native){Run dotnet @('run','--project','tools/AnimalTown.MailboxChecks','-c','Release')}
if('card' -in $plan.native){Run dotnet @('run','--project','tests/AnimalTown.CardChecks','-c','Release')}
if('card' -in $plan.native){Run dotnet @('run','--project','vendor/card-store-sdk/tests/CardRecordStoreTests','-c','Release')}
if($plan.tooling.Count){
    Run dotnet @('build','tools/AnimalTown.Tools','-c','Release','-v','quiet')
    foreach($suite in $plan.tooling){Run dotnet @('run','--project','tools/AnimalTown.Tools','-c','Release','--no-build','--',($suite+'-check'),(Get-Location).Path)}
    if('model-memory' -in $plan.tooling){Run python3 @('tools/test-mem1-profile.py')}
    # Depot packages the authored cohort, so its full gate includes the source
    # preservation and runtime lifecycle checks as well as archive checks.
    if('depot' -in $plan.tooling -and 'authored-model' -notin $plan.tooling){Run dotnet @('run','--project','tools/AnimalTown.Tools','-c','Release','--no-build','--','authored-model-check',(Get-Location).Path)}
    if('authored-model' -in $plan.tooling -or 'depot' -in $plan.tooling){Run dotnet @('run','--project','tools/AnimalTown.AuthoredRuntimeChecks','-c','Release')}
}
$commands=@{
    'model-metadata'='cc -std=c11 -O2 -Wall -Wextra -Werror tools/test-native-model-metadata.c -o /tmp/animaltown-model-metadata && /tmp/animaltown-model-metadata assets/models/villagers/authored/raccoon/LOD0.dndmodel assets/models/villagers/authored/raccoon/LOD1.dndmodel assets/models/villagers/authored/raccoon/LOD2.dndmodel assets/models/villagers/authored/axolotl/LOD0.dndmodel assets/models/villagers/authored/axolotl/LOD1.dndmodel assets/models/villagers/authored/axolotl/LOD2.dndmodel assets/models/villagers/authored/duck-shopkeeper/villager_duck_shopkeeper_LOD*.dndmodel'
    helipad='python3 tools/helipad-vector.py --check'
    online='python3 tests/native-online.py'
    jobs='cc -std=c11 -D_DEFAULT_SOURCE -Wall -Wextra -Werror tests/native-job-calendar.c -o /tmp/animaltown-job-calendar && /tmp/animaltown-job-calendar && python3 tests/native-jobs.py'
    content='python3 tests/native-content-startup.py'
    card='cc -std=c11 -Wall -Wextra -Werror tests/native-card-read.c -o /tmp/animaltown-card-read && /tmp/animaltown-card-read && cc -std=c11 -Wall -Wextra -Werror tests/native-card-mount.c -o /tmp/animaltown-card-mount && /tmp/animaltown-card-mount && cc -std=c11 -Wall -Wextra -Werror -Ivendor/card-store-sdk/include vendor/card-store-sdk/tests/card_blocks_test.c -o /tmp/animaltown-card-blocks && /tmp/animaltown-card-blocks'
    uv='cc -std=c11 -Wall -Wextra -Werror -Ivendor/card-store-sdk/include vendor/card-store-sdk/tests/model_uv_topology_test.c vendor/card-store-sdk/source/model_uv_topology.c -o /tmp/animaltown-uv-topology && /tmp/animaltown-uv-topology'
    texture='cc -std=c11 -Wall -Wextra -Werror -DDND_PLATFORM_FONT_TEST -Iout/sdk-native/include -Ivendor/card-store-sdk/tests/platform_font_stub -ffunction-sections -fdata-sections vendor/card-store-sdk/tests/platform_font_test.c out/sdk-native/source/platform_font.c out/sdk-native/source/platform_font_pages.c out/sdk-native/source/draw_resources.c -Wl,--gc-sections -lm -o /tmp/animaltown-texture-pages && /tmp/animaltown-texture-pages'
    voices='cc -std=c11 -Wall -Wextra -Werror -Iout/sdk-native/include tests/native-dialogue-voices.c out/sdk-native/source/audio.c -lm -o /tmp/animaltown-dialogue-voices && /tmp/animaltown-dialogue-voices'
    'frame-profile'='dotnet run --project tests/AnimalTown.Checks -c Release -- --qualification-packets out/profile-qualification-packets.json && python3 tests/frame-profile-streaming.py && python3 docs/performance/check_guest_clock.py && python3 tests/profile-qualification.py out/profile-qualification-packets.json'
    'release-bundle'='python3 tests/release-bundle.py && python3 tests/resource-release-publish.py'
    shadows='cc -std=c11 -Wall -Wextra -Werror -Iout/sdk-native/include tests/native-path-mask.c -o /tmp/animaltown-path-mask && /tmp/animaltown-path-mask && cc -std=c11 -Wall -Wextra -Werror tests/native-shadow-union.c -lm -o /tmp/animaltown-shadow-union && /tmp/animaltown-shadow-union && cc -std=c11 -Wall -Wextra -Werror -Iout/sdk-native/include tests/native-shadow-lifecycle.c -lm -o /tmp/animaltown-shadow-lifecycle && /tmp/animaltown-shadow-lifecycle'
}
if('content' -in $plan.native){
    foreach($contentSmokeProfile in @('depot','disc')){
        $isDepotSmoke=($contentSmokeProfile -eq 'depot').ToString().ToLowerInvariant()
        Run dotnet @('build','tests/AnimalTown.ContentSmoke','-c','Release',"-p:DepotProfile=$isDepotSmoke",'-p:RestoreLockedMode=true','-v','quiet')
        Run dotnet @("$sdkRoot/tools/compiler/DolphinDotNet.Compiler.dll",'--aot',"tests/AnimalTown.ContentSmoke/bin/Release/$contentSmokeProfile/net8.0/AnimalTown.ContentSmoke.dll","out/content-startup-$contentSmokeProfile.c")
    }
}
if('online' -in $plan.native){
    Run dotnet @('build','tests/AnimalTown.OnlineSmoke','-c','Release','-p:OnlineRootConnection=true','-p:RestoreLockedMode=true','-v','quiet')
    Run dotnet @("$sdkRoot/tools/compiler/DolphinDotNet.Compiler.dll",'--aot','tests/AnimalTown.OnlineSmoke/bin/Release/net8.0/AnimalTown.OnlineSmoke.dll','out/online-connection-smoke.c')
    Run dotnet @('build','tests/AnimalTown.OnlineSmoke','-c','Release','-p:OnlineRootConnection=false','-p:RestoreLockedMode=true','-v','quiet')
    Run dotnet @("$sdkRoot/tools/compiler/DolphinDotNet.Compiler.dll",'--aot','tests/AnimalTown.OnlineSmoke/bin/Release/net8.0/AnimalTown.OnlineSmoke.dll','out/online-smoke.c')
}
if('jobs' -in $plan.native){
    Run dotnet @('build','tests/AnimalTown.JobSmoke','-c','Release','-p:RestoreLockedMode=true','-v','quiet')
    Run dotnet @("$sdkRoot/tools/compiler/DolphinDotNet.Compiler.dll",'--aot','tests/AnimalTown.JobSmoke/bin/Release/net8.0/AnimalTown.JobSmoke.dll','out/job-smoke.c')
}
if('patched' -in $plan.native -and !$ConsoleCandidate){
    # Generate fresh native sources so stale output cannot hide a patch regression.
    # This bundles C sources and runs host fixtures; it does not build a console ISO.
    Run dotnet @('build','game/AnimalTown.GameCube','-c','Release','--no-restore')
    Run dotnet @("$sdkRoot/tools/compiler/DolphinDotNet.Compiler.dll",'--bundle','game/AnimalTown.GameCube/bin/Release/net8.0/AnimalTown.GameCube.dll','out/native')
    if($NativeInProcess){& ./tools/patch-native.ps1 -Root (Get-Location).Path}
    else{
        $image=if($env:ANIMALTOWN_BUILD_IMAGE){$env:ANIMALTOWN_BUILD_IMAGE}else{'animaltown-builder:local'}
        Run docker @('run','--rm','--mount',"type=bind,src=$((Get-Location).Path),dst=/work",'-w','/work',$image,'pwsh','-NoProfile','-File','tools/patch-native.ps1','-Root','/work')
    }
}
foreach($suite in @($plan.native | Where-Object {$_ -ne 'patched'})){
    if($NativeInProcess){Run sh @('-c',$commands[$suite])}
    else{$image=if($env:ANIMALTOWN_BUILD_IMAGE){$env:ANIMALTOWN_BUILD_IMAGE}else{'animaltown-builder:local'};Run docker @('run','--rm','--mount',"type=bind,src=$((Get-Location).Path),dst=/work",'-w','/work',$image,'sh','-c',$commands[$suite])}
}
if('frame-profile' -in $plan.native -and 'model-memory' -in $plan.tooling){
    Run python3 @('tools/test-mem1-profile.py','out/profile-qualification-packets.json')
}
if($plan.backend){& ./tests/server-integration.ps1 -DatabaseConnection $env:ANIMALTOWN_TEST_CONNECTION}
Write-Host 'Selected host checks passed.'
