/* Game-owned patch to the pinned runtime. Keep the physical block chain for
 * tracing; free blocks link through their unused payload. No per-block overhead
 * is added. Only collection coalesces blocks and rebuilds the free chain. */
#include "native-frame-counters.h"
#ifdef GEKKO
#include <ogc/system.h>
#endif
#if defined(ANIMALTOWN_MEMORY_DIAGNOSTICS) && defined(GEKKO)
#include "dnd_timing.h"
static void town_gc_finished(DndManagedHeap *heap,uint32_t start) {
    /* A single collection is shorter than one 32-bit microsecond wrap.
     * Saturate the cumulative counter so a long session never rewinds. */
    uint32_t elapsed=(uint32_t)dnd_timing_now()-start;
    if(elapsed>heap->qualification_gc_max_us)heap->qualification_gc_max_us=elapsed;
    uint32_t total=heap->qualification_gc_us;
    heap->qualification_gc_us=elapsed>UINT32_MAX-total?UINT32_MAX:total+elapsed;
}
static DND_COLD void town_managed_refusal(DndManagedHeap *heap,size_t bytes) {
    /* A fatal request may never reach the next sparse sample. Read the
     * post-collection state without retrying or exposing the reserved tail. */
    uint32_t q[24];
    animaltown_managed_diagnostics(heap,q);
    SYS_Report("ANIMALTOWN MANAGED OOM request %u flags %u ordinary %u largest %u protected %u save_largest %u tail %u holes %u collections %u\n",
        (unsigned)bytes,(unsigned)q[1],(unsigned)q[16],(unsigned)q[6],(unsigned)q[19],
        (unsigned)q[7],(unsigned)q[17],(unsigned)q[18],(unsigned)q[20]);
}
#endif
static uint32_t town_heap_epoch;
static uint32_t next_heap_epoch(void) {
    uint32_t previous=__atomic_load_n(&town_heap_epoch,__ATOMIC_RELAXED);
    for(;;){
        if(previous==UINT32_MAX)return 0; /* Exhaustion invalidates telemetry. */
        if(__atomic_compare_exchange_n(&town_heap_epoch,&previous,previous+1,0,__ATOMIC_RELAXED,__ATOMIC_RELAXED))return previous+1;
    }
}
static DndHeapBlock *free_next(DndHeapBlock *b) { DndHeapBlock *n;memcpy(&n,block_object(b),sizeof(n));return n; }
static void free_link(DndHeapBlock *b,DndHeapBlock *n) { memcpy(block_object(b),&n,sizeof(n)); }
static void rebuild_free_list(DndManagedHeap *heap) {
    heap->free_list=NULL;heap->allocation_tail=NULL;
    size_t occupied=0;
    DndHeapBlock *previous=NULL;
    uint8_t *end=heap->start+heap->used;
    // The pinned SDK borrows each marked block's next pointer for its mark
    // worklist. Recover physical successors from the contiguous heap while
    // rebuilding the free list, rather than following those stale links.
    for(uint8_t *at=heap->start;at<end;){
        DndHeapBlock *b=(DndHeapBlock*)at;
        uint8_t *next=at+block_header_size()+b->size;
        if(b->free){
            while(next<end&&((DndHeapBlock*)next)->free){
                size_t span=block_header_size()+((DndHeapBlock*)next)->size;
                b->size+=(uint32_t)span;next+=span;
            }
            if(next==end){
                // A free suffix is bump space again, not a linked hole. The
                // reserved save range can expose it again on demand.
                heap->used=(size_t)(at-heap->start);
                if(heap->allocation_tail)((DndHeapBlock*)heap->allocation_tail)->next=NULL;
                else heap->blocks=NULL;
                break;
            }
            free_link(b,NULL);if(previous)free_link(previous,b);else heap->free_list=b;previous=b;
        }else occupied+=block_header_size()+b->size;
        b->next=next<end?(DndHeapBlock*)next:NULL;
        heap->allocation_tail=b;at=next;
    }
    heap->qualification_occupied=occupied;
}
static DndObject *prepare_block(DndManagedHeap *heap,DndHeapBlock *b,const DndType *type,size_t bytes) {
    size_t original=b->size,minimum_tail=block_header_size()+align8(sizeof(DndObject)+8);
    if(original>=bytes+minimum_tail){
        if(bytes>=262144u){
            // Keep large transient arrays at the end of their hole. Small
            // retained objects then occupy its prefix, so collecting the large
            // array rejoins the remaining prefix instead of stranding a save
            // buffer behind a tiny live object. Existing objects never move.
            DndHeapBlock *allocated=(DndHeapBlock*)((uint8_t*)b+original-bytes);
            memset(allocated,0,block_header_size());allocated->size=(uint32_t)bytes;allocated->next=b->next;
            b->size=(uint32_t)(original-bytes-block_header_size());b->next=allocated;
            if(heap->allocation_tail==b)heap->allocation_tail=allocated;
            free_link(b,heap->free_list);heap->free_list=b;b=allocated;
        }else{
        DndHeapBlock *tail=(DndHeapBlock*)((uint8_t*)b+block_header_size()+bytes);
        memset(tail,0,block_header_size());tail->size=(uint32_t)(original-bytes-block_header_size());tail->free=1;
        tail->next=b->next;b->next=tail;b->size=(uint32_t)bytes;
        if(heap->allocation_tail==b)heap->allocation_tail=tail;
        free_link(tail,heap->free_list);heap->free_list=tail;
        }
    }
    b->free=b->marked=0;DndObject *object=block_object(b);memset(object,0,b->size);object->type=type;
    heap->qualification_occupied+=block_header_size()+b->size;
    if(heap->qualification_occupied>heap->qualification_peak)heap->qualification_peak=heap->qualification_occupied;
    if(heap->used>town_frame_counters.heap_peak)town_frame_counters.heap_peak=(uint32_t)heap->used;
    town_count_managed_allocation();TOWN_COUNT(TOWN_ALLOCATIONS);return object;
}
// Keep one contiguous economic-record buffer inside the existing six-MiB
// game heap. Renderer reloads must not pepper it with small retained objects.
// Other heap sizes retain the ordinary allocator used by SDK fixtures.
static size_t save_reserve_payload(DndManagedHeap *heap) {
    return heap->capacity==6u*1024u*1024u?26u*65536u:0;
}
static uint8_t *save_boundary(DndManagedHeap *heap) {
    size_t reserve=save_reserve_payload(heap);
    return heap->start+heap->capacity-(reserve?block_header_size()+reserve:0);
}
static int save_sized(DndManagedHeap *heap,size_t bytes) {
    size_t reserve=save_reserve_payload(heap);return reserve&&bytes>=1048576u&&bytes<=reserve;
}
static void expose_unused_tail(DndManagedHeap *heap) {
    size_t remaining=heap->capacity-heap->used;
    if(remaining<block_header_size()+align8(sizeof(DndObject)+8))return;
    DndHeapBlock *b=(DndHeapBlock*)(heap->start+heap->used);
    memset(b,0,block_header_size());b->free=1;b->size=(uint32_t)(remaining-block_header_size());
    if(heap->allocation_tail)((DndHeapBlock*)heap->allocation_tail)->next=b;else heap->blocks=b;
    heap->allocation_tail=b;heap->used=heap->capacity;free_link(b,heap->free_list);heap->free_list=b;
}
static DndObject *allocate_from_free(DndManagedHeap *heap,const DndType *type,size_t bytes) {
    size_t reserve=save_reserve_payload(heap),minimum=block_header_size()+align8(sizeof(DndObject)+8);
    uint8_t *boundary=save_boundary(heap);int prefer_reserve=save_sized(heap,bytes);
    // First try the dedicated large-buffer range, then the ordinary range.
    // Small/medium objects never occupy the dedicated range, even at a full
    // heap extent. Collection may merge free blocks across the boundary; split
    // the chosen block back into address ranges without moving live objects.
    for(int area=0;area<(prefer_reserve?2:1);area++){
        int reserved=prefer_reserve&&area==0;
        DndHeapBlock *previous=NULL,*best=NULL,*best_previous=NULL;size_t best_size=SIZE_MAX;
        for(DndHeapBlock *b=heap->free_list;b;previous=b,b=free_next(b)){
            TOWN_COUNT(TOWN_FREE_SEARCHES);uint8_t *begin=(uint8_t*)b,*end=begin+block_header_size()+b->size;
            uint8_t *from=begin,*to=end;
            if(reserve){
                if(reserved){if(to<=boundary)continue;if(from<boundary&&boundary-from>=(ptrdiff_t)minimum)from=boundary;}
                else{if(from>=boundary)continue;if(to>boundary)to=boundary;}
            }
            if(to<=from||to-from<(ptrdiff_t)block_header_size())continue;
            size_t available=(size_t)(to-from)-block_header_size();
            if(available<bytes||available>=best_size)continue;
            best=b;best_previous=previous;best_size=available;if(available==bytes)break;
        }
        if(!best)continue;
        if(!reserve&&bytes<262144u&&best->size>=262144u&&block_header_size()+bytes<=heap->capacity-heap->used)return NULL;
        DndHeapBlock *next=free_next(best);if(best_previous)free_link(best_previous,next);else heap->free_list=next;
        uint8_t *begin=(uint8_t*)best,*end=begin+block_header_size()+best->size;
        if(reserve&&begin<boundary&&end>boundary&&boundary-begin>=(ptrdiff_t)minimum){
            DndHeapBlock *upper=(DndHeapBlock*)boundary;memset(upper,0,block_header_size());
            upper->size=(uint32_t)(end-boundary-block_header_size());upper->free=1;upper->next=best->next;
            best->size=(uint32_t)(boundary-begin-block_header_size());best->next=upper;
            if(heap->allocation_tail==best)heap->allocation_tail=upper;
            DndHeapBlock *unused=reserved?best:upper;
            free_link(unused,heap->free_list);heap->free_list=unused;if(reserved)best=upper;
        }
        return prepare_block(heap,best,type,bytes);
    }
    return NULL;
}
static DndObject *allocate(DndManagedHeap *heap,const DndType *type,size_t bytes) {
    if(!heap||!type)return NULL;
    if(bytes>SIZE_MAX-7u||bytes>UINT32_MAX-7u){dnd_exception_throw(DND_EXCEPTION_OUT_OF_MEMORY,"Managed allocation size overflow.");return NULL;}
    bytes=align8(bytes<sizeof(DndObject)?sizeof(DndObject):bytes);
    size_t requested=bytes;
    // Ordinary heaps use 64-KiB classes for growing terrain/save buffers.
    // The six-MiB heap has a dedicated reusable range instead: keeping exact
    // sizes there avoids wasting up to 64 KiB per concurrent validation buffer
    // in the normal range. Logical array/string lengths are always exact.
    if(!save_reserve_payload(heap)&&bytes>=262144u&&bytes<=UINT32_MAX-65535u)bytes=(bytes+65535u)&~(size_t)65535u;
    if(gc_stress&&heap->blocks)dnd_gc_collect(heap,NULL);
    if(save_sized(heap,bytes))expose_unused_tail(heap);
    DndObject *object=allocate_from_free(heap,type,bytes);if(object)goto allocated;
    size_t total=block_header_size()+bytes;
    size_t limit=(size_t)(save_boundary(heap)-heap->start);
    if(heap->used>limit||total>limit-heap->used){
        dnd_gc_collect(heap,NULL);if(save_sized(heap,bytes)){expose_unused_tail(heap);}object=allocate_from_free(heap,type,bytes);if(object)goto allocated;
        if(heap->used>limit||total>limit-heap->used){
            // Size-class padding must never reject a payload that actually fits.
            bytes=requested;total=block_header_size()+bytes;
            if(save_sized(heap,bytes)){expose_unused_tail(heap);}object=allocate_from_free(heap,type,bytes);if(object)goto allocated;
            if(heap->used>limit||total>limit-heap->used){
#if defined(ANIMALTOWN_MEMORY_DIAGNOSTICS) && defined(GEKKO)
                town_managed_refusal(heap,bytes);
#elif defined(GEKKO)
                size_t largest=0,free_bytes=heap->capacity-heap->used;
                for(DndHeapBlock *hole=heap->free_list;hole;hole=free_next(hole)){free_bytes+=hole->size;if(hole->size>largest)largest=hole->size;}
                SYS_Report("ANIMALTOWN MANAGED OOM request %u extent %u capacity %u free %u largest %u collections %u\n",(unsigned)bytes,(unsigned)heap->used,(unsigned)heap->capacity,(unsigned)free_bytes,(unsigned)largest,(unsigned)heap->collections);
#endif
                dnd_exception_throw(DND_EXCEPTION_OUT_OF_MEMORY,"Managed heap exhausted.");return NULL;
            }
        }
    }
    DndHeapBlock *b=(DndHeapBlock*)(heap->start+heap->used);memset(b,0,block_header_size());b->size=(uint32_t)bytes;
    if(heap->allocation_tail)((DndHeapBlock*)heap->allocation_tail)->next=b;else heap->blocks=b;
    heap->allocation_tail=b;heap->used+=total;object=prepare_block(heap,b,type,bytes);
allocated:
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
    /* Count requested payload before class rounding or unsplittable slack.
     * Save-sized requests can fall back to ordinary storage but are still
     * eligible for the reserve, so exclude them from ordinary demand. */
    if(requested>heap->qualification_ordinary_request&&!save_sized(heap,requested))
        heap->qualification_ordinary_request=(uint32_t)requested;
#endif
    return object;
}
void dnd_managed_heap_init(DndManagedHeap *heap,void *memory,size_t size) {
    *heap=(DndManagedHeap){.start=memory,.capacity=size,.qualification_epoch=next_heap_epoch()};
}
#include "native-qualification-memory.inc"
