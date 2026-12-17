// Exercise the patched SDK formatter and game allocator on a host.
#include "dnd_performance.h"
#include "native-frame-counters.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>

TownFrameCounters town_frame_counters;
static bool active, aram;
bool dnd_device_active(void){return active;}
bool dnd_aram_available(void){return aram;}
int dnd_aram_stat(int kind){assert(kind==3);return 2048*1024;}
unsigned animaltown_terrain_idle_bytes(void){return 512*1024;}
extern void animaltown_overlay_memory(DndManagedHeap *, unsigned);

int main(void){
    static _Alignas(8) unsigned char storage[6*1024*1024];
    DndManagedHeap heap;
    dnd_managed_heap_init(&heap,storage,sizeof(storage));
    char panel[DND_PERFORMANCE_ROWS][DND_PERFORMANCE_COLUMNS];
    dnd_performance_set_visible(1);
    dnd_performance_network(1,true,0,0,0);
    dnd_performance_memory(1,21<<20,24<<20,false,0,0);
    active=true;
    animaltown_overlay_memory(&heap,0);
    assert(dnd_performance_format(panel)==9);
    active=false;
    assert(dnd_managed_array_new(&heap,512*1024,1));
    size_t before=heap.qualification_occupied;
    animaltown_overlay_memory(&heap,128*1024);
    assert(heap.qualification_occupied==before && heap.collections==0);
    assert(dnd_performance_format(panel)==DND_PERFORMANCE_ROWS);
    assert(!strcmp(panel[2],"MAIN: 21.00 / 24.00 MIB"));
    assert(!strcmp(panel[4],"HEAP: 0.50 / 6.00 MIB"));
    assert(strstr(panel[5],"SAVE 1664K"));
    assert(!strcmp(panel[6],"IDLE TEX 128 KIB  ARCHIVE 512 KIB"));
    assert(!strcmp(panel[7],"ARAM FREE BLOCK: --"));
    char block[DND_PERFORMANCE_COLUMNS];
    strcpy(block,panel[5]);
    aram=true;
    dnd_gc_collect(&heap,NULL);
    dnd_performance_memory(250001,21<<20,24<<20,true,4<<20,16<<20);
    animaltown_overlay_memory(&heap,0);
    assert(dnd_performance_format(panel)==13);
    assert(!strcmp(panel[2],"MAIN: 21.00 / 24.00 MIB"));
    assert(!strcmp(panel[3],"ARAM: 4.00 / 16.00 MIB"));
    assert(!strcmp(panel[4],"HEAP: 0.00 / 6.00 MIB"));
    assert(strcmp(block,panel[5]));
    assert(!strcmp(panel[7],"ARAM FREE BLOCK: 2048 KIB"));
    assert(strstr(panel[12],"DEBUG"));
    dnd_performance_set_visible(0);
    animaltown_overlay_memory(&heap,0);
    dnd_performance_set_visible(1);
    assert(dnd_performance_format(panel)==9);
    animaltown_overlay_memory(NULL,0);
    assert(dnd_performance_format(panel)==13 && !strcmp(panel[4],"HEAP: --"));
    puts("Memory overlay: heap reuse, block sizes, caches, ARAM and visibility passed.");
}
