#ifndef ANIMALTOWN_MEMORY_PRESSURE_H
#define ANIMALTOWN_MEMORY_PRESSURE_H
#include <stddef.h>

#define TOWN_MEM1_RESERVE (800u*1024u)
int animaltown_memory_free_bytes(void);
int animaltown_memory_take_failure(void);
void *animaltown_memory_malloc(size_t bytes);
void *animaltown_memory_calloc(size_t count,size_t bytes);
void *animaltown_memory_realloc(void *previous,size_t bytes);
void *animaltown_memory_memalign(size_t alignment,size_t bytes);
void *animaltown_memory_stage(size_t bytes);

/* The implementation must call libc directly. Keep each SDK caller's
 * original ownership, alignment, zero-size and realloc semantics. */
#if defined(DND_GAMECUBE_STORAGE) && !defined(ANIMALTOWN_MEMORY_IMPLEMENTATION)
#define malloc animaltown_memory_malloc
#define calloc animaltown_memory_calloc
#define memalign animaltown_memory_memalign
#define realloc animaltown_memory_realloc
#endif
#endif
