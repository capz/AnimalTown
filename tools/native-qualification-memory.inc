/* Read-only statistics for the game-owned managed allocator. Validate the
 * physical chain and linear free-chain consistency before publishing values.
 * No allocation, collection, coalescing, free-search counters or probes. */
static int qualification_block(uintptr_t address,uintptr_t start,uintptr_t end,
                               const DndHeapBlock **block,uintptr_t *after) {
    size_t header=block_header_size();
    if(address<start||address>end||((address-start)&7u)||end-address<header)return 0;
    const DndHeapBlock *b=(const DndHeapBlock*)address;
    if(b->free>1||b->size<sizeof(DndObject)||(size_t)b->size>end-address-header)return 0;
    uintptr_t next=address+header+b->size;
    if((b->next&&(uintptr_t)b->next!=next)||(!b->next&&next!=end))return 0;
    *block=b;*after=next;return 1;
}
static size_t qualification_payload(uintptr_t from,uintptr_t to) {
    size_t header=block_header_size();
    if(to<=from||to-from<header)return 0;
    size_t bytes=((size_t)(to-from)-header)&~(size_t)7u;
    return bytes>=align8(sizeof(DndObject))?bytes:0;
}
static void qualification_span(DndManagedHeap *heap,uintptr_t from,uintptr_t to,
                               int save_tail,size_t *ordinary,size_t *save) {
    size_t reserve=save_reserve_payload(heap),minimum=block_header_size()+align8(sizeof(DndObject)+8);
    uintptr_t boundary=(uintptr_t)save_boundary(heap);
    size_t available=from>=boundary?0:qualification_payload(from,to>boundary?boundary:to);
    /* Ordinary non-reserved heaps round >=256-KiB requests into 64-KiB
     * classes. Do not promise their later, post-collection exact-size retry. */
    if(!reserve&&available>=262144u)available&=~(size_t)65535u;
    if(available>*ordinary)*ordinary=available;
    if(!reserve||!save_tail)return;
    size_t candidate=available>reserve?reserve:available;
    if(candidate>=1048576u&&candidate>*save)*save=candidate;
    if(to<=boundary)return;
    /* Match allocate_from_free: a crossing prefix below minimum_tail is
     * retained in the chosen block rather than creating an unusable prefix. */
    if(from<boundary&&boundary-from>=minimum)from=boundary;
    candidate=qualification_payload(from,to);if(candidate>reserve)candidate=reserve;
    if(candidate>=1048576u&&candidate>*save)*save=candidate;
}
uint32_t animaltown_managed_qualification(DndManagedHeap *heap,uint32_t out[16]) {
    if(!out)return TOWN_QUAL_HEAP_INVALID;
    memset(out,0,16*sizeof(*out));out[0]=2;
    if(!heap||!heap->start||heap->capacity>UINT32_MAX||heap->used>heap->capacity||
       ((uintptr_t)heap->start&7u)||heap->capacity>UINTPTR_MAX-(uintptr_t)heap->start||
       !heap->qualification_epoch)return out[1]=TOWN_QUAL_HEAP_INVALID;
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
    size_t listed=0,listed_payload=0,ordinary=0,save=0;
    address=(uintptr_t)heap->free_list;
    while(address){
        const DndHeapBlock *b;uintptr_t after;
        if(listed>=free_count||!qualification_block(address,start,end,&b,&after)||!b->free)
            return out[1]=TOWN_QUAL_HEAP_INVALID;
        listed++;listed_payload+=b->size;
        if(listed_payload>free_payload)return out[1]=TOWN_QUAL_HEAP_INVALID;
        qualification_span(heap,address,after,1,&ordinary,&save);
        DndHeapBlock *next;memcpy(&next,(const uint8_t*)b+block_header_size(),sizeof(next));address=(uintptr_t)next;
    }
    if(listed!=free_count||listed_payload!=free_payload)return out[1]=TOWN_QUAL_HEAP_INVALID;
    size_t tail=heap->capacity-heap->used,header=block_header_size();
    if(tail>header){
        /* Count the unused tail's object payload after a future block header,
         * without joining it to any adjacent free block or exposing the tail. */
        free_payload+=tail-header;
        qualification_span(heap,end,start+heap->capacity,
            tail>=header+align8(sizeof(DndObject)+8),&ordinary,&save);
    }
    out[1]=TOWN_QUAL_MANAGED_VALID;out[2]=(uint32_t)occupied;out[3]=(uint32_t)heap->used;
    out[4]=(uint32_t)heap->capacity;out[5]=(uint32_t)free_payload;
    out[6]=(uint32_t)ordinary;out[7]=(uint32_t)save;out[8]=(uint32_t)save_reserve_payload(heap);
    out[14]=heap->qualification_epoch;out[15]=(uint32_t)heap->qualification_peak;
    return out[1];
}
