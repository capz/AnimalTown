#ifndef ANIMALTOWN_FRAME_COUNTERS_H
#define ANIMALTOWN_FRAME_COUNTERS_H
#include <stdint.h>
#include "dnd_managed.h"
enum {
    TOWN_QUAL_MANAGED_VALID=0x0001u,
    TOWN_QUAL_MEM1_VALID=0x0002u,
    TOWN_QUAL_MEM1_LARGEST_VALID=0x0004u, /* Unsupported; never set. */
    TOWN_QUAL_HEAP_INVALID=0x0100u,
    TOWN_QUAL_COUNTER_MISMATCH=0x0200u,
    TOWN_QUAL_UNSAFE_CONTEXT=0x0400u
};
/* QHEAP schema 2: occupied/extent/capacity, free payload, ordinary/save largest,
 * reserve, MEM1 free/used/unsupported largest, clock/cost, epoch/lifetime peak.
 * Free payload excludes each free block's header and one future bump header.
 * Largest values are object payloads (including DndObject/DndArray headers).
 * Structural validation is linear; it is not an arbitrary-corruption proof. */
uint32_t animaltown_managed_qualification(DndManagedHeap *heap,uint32_t out[16]);
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
uint32_t animaltown_managed_diagnostics(DndManagedHeap *heap,uint32_t out[24]);
#endif
int animaltown_frame_qualification_memory(DndArray *data,DndManagedHeap *heap);
enum { TOWN_ALLOCATIONS,TOWN_FREE_SEARCHES,TOWN_MESH_CREATES,TOWN_MESH_UPDATES,TOWN_MESH_RELEASES,TOWN_TEXTURE_CREATES,TOWN_TEXTURE_UPDATES,TOWN_COUNTERS };
typedef struct { unsigned enabled;uint32_t count[TOWN_COUNTERS],heap_peak;uint64_t managed_allocations;unsigned managed_allocation_overflow; } TownFrameCounters;
extern TownFrameCounters town_frame_counters;
#define TOWN_COUNT(kind) do {if(town_frame_counters.enabled)town_frame_counters.count[kind]++;} while(0)
/* This total spans every managed heap and safepoint, including work outside
 * presented-frame scopes. Frame resets and heap initialization never clear it. */
static inline void town_count_managed_allocation(void){
    if(town_frame_counters.managed_allocations==UINT64_MAX)town_frame_counters.managed_allocation_overflow=1;
    else town_frame_counters.managed_allocations++;
}
#endif
