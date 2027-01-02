/* One native floor also covers work outside the visual coordinator, including
 * bootstrap, storage, preload and the final updater handoff. */
#define ANIMALTOWN_MEMORY_IMPLEMENTATION
#include "native-memory-pressure.h"
#include "dnd_draw.h"
#include <limits.h>
#include <stdint.h>
#include <stdlib.h>
#include <malloc.h>
#if defined(DND_GAMECUBE_STORAGE) || defined(ANIMALTOWN_MEMORY_TEST)
#include <ogc/system.h>
#endif

static unsigned pending_failure;
static unsigned clamp_bytes(size_t bytes){
    return bytes>(size_t)INT_MAX?INT_MAX:(unsigned)bytes;
}
static void *failed(size_t bytes){
    /* Preserve the largest outstanding need until the coordinator takes it.
     * A simultaneous failure after the exchange remains pending. */
    unsigned size=clamp_bytes(bytes);
    unsigned old=__atomic_load_n(&pending_failure,__ATOMIC_RELAXED);
    while(old<size&&!__atomic_compare_exchange_n(&pending_failure,&old,size,0,__ATOMIC_RELEASE,__ATOMIC_RELAXED)){}
    return NULL;
}
int animaltown_memory_take_failure(void){
    return (int)__atomic_exchange_n(&pending_failure,0,__ATOMIC_ACQ_REL);
}
static int free_bytes(void){
#if defined(DND_GAMECUBE_STORAGE) || defined(ANIMALTOWN_MEMORY_TEST)
    struct mallinfo info=mallinfo();
    if(info.fordblks<0)return -1;
    /* Unused arena has not yet been claimed by libc. */
    size_t arena=SYS_GetArena1Size();
    return arena>(size_t)(INT_MAX-info.fordblks)?INT_MAX:(int)arena+info.fordblks;
#else
    return -1;
#endif
}
int animaltown_memory_free_bytes(void){
    return dnd_device_active()?-1:free_bytes();
}
static int affordable(size_t bytes,size_t alignment){
    if(!bytes)return 1;
    if(bytes>INT_MAX||alignment>INT_MAX)return 0;
    /* Allow one 32-byte unit for the GameCube allocator's metadata in
     * addition to rounding. An over-aligned allocation can split a leading
     * fragment. A growing realloc may need the entire new block first. */
    uint64_t peak=((uint64_t)bytes+63u)&~UINT64_C(31);
    if(alignment>32)peak+=(uint64_t)alignment+32;
#if defined(DND_GAMECUBE_STORAGE) || defined(ANIMALTOWN_MEMORY_TEST)
    /* Avoid walking the heap when the unclaimed arena alone covers both.
     * The allocator still has to supply the contiguous reserve below. */
    if(SYS_GetArena1Size()>=TOWN_MEM1_RESERVE+peak)return 1;
#endif
    int available=free_bytes();
    return available>=0&&(uint64_t)available>=TOWN_MEM1_RESERVE+peak;
}
/* Aggregate free space can include holes and unusable page fragments.
 * Test the real allocator with the request still live. libc serializes
 * competing calls, so each caller must obtain its own spare or unwind. */
static void *confirm_reserve(void *result,size_t bytes){
    if(!result)return failed(bytes);
    void *spare=memalign(32,TOWN_MEM1_RESERVE);
    if(!spare){free(result);return failed(bytes);}
    free(spare);
    return result;
}
void *animaltown_memory_malloc(size_t bytes){
    void *result=affordable(bytes,0)?malloc(bytes):NULL;
    return confirm_reserve(result,bytes);
}
void *animaltown_memory_calloc(size_t count,size_t bytes){
    if(count&&bytes>SIZE_MAX/count)return failed(SIZE_MAX);
    size_t total=count*bytes;
    void *result=affordable(total,0)?calloc(count,bytes):NULL;
    return confirm_reserve(result,total);
}
void *animaltown_memory_memalign(size_t alignment,size_t bytes){
    void *result=affordable(bytes,alignment)?memalign(alignment,bytes):NULL;
    return confirm_reserve(result,bytes);
}
void *animaltown_memory_realloc(void *previous,size_t bytes){
    /* Once realloc succeeds the previous pointer may no longer be valid.
     * Hold the reserve first so a denied request preserves its owner. */
    void *spare=affordable(bytes,0)?memalign(32,TOWN_MEM1_RESERVE):NULL;
    if(!spare)return failed(bytes);
    void *result=realloc(previous,bytes);
    free(spare);
    return result?result:failed(bytes);
}
/* Called on each real loader attempt. 'bytes' already includes the image,
 * plan, stub, argument area and any additional overlap/alignment padding.
 * Confirm the remaining contiguous space while the menu can still recover. */
void *animaltown_memory_stage(size_t bytes){
    return animaltown_memory_malloc(bytes);
}
