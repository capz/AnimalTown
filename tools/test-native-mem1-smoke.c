/* Run the pinned compiler's generated entry directly on the host. */
#include "dnd_managed.h"
#include <stdio.h>

extern intptr_t dnd_aot_entry(DndManagedHeap *heap);

int main(void){
    static _Alignas(8) unsigned char memory[6*1024*1024];
    DndManagedHeap heap;
    for(int stress=0;stress<2;stress++){
        dnd_managed_heap_init(&heap,memory,sizeof(memory));
        dnd_gc_set_stress(stress!=0);
        intptr_t result=dnd_aot_entry(&heap);
        printf("MEM1 AOT host run stress=%d result=%ld collections=%zu heap=%zu/%zu\n",
            stress,(long)result,heap.collections,heap.used,heap.capacity);
        if(dnd_exception_pending()){
            fprintf(stderr,"MEM1 AOT exception %s\n",dnd_exception_message());
            return 1;
        }
        if(result|| (stress&&!heap.collections))return 1;
    }
    return 0;
}
