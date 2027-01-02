/* Game-owned patch to the pinned runtime. Keep the physical block chain for
 * tracing; free blocks link through their unused payload. No per-block overhead
 * is added. Only collection coalesces blocks and rebuilds the free chain. */
static DndHeapBlock *free_next(DndHeapBlock *b) { DndHeapBlock *n;memcpy(&n,block_object(b),sizeof(n));return n; }
static void free_link(DndHeapBlock *b,DndHeapBlock *n) { memcpy(block_object(b),&n,sizeof(n)); }
static void rebuild_free_list(DndManagedHeap *heap) {
    heap->free_list=NULL;heap->allocation_tail=NULL;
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
        }
        b->next=next<end?(DndHeapBlock*)next:NULL;
        heap->allocation_tail=b;at=next;
    }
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
    return object;
}

/* The game heap is one boot allocation. Its final 512 KiB, including the
 * physical block header, belongs to one explicitly requested save array.
 * SDK fixtures of other sizes retain their ordinary size classes. */
#define TOWN_GAME_HEAP (5248u*1024u)
#define TOWN_SAVE_SPAN (512u*1024u)
static size_t ordinary_limit(const DndManagedHeap *heap) {
    return heap->capacity==TOWN_GAME_HEAP?heap->capacity-TOWN_SAVE_SPAN:heap->capacity;
}
static DndHeapBlock *append_block(DndManagedHeap *heap,size_t payload) {
    DndHeapBlock *b=(DndHeapBlock*)(heap->start+heap->used);
    memset(b,0,block_header_size());b->size=(uint32_t)payload;
    if(heap->allocation_tail)((DndHeapBlock*)heap->allocation_tail)->next=b;else heap->blocks=b;
    heap->allocation_tail=b;heap->used+=block_header_size()+payload;
    return b;
}
static DndObject *allocate_from_free(DndManagedHeap *heap,const DndType *type,size_t bytes) {
    DndHeapBlock *previous=NULL,*best=NULL,*best_previous=NULL;
    for(DndHeapBlock *b=heap->free_list;b;previous=b,b=free_next(b)){
        if(b->size<bytes||(best&&b->size>=best->size))continue;
        best=b;best_previous=previous;if(b->size==bytes)break;
    }
    if(!best)return NULL;
    if(heap->capacity!=TOWN_GAME_HEAP&&bytes<262144u&&best->size>=262144u&&
       block_header_size()+bytes<=heap->capacity-heap->used)return NULL;
    DndHeapBlock *next=free_next(best);
    if(best_previous)free_link(best_previous,next);else heap->free_list=next;
    return prepare_block(heap,best,type,bytes);
}
static DndObject *try_allocate(DndManagedHeap *heap,const DndType *type,size_t bytes) {
    DndObject *object=allocate_from_free(heap,type,bytes);
    if(object)return object;
    size_t limit=ordinary_limit(heap);
    if(heap->used>limit||block_header_size()+bytes>limit-heap->used)return NULL;
    /* Once a resident graph is established, place large temporary arrays
     * at the high end of a fresh range. Later small roots then grow up from
     * the bottom instead of cutting that range into two undersized holes. */
    if(bytes>=1048576u&&heap->used>=1048576u&&!heap->free_list&&
       limit-heap->used>=2*(uint64_t)(bytes+block_header_size())){
        DndHeapBlock *range=append_block(heap,limit-heap->used-block_header_size());
        range->free=1;
        return prepare_block(heap,range,type,bytes);
    }
    return prepare_block(heap,append_block(heap,bytes),type,bytes);
}
static DndObject *allocate(DndManagedHeap *heap,const DndType *type,size_t bytes) {
    if(!heap||!type)return NULL;
    if(bytes>SIZE_MAX-7u-block_header_size()||bytes>UINT32_MAX-7u){
        dnd_exception_throw(DND_EXCEPTION_OUT_OF_MEMORY,"Managed allocation size overflow.");return NULL;
    }
    bytes=align8(bytes<sizeof(DndObject)?sizeof(DndObject):bytes);
    size_t requested=bytes;
    if(heap->capacity!=TOWN_GAME_HEAP&&bytes>=262144u&&bytes<=UINT32_MAX-65535u)
        bytes=(bytes+65535u)&~(size_t)65535u;
    if(gc_stress&&heap->blocks)dnd_gc_collect(heap,NULL);
    DndObject *object=try_allocate(heap,type,bytes);
    if(object)return object;
    dnd_gc_collect(heap,NULL);
    object=try_allocate(heap,type,bytes);
    if(!object&&bytes!=requested)object=try_allocate(heap,type,requested);
    if(!object){
        dnd_exception_throw(DND_EXCEPTION_OUT_OF_MEMORY,"Managed heap exhausted.");
    }
    return object;
}

