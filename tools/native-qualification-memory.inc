/* Keep the optional byte-array admission cost in VisualMemoryPressure in
 * sync with this particular target ABI, independently of host pointer size. */
#if defined(GEKKO) && defined(__powerpc__)
_Static_assert(offsetof(DndArray,data)==24,"PPC managed byte-array overhead changed");
#endif

/* Read-only statistics for the game-owned managed allocator. No allocation,
 * collection, coalescing, free-search counters or probes. */
static int qualification_bounds(const DndManagedHeap *heap) {
    return heap&&heap->start&&heap->capacity<=UINT32_MAX&&heap->used<=heap->capacity&&
        !(((uintptr_t)heap->start|heap->used)&7u)&&heap->capacity<=UINTPTR_MAX-(uintptr_t)heap->start&&
        heap->blocks==(heap->used?heap->start:NULL)&&heap->qualification_epoch;
}
static int qualification_block(uintptr_t address,uintptr_t start,uintptr_t end,
                               const DndHeapBlock **block,uintptr_t *after) {
    size_t header=block_header_size();
    if(address<start||address>end||((address-start)&7u)||end-address<header)return 0;
    const DndHeapBlock *b=(const DndHeapBlock*)address;
    if(b->free>1||b->size<sizeof(DndObject)||(size_t)b->size>end-address-header)return 0;
    uintptr_t next=address+header+b->size;
    if((uintptr_t)b->next!=(next==end?0:next)||((next-start)&7u))return 0;
    *block=b;*after=next;return 1;
}
static size_t qualification_payload(uintptr_t from,uintptr_t to) {
    size_t header=block_header_size();
    if(to<=from||to-from<header)return 0;
    size_t bytes=((size_t)(to-from)-header)&~(size_t)7u;
    return bytes>=align8(sizeof(DndObject))?bytes:0;
}
typedef struct {
    size_t ordinary_largest,save_largest;
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
    size_t ordinary_total,protected_free;
#endif
} TownHeapSpace;
static void qualification_span(DndManagedHeap *heap,uintptr_t from,uintptr_t to,
                               int save_tail,TownHeapSpace *space) {
    size_t reserve=save_reserve_payload(heap),minimum=block_header_size()+align8(sizeof(DndObject)+8);
    uintptr_t boundary=(uintptr_t)save_boundary(heap);
    size_t available=from>=boundary?0:qualification_payload(from,to>boundary?boundary:to);
    /* Ordinary non-reserved heaps round >=256-KiB requests into 64-KiB
     * classes. Do not promise their later, post-collection exact-size retry. */
    if(!reserve&&available>=262144u)available&=~(size_t)65535u;
    if(available>space->ordinary_largest)space->ordinary_largest=available;
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
    space->ordinary_total+=available;
    /* A span crossing the save boundary needs two headers for independent
     * allocation. Count only the protected side here, including fragments
     * too small to satisfy a 1 MiB request. The save maximum below also
     * considers eligible ordinary spans as the allocator's second choice. */
    if(reserve&&to>boundary)
        space->protected_free+=qualification_payload(from<boundary?boundary:from,to);
#endif
    if(!reserve||!save_tail)return;
    size_t candidate=available>reserve?reserve:available;
    if(candidate>=1048576u&&candidate>space->save_largest)space->save_largest=candidate;
    if(to<=boundary)return;
    /* Match allocate_from_free: a crossing prefix below minimum_tail is
     * retained in the chosen block rather than creating an unusable prefix. */
    if(from<boundary&&boundary-from>=minimum)from=boundary;
    candidate=qualification_payload(from,to);if(candidate>reserve)candidate=reserve;
    if(candidate>=1048576u&&candidate>space->save_largest)space->save_largest=candidate;
}
/* Optional managed staging needs only the largest ordinary payload. Check
 * free spans against tracked occupancy without visiting any live object.
 * The remaining byte budget strictly decreases even on a cyclic free list,
 * and a truncated chain cannot account for all the expected space. */
