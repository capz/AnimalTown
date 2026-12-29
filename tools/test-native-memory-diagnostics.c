/* Compile with the same tests/memory-pressure-sdk mocks as the sampler. */
#include <assert.h>
#include <limits.h>
#include <stdio.h>
#include <stdlib.h>
#include <malloc.h>
#include "dnd_draw.h"
static int refuse;
static unsigned allocations;

bool dnd_device_active(void){return false;}
size_t SYS_GetArena1Size(void){return 2048;}
struct mallinfo town_test_mallinfo(void){return (struct mallinfo){1024};}
void *town_test_memalign(size_t alignment,size_t bytes){
    ++allocations;
    return refuse?NULL:aligned_alloc(alignment,bytes);
}
static void *test_malloc(size_t bytes){++allocations;return refuse?NULL:malloc(bytes);}
static void *test_calloc(size_t count,size_t bytes){++allocations;return refuse?NULL:calloc(count,bytes);}
static void *test_realloc(void *old,size_t bytes){++allocations;return refuse?NULL:realloc(old,bytes);}
/* Compile the same call-site aliases as an instrumented console unit.
 * Then undefine them for the implementation, whose libc is the mock above. */
#undef memalign
#define DND_GAMECUBE_STORAGE
#define ANIMALTOWN_MEMORY_DIAGNOSTICS
#define TOWN_MEMORY_OWNER TOWN_MEM_AUDIO
#include "native-memory-pressure.h"
static void aliases(void){
    void *first=malloc(32);
    void *second=calloc(2,16);
    void *third=memalign(32,32);
    assert(first&&second&&third);
    first=realloc(first,64);assert(first);
    void *fourth=TOWN_MALLOC(TOWN_MEM_SAVE,32,32);assert(fourth);
    uint32_t values[56];animaltown_memory_diagnostics(values);
    assert(values[8]==160&&values[12+2*TOWN_MEM_AUDIO]==128&&values[12+2*TOWN_MEM_SAVE]==32);
    free(first);free(second);free(third);free(fourth);free(NULL);
}
#undef DND_GAMECUBE_STORAGE
#undef malloc
#undef calloc
#undef realloc
#undef memalign
#undef free
#define memalign town_test_memalign
#define ANIMALTOWN_MEMORY_TEST
#define malloc test_malloc
#define calloc test_calloc
#define realloc test_realloc
#include "native-memory-pressure.c"
#undef malloc
#undef calloc
#undef realloc

static uint32_t words[57];
static void sample(unsigned live,unsigned count,unsigned peak){
    unsigned before=allocations;
    words[56]=0x1234;
    animaltown_memory_diagnostics(words);
    assert(allocations==before&&words[56]==0x1234);
    assert(words[1]==1024&&words[2]==2048&&words[10]==sizeof(ledger));
    assert(words[8]==live&&words[11]==count&&words[9]==peak);
    unsigned sum=0;
    for(unsigned i=0;i<TOWN_MEM_OWNERS;i++){
        sum+=words[12+2*i];assert(words[12+2*i]<=words[13+2*i]);
    }
    assert(sum==live);
}
int main(void){
    aliases();sample(0,0,160);
    void *package=animaltown_owned_memalign(TOWN_MEM_PACKAGE,32,1024);
    void *texture=animaltown_owned_calloc(TOWN_MEM_TEXTURE,8,32);
    void *retained=animaltown_owned_malloc(TOWN_MEM_RETAINED,512,0);
    assert(package&&texture&&retained);
    sample(1792,3,1792);
    assert(words[0]==9&&words[3]==0);
    assert(words[36]==TOWN_MEM_PACKAGE&&words[37]==1024);
    assert(words[38]==TOWN_MEM_RETAINED&&words[39]==512);
    assert(words[40]==TOWN_MEM_TEXTURE&&words[41]==256);
    animaltown_owned_free(package);
    sample(768,2,1792);
    assert(!words[14]&&words[15]==1024&&words[37]==1024);
    refuse=1;
    assert(!animaltown_memory_realloc(retained,4096));
    sample(768,2,1792);
    assert(words[3]==1&&words[4]==4096&&!words[5]&&words[6]==TOWN_MEM_RETAINED&&words[7]==TOWN_MEM_ALLOCATOR);
    assert(!animaltown_owned_memalign(TOWN_MEM_DMA,64,2048));
    sample(768,2,1792);
    assert(words[3]==2&&words[4]==2048&&words[5]==64&&words[6]==TOWN_MEM_DMA);
    volatile size_t too_many=SIZE_MAX;
    assert(!animaltown_memory_calloc(too_many,2));
    sample(768,2,1792);
    assert(words[3]==3&&words[4]==INT_MAX&&words[7]==TOWN_MEM_OVERFLOW);
    assert(!animaltown_memory_malloc(0));
    animaltown_memory_rejected(TOWN_MEM_MESH,TOWN_MEM_BUDGET,8192,32);
    sample(768,2,1792);
    assert(words[3]==4&&words[4]==8192&&words[7]==TOWN_MEM_BUDGET);
    animaltown_memory_rejected(TOWN_MEM_INSTANCE,TOWN_MEM_SLOTS,0,0);
    sample(768,2,1792);
    assert(words[3]==5&&words[7]==TOWN_MEM_SLOTS);
    /* Budget and slot rejections must not create real libc failures. */
    _Alignas(DndArray) unsigned char storage[sizeof(DndArray)+5*sizeof(int)]={0};
    DndArray *snapshot=(DndArray*)storage;
    snapshot->length=5;snapshot->element_size=4;
    assert(animaltown_memory_read(snapshot)==1);
    assert(((int*)snapshot->data)[0]==3072&&((int*)snapshot->data)[3]==3);
    refuse=0;
    retained=animaltown_memory_realloc(retained,2048);
    assert(retained);
    sample(2304,2,2304);
    assert(words[36]==TOWN_MEM_RETAINED&&words[37]==2048&&words[39]==256&&!words[41]);
    animaltown_owned_free(retained);animaltown_owned_free(texture);
    void *values[12];
    for(unsigned i=0;i<12;i++)values[i]=animaltown_owned_malloc(i,1000+i,0);
    sample(12066,12,12066);
    for(unsigned i=0;i<10;i++)assert(words[36+2*i]==11-i&&words[37+2*i]==1011-i);
    for(unsigned i=0;i<12;i++)animaltown_owned_free(values[i]);
    sample(0,0,12066);
    assert(words[0]==9);
    void *many[TOWN_LEDGER_LIMIT+1];
    for(unsigned i=0;i<=TOWN_LEDGER_LIMIT;i++){
        many[i]=animaltown_memory_malloc(1);assert(many[i]);
    }
    sample(TOWN_LEDGER_LIMIT,TOWN_LEDGER_LIMIT,12066);
    assert(words[0]==(9|TOWN_LEDGER_FULL));
    for(unsigned i=0;i<=TOWN_LEDGER_LIMIT;i++)animaltown_owned_free(many[i]);
    sample(0,0,12066);
    assert(words[0]&TOWN_LEDGER_FULL);
    puts("Native MEM1 ownership, simultaneous peak, refusals, realloc and bounded overflow passed");
}
