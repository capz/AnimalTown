/* Link with the staged managed_runtime.c. The clock stands in for the
 * console's monotonic clock, including one low-word wrap. */
#include "native-frame-counters.h"
#include "dnd_timing.h"
#include <ogc/system.h>
#include <assert.h>
#include <stdarg.h>
#include <stdio.h>
#include <string.h>

TownFrameCounters town_frame_counters;
extern int animaltown_managed_largest_ordinary(DndManagedHeap *heap);
static uint64_t clock_us=UINT32_MAX-7u;
static uint32_t step=13;
static char refusal[256];
void SYS_Report(const char *format,...){
    va_list args;
    va_start(args,format);
    int count=vsnprintf(refusal,sizeof(refusal),format,args);
    va_end(args);
    assert(count>0&&(size_t)count<sizeof(refusal));
}
int64_t dnd_timing_now(void){
    uint64_t now=clock_us;
    clock_us+=step;
    return (int64_t)now;
}

static void snapshot(DndManagedHeap *heap,uint32_t out[24]){
    DndManagedHeap before;
    TownFrameCounters counters;
    memcpy(&before,heap,sizeof(before));
    memcpy(&counters,&town_frame_counters,sizeof(counters));
    uint32_t legacy[17];
    legacy[16]=0xaabbccddu;
    assert(animaltown_managed_qualification(heap,legacy)==TOWN_QUAL_MANAGED_VALID);
    assert(legacy[16]==0xaabbccddu);
    assert(animaltown_managed_diagnostics(heap,out)==TOWN_QUAL_MANAGED_VALID);
    assert(animaltown_managed_largest_ordinary(heap)==(int)out[6]);
    assert(!memcmp(out,legacy,16*sizeof(*out)));
    assert(!memcmp(&before,heap,sizeof(before)));
    assert(!memcmp(&counters,&town_frame_counters,sizeof(counters)));
    assert(out[16]>=out[6]&&out[19]<=out[8]&&out[16]+out[19]<=out[5]);
    assert(out[17]==heap->capacity-heap->used&&out[20]==heap->collections);
}
static DndObject *array(DndManagedHeap *heap,size_t payload){
    assert(payload>=sizeof(DndArray));
    return (DndObject*)dnd_managed_array_new(heap,(uint32_t)(payload-sizeof(DndArray)),1);
}

int main(void){
    static _Alignas(8) unsigned char memory[6*1024*1024];
    const unsigned reserve=26*65536,large=62*1024,small=60*1024;
    DndManagedHeap heap;
    dnd_managed_heap_init(&heap,memory,sizeof(memory));
    DndObject *first=array(&heap,large);
    assert(first);
    const size_t header=(uint8_t*)first-memory;
    uint32_t q[24];
    dnd_managed_heap_init(&heap,memory,sizeof(memory));
    snapshot(&heap,q);
    assert(q[16]==sizeof(memory)-reserve-2*header&&q[16]==q[6]);
    assert(!q[18]&&q[19]==reserve&&!q[20]&&!q[21]&&!q[22]&&!q[23]);

    /* Reproduce the historical 65,560-byte refusal with two real holes,
     * individually too small, and a completely free protected range. */
    DndObject *kept[96]={0};
    DndObject **slots[96];
    DndRootSet roots;
    DndGcRootRegistration registration={0};
    dnd_roots_init(&roots,slots,96);
    assert(dnd_gc_register_roots(&registration,&roots));
    assert(array(&heap,large));
    kept[0]=array(&heap,small);
    assert(kept[0]&&dnd_root_add(&roots,&kept[0]));
    assert(array(&heap,small));
    const size_t boundary=sizeof(memory)-reserve-header;
    for(unsigned i=1;heap.used+header+sizeof(DndArray)<=boundary;i++){
        size_t remaining=boundary-heap.used-header;
        assert(i<96);
        kept[i]=array(&heap,remaining>small?small:remaining);
        assert(kept[i]&&dnd_root_add(&roots,&kept[i]));
    }
    assert(heap.used==boundary);
    dnd_gc_collect(&heap,NULL);
    snapshot(&heap,q);
    assert(q[16]==small+large&&q[6]==large&&q[18]==2);
    assert(q[17]==reserve+header&&q[19]==reserve&&q[7]==reserve);
    assert(q[20]==1&&q[21]==13&&q[22]==13&&q[23]==large);
    /* Reject cycles, a truncated list, a misaligned link, a link to a live
     * object and a link outside the extent before touching its payload. */
    void *next;
    memcpy(&next,first,sizeof(next));
    assert(next);
    void *bad[]={heap.free_list,NULL,memory+1,(uint8_t*)kept[0]-header,memory+heap.used};
    for(unsigned i=0;i<sizeof(bad)/sizeof(*bad);i++){
        memcpy(first,&bad[i],sizeof(next));
        assert(animaltown_managed_largest_ordinary(&heap)==-1);
    }
    memcpy(first,&next,sizeof(next));
    assert(animaltown_managed_largest_ordinary(&heap)==(int)large);
    step=21;
    assert(!array(&heap,65560)&&dnd_exception_pending());
    assert(strstr(refusal,"ANIMALTOWN MANAGED OOM request 65560 flags 1 ordinary 124928 largest 63488 protected 1703936"));
    dnd_exception_clear();
    snapshot(&heap,q);
    assert(q[20]==2&&q[21]==34&&q[22]==21&&q[23]==large);
    assert(q[16]==small+large&&q[18]==2&&q[19]==reserve);

    /* A save exposes the tail and leaves a protected fragment, unavailable
     * even to another save. Ordinary space and request peak are unchanged. */
    assert(array(&heap,1048576));
    snapshot(&heap,q);
    assert(!q[17]&&q[18]==3&&q[19]==reserve-1048576-header&&!q[7]);
    assert(q[16]==small+large&&q[6]==large&&q[23]==large);
    assert(array(&heap,large)==first);
    snapshot(&heap,q);
    assert(q[16]==small&&q[18]==2&&q[6]==small);
    assert(array(&heap,small));
    snapshot(&heap,q);
    assert(!q[6]&&!q[16]&&q[19]>0);
    dnd_gc_unregister_roots(&registration);
    heap.qualification_gc_us=UINT32_MAX-4;
    dnd_gc_collect(&heap,NULL);
    snapshot(&heap,q);
    assert(q[21]==UINT32_MAX&&q[22]==21&&q[23]==large);
    assert(!q[18]&&q[17]==sizeof(memory)&&q[19]==reserve);

    /* An unreserved classed heap records aligned demand, excluding slack. */
    uint32_t epoch=q[14];
    dnd_managed_heap_init(&heap,memory,512*1024);
    assert(array(&heap,262145));
    snapshot(&heap,q);
    assert(q[14]!=epoch&&!q[8]&&!q[19]&&!q[20]&&!q[21]&&!q[22]);
    assert(q[23]==262152&&q[2]==327680+header);
    heap.qualification_occupied++;
    assert(animaltown_managed_largest_ordinary(&heap)==-1);
    assert(animaltown_managed_largest_ordinary(NULL)==-1);
    assert(animaltown_managed_diagnostics(&heap,q)==TOWN_QUAL_COUNTER_MISMATCH);
    for(unsigned i=2;i<24;i++)assert(q[i]==0);
    assert(animaltown_managed_diagnostics(NULL,q)==TOWN_QUAL_HEAP_INVALID);
    assert(animaltown_managed_diagnostics(&heap,NULL)==TOWN_QUAL_HEAP_INVALID);
    puts("Managed diagnostics passed fragmented admission, save isolation, GC timing and heap reset.");
}