/* Only SaveStaging.Allocate reaches this entry point. The returned array
 * is itself the lease, rooted normally by its writer, pending async job or
 * reader. No ambient "saving" flag can admit intervening renderer work.
 * Collect before re-use, including after cancellation or an exception. An
 * overlapping owner must use ordinary space while the first is still live. */
DndArray *animaltown_save_array(DndManagedHeap *heap,uint32_t length) {
    if(heap&&heap->capacity==TOWN_GAME_HEAP&&length>=256u*1024u&&
       length<=TOWN_SAVE_SPAN-block_header_size()-sizeof(DndArray)){
        size_t limit=ordinary_limit(heap);
        if(heap->used>limit||(gc_stress&&heap->blocks))dnd_gc_collect(heap,NULL);
        if(heap->used<=limit){
            size_t gap=limit-heap->used;
            if(gap>=block_header_size()+align8(sizeof(DndObject)+8)){
                DndHeapBlock *hole=append_block(heap,gap-block_header_size());
                hole->free=1;free_link(hole,heap->free_list);heap->free_list=hole;
            }
            /* Absorb any sub-header remainder. Consume the entire reserved
             * span as one block so no free block ever straddles the boundary. */
            DndHeapBlock *b=append_block(heap,heap->capacity-heap->used-block_header_size());
            b->free=b->marked=0;
            DndArray *array=(DndArray*)block_object(b);
            memset(array,0,sizeof(DndArray)+length);
            ((DndObject*)array)->type=&DND_TYPE_ARRAY;
            array->length=length;array->element_size=1;array->element_type=&DND_TYPE_BYTE;
            return array;
        }
    }
    return dnd_managed_array_new_typed(heap,length,1,&DND_TYPE_BYTE,false);
}
void dnd_managed_heap_init(DndManagedHeap *heap,void *memory,size_t size) {
    *heap=(DndManagedHeap){.start=memory,.capacity=size};
}

#if defined(GEKKO) && defined(__powerpc__)
_Static_assert(offsetof(DndArray,data)==24,"PPC managed byte-array overhead changed");
#endif
/* Bound the walk by physical bytes, even if a link cycles. A pending
 * protected array occupies the very last block, never an ordinary hole. */
int animaltown_managed_largest_ordinary(DndManagedHeap *heap) {
    if(!heap||!heap->start||heap->capacity>INT32_MAX||heap->used>heap->capacity||
       (((uintptr_t)heap->start|heap->used)&7u)||heap->capacity>UINTPTR_MAX-(uintptr_t)heap->start||
       heap->blocks!=(heap->used?heap->start:NULL))return -1;
    uintptr_t start=(uintptr_t)heap->start,end=start+heap->used;
    size_t limit=ordinary_limit(heap),header=block_header_size();
    size_t available=heap->used<limit?limit-heap->used:0;
    size_t largest=available>=header?((available-header)&~(size_t)7u):0;
    size_t remaining=heap->used;
    for(DndHeapBlock *hole=heap->free_list;hole;hole=free_next(hole)){
        uintptr_t address=(uintptr_t)hole;
        if(address<start||address>end||((address-start)&7u)||end-address<header||
           hole->free!=1||hole->size<sizeof(DndObject)||(hole->size&7u)||
           hole->size>end-address-header||header+hole->size>remaining)return -1;
        uintptr_t next=address+header+hole->size;
        if(next>start+limit||(uintptr_t)hole->next!=(next==end?0:next))return -1;
        remaining-=header+hole->size;
        if(hole->size>largest)largest=hole->size;
    }
    return largest<align8(sizeof(DndObject))?0:(int)largest;
}
