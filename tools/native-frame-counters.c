#include "dnd_managed.h"
#include "dnd_async.h"
#include "native-frame-counters.h"
#include "dnd_draw.h"
#include "dnd_aram.h"
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
extern void animaltown_memory_diagnostics(uint32_t out[56]);
#endif
#include <string.h>
#include <stdio.h>
#ifdef GEKKO
#include <ogc/system.h>
#include <malloc.h>
#include <ogc/lwp_watchdog.h>
#include <ogc/video.h>
#endif
TownFrameCounters town_frame_counters;
/* Fixed diagnostic words only: no managed pointers, payloads or retained buffers. */
volatile uint32_t animaltown_online_probe_state[5]
#if defined(__GNUC__) && !defined(__clang__)
    __attribute__((used,externally_visible))
#endif
    ={0x41544e50,0,0,0,0};
#if defined(__GNUC__)
__attribute__((noinline))
#endif
void animaltown_online_probe(int stage){
    uint32_t stack=0,link=0;
#if defined(GEKKO) && (defined(__powerpc__) || defined(__PPC__))
    __asm__ volatile("mr %0,1\n\tmflr %1":"=r"(stack),"=r"(link));
#endif
    animaltown_online_probe_state[4]++;
    animaltown_online_probe_state[1]=(uint32_t)stage;
    animaltown_online_probe_state[2]=stack;
    animaltown_online_probe_state[3]=link;
    animaltown_online_probe_state[4]++;
}
static size_t last_collections;
static uint64_t allocation_window_start;
static uint32_t allocation_window_count;
static unsigned allocation_window_active,allocation_window_started,allocation_window_valid;
void animaltown_frame_allocation_window(int enabled){
    if(enabled){
        allocation_window_start=town_frame_counters.managed_allocations;allocation_window_count=0;
        allocation_window_started=allocation_window_active=1;
        allocation_window_valid=!town_frame_counters.managed_allocation_overflow;
    }else if(allocation_window_active){
        uint64_t end=town_frame_counters.managed_allocations;
        uint64_t delta=end>=allocation_window_start?end-allocation_window_start:UINT64_MAX;
        allocation_window_valid=allocation_window_valid&&!town_frame_counters.managed_allocation_overflow&&delta<=UINT32_MAX;
        allocation_window_count=delta>UINT32_MAX?UINT32_MAX:(uint32_t)delta;
        allocation_window_active=0;
    }
}
uint32_t animaltown_frame_allocation_count(void){return allocation_window_count;}
int animaltown_frame_allocation_valid(void){return allocation_window_started&&!allocation_window_active&&allocation_window_valid;}
void animaltown_frame_reset(int enabled,DndManagedHeap *heap){
#ifdef GEKKO
    if(enabled&&!town_frame_counters.enabled)SYS_Report("ANIMALTOWN MEMORY managed_used %u managed_peak %u managed_capacity %u collections %u\n",(unsigned)heap->used,town_frame_counters.heap_peak,(unsigned)heap->capacity,(unsigned)heap->collections);
    if(enabled&&!town_frame_counters.enabled){
        struct mallinfo memory=mallinfo();uint32_t aram_used=0,aram_total=0;
        unsigned arena=SYS_GetArena1Size(),free_bytes=arena+(unsigned)memory.fordblks;
        dnd_aram_memory_usage(&aram_used,&aram_total);
        SYS_Report("ANIMALTOWN SYSTEM MEMORY mem1_used %u mem1_total %u arena_free %u malloc_free %u aram_used %u aram_total %u\n",SYS_GetPhysicalMem1Size()-free_bytes,SYS_GetPhysicalMem1Size(),arena,(unsigned)memory.fordblks,aram_used,aram_total);
    }
#endif
    town_frame_counters.enabled=(unsigned)enabled;memset(town_frame_counters.count,0,sizeof(town_frame_counters.count));last_collections=heap->collections;
}
void animaltown_frame_snapshot(DndArray *data,DndManagedHeap *heap){
    if(!data||data->elements_are_references||data->element_size!=4||data->length<8)return;
    int32_t *out=(int32_t*)data->data;
    for(int i=0;i<TOWN_COUNTERS;i++)out[i]=(int32_t)town_frame_counters.count[i];
    out[7]=(int32_t)(heap->collections-last_collections);
}
void animaltown_frame_service(void){dnd_async_service();}
extern unsigned animaltown_model_memory(int peak);
extern int animaltown_terrain_stat(int kind);
static uint32_t physical_peak,graphics_peak;
uint32_t animaltown_profile_clock(void){
#ifdef GEKKO
    return (uint32_t)ticks_to_microsecs(gettime());
#else
    return 0;
#endif
}
void animaltown_frame_memory(DndArray *data,DndManagedHeap *heap){
    if(!data||data->elements_are_references||data->element_size!=4||data->length<32)return;
    uint32_t at=animaltown_profile_clock(),*out=(uint32_t*)data->data;
    memset(out,0,32*sizeof(*out));out[0]=1;
#ifdef GEKKO
    struct mallinfo memory=mallinfo();uint32_t aram_used=0,aram_total=0;
    out[1]=1;out[2]=SYS_GetPhysicalMem1Size();out[3]=SYS_GetArena1Size();out[4]=(uint32_t)memory.fordblks;
    uint64_t free_bytes=(uint64_t)out[3]+out[4];out[5]=free_bytes<out[2]?out[2]-(uint32_t)free_bytes:0;
    if(out[5]>physical_peak)physical_peak=out[5];
    if(dnd_aram_memory_usage(&aram_used,&aram_total)){out[1]|=2;out[15]=aram_total;out[16]=aram_used;out[17]=(uint32_t)dnd_aram_stat(3);out[18]=(uint32_t)dnd_aram_stat(4);}
#endif
    out[6]=physical_peak;out[7]=(uint32_t)heap->used;out[8]=town_frame_counters.heap_peak;out[9]=(uint32_t)heap->capacity;out[10]=(uint32_t)heap->collections;
    out[11]=(uint32_t)dnd_draw_total_bytes();if(out[11]>graphics_peak)graphics_peak=out[11];out[12]=graphics_peak;
    out[13]=animaltown_model_memory(0);out[14]=animaltown_model_memory(1);
    out[19]=(uint32_t)animaltown_terrain_stat(0);out[20]=(uint32_t)animaltown_terrain_stat(10);out[21]=(uint32_t)animaltown_terrain_stat(7);out[22]=(uint32_t)animaltown_terrain_stat(11);
    out[23]=(uint32_t)animaltown_terrain_stat(5);out[24]=(uint32_t)animaltown_terrain_stat(12);out[25]=(uint32_t)animaltown_terrain_stat(13);out[26]=(uint32_t)animaltown_terrain_stat(6)-out[24];out[27]=(uint32_t)animaltown_terrain_stat(14);
    out[28]=animaltown_profile_clock()-at;out[29]=at;
    // Diagnostic residual, not a claim that all allocator ownership is known.
    // The managed arena is counted once; terrain is a subset of draw bytes.
    uint64_t known=(uint64_t)out[9]+out[11]+out[13];out[30]=out[5]>known?out[5]-(uint32_t)known:0;
    out[31]=1; // model requests are tracked from boot; physical/draw peaks sampled
}
int animaltown_frame_qualification_memory(DndArray *data,DndManagedHeap *heap){
    if(!data||data->elements_are_references||data->element_size!=4||data->length<16)return 0;
    uint32_t at=animaltown_profile_clock(),*out=(uint32_t*)data->data;
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
    /* Preserve QHEAP v2 at the front for the overlay and legacy export.
     * Only the extended capture owns space for the additional counters. */
    const bool extended=data->length>=90;
    if(extended)memset(out+16,0,74*sizeof(*out));
#endif
    if(dnd_device_active()){
        memset(out,0,16*sizeof(*out));out[0]=2;out[1]=TOWN_QUAL_UNSAFE_CONTEXT;
    }else{
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
        if(extended){
            animaltown_managed_diagnostics(heap,out);
            animaltown_memory_diagnostics(out+24);
            uint32_t used,total;
            if(dnd_aram_memory_usage(&used,&total)){
                out[80]=total;out[81]=used;out[82]=(uint32_t)dnd_aram_stat(3);
                out[83]=(uint32_t)dnd_aram_stat(4);
                out[84]=(uint32_t)dnd_aram_broker_stat(0);
                out[85]=(uint32_t)dnd_aram_broker_stat(1);
                out[86]=(uint32_t)dnd_aram_broker_stat(5);
                out[87]=(uint32_t)animaltown_terrain_stat(13); /* sync DMA wait us */
                out[88]=(uint32_t)animaltown_terrain_stat(12);
            }
            out[89]=(uint32_t)animaltown_terrain_stat(11);
        }else
#endif
            animaltown_managed_qualification(heap,out);
#ifdef GEKKO
        uint32_t total=SYS_GetPhysicalMem1Size();
        uint64_t free_bytes;
#ifdef ANIMALTOWN_MEMORY_DIAGNOSTICS
        if(extended&&(out[24]&8u))free_bytes=(uint64_t)out[25]+out[26];
        else
#endif
        {
            struct mallinfo info=mallinfo();
            free_bytes=(uint64_t)SYS_GetArena1Size()+(info.fordblks>0?(uint32_t)info.fordblks:0);
        }
        if(total&&free_bytes<=total){
            out[1]|=TOWN_QUAL_MEM1_VALID;out[9]=(uint32_t)free_bytes;out[10]=total-(uint32_t)free_bytes;
        }
#endif
    }
    out[12]=at;out[13]=animaltown_profile_clock()-at;return (int)out[1];
}
uint32_t animaltown_frame_retraces(void){
#ifdef GEKKO
    return VIDEO_GetRetraceCount();
#else
    return 0;
#endif
}
uint32_t animaltown_frame_presentations(void){
#ifdef GEKKO
    extern uint32_t animaltown_graphics_presentations(void);
    return animaltown_graphics_presentations();
#else
    return 0;
#endif
}
void animaltown_frame_dump_qualification_packet(DndArray *data){
    if(!data||data->elements_are_references||data->element_size!=4||data->length<16)return;
    const uint32_t *words=(const uint32_t*)data->data;
    for(int i=0;i<16;i++)if(words[i]>65535u)return;
    char line[128];int at=snprintf(line,sizeof(line),"ANIMALTOWN %s PACKET",words[0]==0x4148?"MEM1":"QUALIFICATION");
    for(int i=0;i<16;i++)at+=snprintf(line+at,sizeof(line)-(size_t)at," %04x",(unsigned)words[i]);
    (void)snprintf(line+at,sizeof(line)-(size_t)at,"\n");
#ifdef GEKKO
    SYS_Report("%s",line);
#else
    printf("%s",line);
#endif
}
void animaltown_frame_capture_start(uint32_t session,uint32_t sequence,uint32_t clock_low,uint32_t clock_high){
    /* One bounded native call before either measurement window. No managed
     * formatting, payload text or recording allocation is involved. */
    char line[112];
    (void)snprintf(line,sizeof(line),"ANIMALTOWN QUALIFICATION START %08x %08x %08x %08x\n",(unsigned)session,(unsigned)sequence,(unsigned)clock_low,(unsigned)clock_high);
#ifdef GEKKO
    SYS_Report("%s",line);
#else
    printf("%s",line);
#endif
}
void animaltown_frame_qualification_event(uint32_t kind,uint32_t session,uint32_t first,uint32_t second,uint32_t clock_low,uint32_t clock_high){
    char line[144];
    (void)snprintf(line,sizeof(line),"ANIMALTOWN QUALIFICATION EVENT %08x %08x %08x %08x %08x %08x\n",(unsigned)kind,(unsigned)session,(unsigned)first,(unsigned)second,(unsigned)clock_low,(unsigned)clock_high);
#ifdef GEKKO
    SYS_Report("%s",line);
#else
    printf("%s",line);
#endif
}
static unsigned profile_crc(unsigned crc,uint32_t word){
    for(int octet=0;octet<4;octet++){crc^=((word>>(octet*8))&255u)<<8;for(int bit=0;bit<8;bit++)crc=crc&32768u?((crc<<1)^0x1021u)&65535u:(crc<<1)&65535u;}return crc;
}
static void profile_line(const char *kind,uint32_t session,const uint32_t *words,int count){
    // One complete bounded log call: Dolphin may prefix each OSReport call,
    // whereas USB Gecko is a byte stream. Never split a record across calls.
    char line[384];int at=snprintf(line,sizeof(line),"ANIMALTOWN PROFILE %s %08x",kind,session);unsigned crc=65535;
    if(count<0||count>32||at<0)return;
    for(int i=0;i<count;i++){crc=profile_crc(crc,words[i]);at+=snprintf(line+at,sizeof(line)-(size_t)at," %08x",words[i]);}
    (void)snprintf(line+at,sizeof(line)-(size_t)at," %04x\n",crc);
#ifdef GEKKO
    SYS_Report("%s",line);
#else
    printf("%s",line);
#endif
}
void animaltown_frame_dump(DndArray *words,int count,int capacity,DndArray *memory,uint32_t session,uint32_t total){
    if(!words||words->elements_are_references||words->element_size!=4||capacity<1||capacity>256||words->length<(uint32_t)capacity*16u||count<0||count>capacity||(uint32_t)count>total||!memory||memory->elements_are_references||memory->element_size!=4||memory->length<32)return;
#ifdef GEKKO
#define PROFILE_PRINT SYS_Report
#else
#define PROFILE_PRINT printf
#endif
    PROFILE_PRINT("ANIMALTOWN PROFILE BEGIN 1 %08x %u %u\n",session,total,total>(uint32_t)count?total-(uint32_t)count:0);
    uint32_t *data=(uint32_t*)words->data,*snapshot=(uint32_t*)memory->data;
    for(int i=0;i<count;i++){
        unsigned offset=((total-(uint32_t)count+(uint32_t)i)%(uint32_t)capacity)*16u;
        profile_line("FRAME",session,data+offset,16);
    }
    profile_line("MEMORY",session,snapshot,32);
    PROFILE_PRINT("ANIMALTOWN PROFILE END %08x\n",session);
#undef PROFILE_PRINT
}
void animaltown_frame_dump_metrics(DndArray *histogram,DndArray *peaks,DndArray *events,int count,int dropped,uint32_t session){
    if(!histogram||histogram->elements_are_references||histogram->element_size!=4||histogram->length<32||!peaks||peaks->elements_are_references||peaks->element_size!=4||peaks->length<16||!events||events->elements_are_references||events->element_size!=4||events->length<256||count<0||count>64)return;
#ifdef GEKKO
#define PROFILE_PRINT SYS_Report
#else
#define PROFILE_PRINT printf
#endif
    profile_line("HISTOGRAM",session,(uint32_t*)histogram->data,32);
    profile_line("PEAKS",session,(uint32_t*)peaks->data,16);
    for(int i=0;i<count;i++)profile_line("EVENT",session,(uint32_t*)events->data+i*4,4);
    PROFILE_PRINT("ANIMALTOWN PROFILE DROPPED_EVENTS %08x %d\n",session,dropped);
#undef PROFILE_PRINT
}