int animaltown_managed_largest_ordinary(DndManagedHeap *heap) {
    if(!qualification_bounds(heap)||heap->qualification_occupied>heap->used||
       heap->qualification_peak<heap->qualification_occupied||heap->qualification_peak>heap->capacity)return -1;
    uintptr_t start=(uintptr_t)heap->start,end=start+heap->used;
    size_t remaining=heap->used-heap->qualification_occupied;
    TownHeapSpace space={0};
    for(DndHeapBlock *hole=heap->free_list;hole;hole=free_next(hole)){
        const DndHeapBlock *b;uintptr_t address=(uintptr_t)hole,after;
        if(!remaining||!qualification_block(address,start,end,&b,&after)||!b->free||after-address>remaining)
            return -1;
        remaining-=after-address;
        qualification_span(heap,address,after,0,&space);
    }
    if(remaining)return -1;
    qualification_span(heap,end,start+heap->capacity,0,&space);
    return space.ordinary_largest>INT32_MAX?-1:(int)space.ordinary_largest;
}
/* The full qualification snapshot additionally verifies every physical
 * successor, exact free-block count and live allocation accounting. */
static uint32_t qualification_snapshot(DndManagedHeap *heap,uint32_t *out,size_t words) {
    if(!out)return TOWN_QUAL_HEAP_INVALID;
    memset(out,0,words*sizeof(*out));out[0]=2;
    if(!qualification_bounds(heap))return out[1]=TOWN_QUAL_HEAP_INVALID;
    uintptr_t start=(uintptr_t)heap->start,end=start+heap->used,address=(uintptr_t)heap->blocks,last=0;
    size_t occupied=0,free_payload=0,free_count=0;
    uintptr_t expected=start;
    while(address){
        const DndHeapBlock *b;uintptr_t after;
        if(address!=expected||!qualification_block(address,start,end,&b,&after))return out[1]=TOWN_QUAL_HEAP_INVALID;
        if(b->free){free_payload+=b->size;free_count++;}
        else occupied+=block_header_size()+b->size;
        last=address;expected=after;address=(uintptr_t)b->next;
    }
    if(expected!=end||(uintptr_t)heap->allocation_tail!=last)return out[1]=TOWN_QUAL_HEAP_INVALID;
    if(occupied!=heap->qualification_occupied||heap->qualification_peak<occupied||
       heap->qualification_peak>heap->capacity)return out[1]=TOWN_QUAL_COUNTER_MISMATCH;
    size_t listed=0,listed_payload=0;TownHeapSpace space={0};
    address=(uintptr_t)heap->free_list;
    while(address){
        const DndHeapBlock *b;uintptr_t after;
        if(listed>=free_count||!qualification_block(address,start,end,&b,&after)||!b->free)
            return out[1]=TOWN_QUAL_HEAP_INVALID;
        listed++;listed_payload+=b->size;
        if(listed_payload>free_payload)return out[1]=TOWN_QUAL_HEAP_INVALID;
        qualification_span(heap,address,after,1,&space);
        DndHeapBlock *next;memcpy(&next,(const uint8_t*)b+block_header_size(),sizeof(next));address=(uintptr_t)next;
    }
    if(listed!=free_count||listed_payload!=free_payload)return out[1]=TOWN_QUAL_HEAP_INVALID;
    size_t tail=heap->capacity-heap->used,header=block_header_size();
    if(tail>header){
        /* Count the unused tail's object payload after a future block header,
         * without joining it to any adjacent free block or exposing the tail. */
        free_payload+=tail-header;
        qualification_span(heap,end,start+heap->capacity,
            tail>=header+align8(sizeof(DndObject)+8),&space);
    }
    out[1]=TOWN_QUAL_MANAGED_VALID;out[2]=(uint32_t)occupied;out[3]=(uint32_t)heap->used;
    out[4]=(uint32_t)heap->capacity;out[5]=(uint32_t)free_payload;
    out[6]=(uint32_t)space.ordinary_largest;out[7]=(uint32_t)space.save_largest;out[8]=(uint32_t)save_reserve_payload(heap);
    out[14]=heap->qualification_epoch;out[15]=(uint32_t)heap->qualification_peak;
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
    if(words==24){
        out[16]=(uint32_t)space.ordinary_total;
        out[17]=(uint32_t)tail;
        out[18]=(uint32_t)free_count;
        out[19]=(uint32_t)space.protected_free;
        out[20]=heap->collections>UINT32_MAX?UINT32_MAX:(uint32_t)heap->collections;
        out[21]=heap->qualification_gc_us;
        out[22]=heap->qualification_gc_max_us;
        out[23]=heap->qualification_ordinary_request;
    }
#endif
    return out[1];
}
uint32_t animaltown_managed_qualification(DndManagedHeap *heap,uint32_t out[16]) {
    return qualification_snapshot(heap,out,16);
}
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
uint32_t animaltown_managed_diagnostics(DndManagedHeap *heap,uint32_t out[24]) {
    return qualification_snapshot(heap,out,24);
}
#endif
