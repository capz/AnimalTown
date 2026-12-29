/* Exercise the staged frame bridge independently of the allocator fixtures.
 * Distinct input ranges expose overwrites between the three native producers. */
#include "native-frame-counters.h"
#include "dnd_draw.h"
#include "dnd_aram.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>

static DndManagedHeap heap;
static bool active,aram_ready=true;
static unsigned legacy,extended,owners,aram;
bool dnd_device_active(void){return active;}
static uint32_t managed(DndManagedHeap *target,uint32_t *out,unsigned count){
    assert(target==&heap&&!active);
    for(unsigned i=0;i<count;i++)out[i]=100+i;
    out[0]=2;out[1]=TOWN_QUAL_MANAGED_VALID;
    out[9]=out[10]=out[11]=0; /* Host RAM is never reported as MEM1. */
    return out[1];
}
uint32_t animaltown_managed_qualification(DndManagedHeap *target,uint32_t out[16]){
    legacy++;return managed(target,out,16);
}
uint32_t animaltown_managed_diagnostics(DndManagedHeap *target,uint32_t out[24]){
    extended++;return managed(target,out,24);
}
void animaltown_memory_diagnostics(uint32_t out[56]){
    assert(!active);owners++;
    for(unsigned i=0;i<56;i++)out[i]=200+i;
}
bool dnd_aram_memory_usage(uint32_t *used,uint32_t *total){
    assert(!active);aram++;*used=4096;*total=8192;return aram_ready;
}
int dnd_aram_stat(int kind){assert(aram_ready);return 300+kind;}
int dnd_aram_broker_stat(int kind){assert(aram_ready);return 400+kind;}
int animaltown_terrain_stat(int kind){assert(!active);return 500+kind;}

int main(void){
    enum { capacity=102 };
    _Alignas(DndArray) unsigned char storage[sizeof(DndArray)+capacity*sizeof(uint32_t)]={0};
    DndArray *data=(DndArray*)storage;
    uint32_t *out=(uint32_t*)data->data;
    data->length=capacity;data->element_size=4;
    assert(!animaltown_frame_qualification_memory(NULL,&heap));
    data->elements_are_references=1;
    assert(!animaltown_frame_qualification_memory(data,&heap));
    data->elements_are_references=0;data->element_size=1;
    assert(!animaltown_frame_qualification_memory(data,&heap));
    data->element_size=4;
    for(unsigned n=0;n<=capacity;n++){
        data->length=n;memset(out,0xff,capacity*sizeof(*out));
        int status=animaltown_frame_qualification_memory(data,&heap);
        unsigned written=n<16?0:16;
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
        if(n>=90)written=90;
#endif
        assert(status==(written?TOWN_QUAL_MANAGED_VALID:0));
        for(unsigned i=written;i<capacity;i++)assert(out[i]==UINT32_MAX);
        if(!written)continue;
        assert(out[0]==2&&out[1]==TOWN_QUAL_MANAGED_VALID);
        for(unsigned i=2;i<(written==16?16:24);i++)
            assert(out[i]==((i>=9&&i<=13)?0:100+i));
        if(written==90){
            for(unsigned i=24;i<80;i++)assert(out[i]==200+i-24);
            const uint32_t tail[]={8192,4096,303,304,400,401,405,513,512,511};
            assert(!memcmp(out+80,tail,sizeof(tail)));
        }
    }
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
    assert(legacy==74&&extended==13&&owners==13&&aram==13);
    aram_ready=false;
    assert(animaltown_frame_qualification_memory(data,&heap)==TOWN_QUAL_MANAGED_VALID);
    for(unsigned i=80;i<89;i++)assert(!out[i]);
    assert(out[89]==511);
#else
    assert(legacy==87&&!extended&&!owners&&!aram);
#endif
    active=true;memset(out,0xff,capacity*sizeof(*out));
    assert(animaltown_frame_qualification_memory(data,&heap)==TOWN_QUAL_UNSAFE_CONTEXT);
    assert(out[0]==2&&out[1]==TOWN_QUAL_UNSAFE_CONTEXT);
    for(unsigned i=2;i<16;i++)assert(!out[i]);
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
    for(unsigned i=16;i<90;i++)assert(!out[i]);
    assert(out[90]==UINT32_MAX);
#else
    assert(out[16]==UINT32_MAX);
#endif
    puts("Frame memory bridge passed bounds, producer offsets, legacy layout and unsafe context checks");
}
