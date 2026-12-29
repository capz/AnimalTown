#ifndef ANIMALTOWN_MEMORY_PRESSURE_H
#define ANIMALTOWN_MEMORY_PRESSURE_H
#include <stddef.h>
#include <stdint.h>

void *animaltown_memory_malloc(size_t bytes);
void *animaltown_memory_calloc(size_t count,size_t bytes);
void *animaltown_memory_realloc(void *previous,size_t bytes);
void *animaltown_memory_memalign(size_t alignment,size_t bytes);
void animaltown_memory_diagnostics(uint32_t out[56]);

/* Stable IDs in the qualification extension. Tracked sizes are requests to
 * libc, including caller padding, excluding internal libc chunk overhead. */
enum TownMemoryOwner {
    TOWN_MEM_OTHER, TOWN_MEM_PACKAGE, TOWN_MEM_RETAINED, TOWN_MEM_TEXTURE,
    TOWN_MEM_MESH, TOWN_MEM_UI, TOWN_MEM_SAVE, TOWN_MEM_INSTANCE,
    TOWN_MEM_TERRAIN, TOWN_MEM_DMA, TOWN_MEM_AUDIO, TOWN_MEM_MANAGED,
    TOWN_MEM_OWNERS
};
enum TownMemoryFailure {
    TOWN_MEM_ALLOCATOR=1, TOWN_MEM_BUDGET, TOWN_MEM_SLOTS, TOWN_MEM_OVERFLOW
};
#if defined(ANIMALTOWN_MEMORY_DIAGNOSTICS)
void *animaltown_owned_malloc(unsigned owner,size_t bytes,size_t alignment);
void *animaltown_owned_calloc(unsigned owner,size_t count,size_t bytes);
void *animaltown_owned_memalign(unsigned owner,size_t alignment,size_t bytes);
void animaltown_owned_free(void *pointer);
void animaltown_memory_rejected(unsigned owner,unsigned cause,size_t bytes,size_t alignment);
#endif

/* The implementation calls the real libc functions. Other bundled native
 * translation units use aliases, including allocations in SDK include files.
 * No pointer, allocation size or ownership changes. */
#if defined(DND_GAMECUBE_STORAGE) && !defined(ANIMALTOWN_MEMORY_IMPLEMENTATION)
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
/* Parse libc prototypes before function-like macros. A function-like free
 * leaves DndHeapBlock.free and similarly named fields alone. */
#include <stdlib.h>
#include <malloc.h>
#ifndef TOWN_MEMORY_OWNER
#define TOWN_MEMORY_OWNER TOWN_MEM_OTHER
#endif
#define malloc(bytes) animaltown_owned_malloc(TOWN_MEMORY_OWNER,bytes,0)
#define calloc(count,bytes) animaltown_owned_calloc(TOWN_MEMORY_OWNER,count,bytes)
#define memalign(alignment,bytes) animaltown_owned_memalign(TOWN_MEMORY_OWNER,alignment,bytes)
#define free(pointer) animaltown_owned_free(pointer)
#define TOWN_CALLOC(owner,count,bytes) animaltown_owned_calloc(owner,count,bytes)
#define TOWN_MALLOC(owner,bytes,alignment) animaltown_owned_malloc(owner,bytes,alignment)
#define TOWN_MEMALIGN(owner,alignment,bytes) animaltown_owned_memalign(owner,alignment,bytes)
#define TOWN_REJECT(owner,cause,bytes,alignment) animaltown_memory_rejected(owner,cause,bytes,alignment)
#else
#define malloc animaltown_memory_malloc
#define calloc animaltown_memory_calloc
#define memalign animaltown_memory_memalign
#endif
#define realloc animaltown_memory_realloc
#endif
/* Staged source also runs in host fixtures with unchanged libc ownership. */
#ifndef TOWN_MALLOC
#define TOWN_CALLOC(owner,count,bytes) ((void)(owner),calloc(count,bytes))
#define TOWN_MALLOC(owner,bytes,alignment) ((void)(owner),malloc(bytes))
#define TOWN_MEMALIGN(owner,alignment,bytes) ((void)(owner),memalign(alignment,bytes))
#define TOWN_REJECT(owner,cause,bytes,alignment) ((void)(owner))
#endif
#endif
