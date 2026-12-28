#include "native-tmem-benchmark.h"
#ifdef DND_GAMECUBE_STORAGE
#include "native-tmem-layout.h"
#include "dnd_aram.h"
#include "dnd_gx_preload.h"
#include "dnd_gx_profile.h"
#include <stdlib.h>
#include <malloc.h>
#include <string.h>
#define TOWN_TMEM_SLOTS 96
/* Marker is an aligned, unique identity for DndDrawTexture comparisons.
 * It is NOT a source of pixels. Only the preloaded binding may use it. */
typedef struct {
    unsigned char marker[32] __attribute__((aligned(32)));
    GXTexRegion region;
    unsigned bytes,address,capacity;
    unsigned short width,height;
    int backing,format;
} TownTmemSlot;
typedef struct {
    TownTmemLayout layout;
    GXTexRegion normal[TOWN_TMEM_MAPS],mip[TOWN_TMEM_MAPS];
    GXTexRegionCallback previous;
    unsigned live,offered,admitted,live_count,preloaded_binds,normal_binds,denied;
    TownTmemSlot slots[TOWN_TMEM_SLOTS];
} TownTmem;
static TownTmem *bench;
static TownTmemSlot *slot_for(const void *key) {
    if(!bench||!key)return NULL;
    uintptr_t base=(uintptr_t)&bench->slots[0],value=(uintptr_t)key;
    if(value<base)return NULL;
    uintptr_t delta=value-base;
    if(delta>=sizeof(bench->slots)||delta%sizeof(TownTmemSlot))return NULL;
    TownTmemSlot *slot=&bench->slots[delta/sizeof(TownTmemSlot)];
    return slot->bytes?slot:NULL;
}
bool animaltown_tmem_key(const void *key){return slot_for(key)!=NULL;}
static GXTexRegion *cache_region(const GXTexObj *obj,u8 map) {
    /* The production game uses non-indexed native textures. A TLUT could
     * overlap the reserved space; refuse a benchmark rather than corrupt it. */
    unsigned fmt=GX_GetTexObjFmt(obj);
    if(map>=TOWN_TMEM_MAPS||(fmt>=GX_TF_CI4&&fmt<=GX_TF_CI14))abort();
    return GX_GetTexObjMipMap(obj)?&bench->mip[map]:&bench->normal[map];
}
int animaltown_tmem_configure(int kib) {
    TownTmemLayout layout;
    if(!town_tmem_layout(&layout,kib))return -1;
    if(bench)return bench->layout.budget==layout.budget?1:-1;
    bench=memalign(32,sizeof(*bench));if(!bench)return -1;
    memset(bench,0,sizeof(*bench));bench->layout=layout;
    if(!kib)return 1;
    GX_DrawDone();
    for(unsigned i=0;i<TOWN_TMEM_MAPS;i++){
        unsigned start=layout.cache_offset[i];
        u8 size=layout.cache_bytes[i]==128u*1024u?GX_TEXCACHE_128K:GX_TEXCACHE_32K;
        GX_InitTexCacheRegion(&bench->normal[i],GX_FALSE,start,size,TOWN_TMEM_BANK+start,size);
        GX_InitTexCacheRegion(&bench->mip[i],GX_TRUE,start,size,TOWN_TMEM_BANK+start,size);
    }
    bench->previous=GX_SetTexRegionCallback(cache_region);
    GX_InvalidateTexAll();
    return 1;
}
/* Only called outside frames at initialization, reset and owner disposal.
 * Native ARAM requests borrow the pixel pointer until terminal poll. */
static bool transfer(int token,void *pixels,unsigned size,bool write){
    int ticket=dnd_aram_request_memory(token,0,pixels,(int)size,write,1);
    if(ticket<=0)return false;
    int status;
    do{status=dnd_aram_request_poll(ticket);}while(!status);
    return status==1;
}
static bool reload_images(void){
    if(!bench)return false;
    unsigned largest=0;
    for(unsigned i=0;i<TOWN_TMEM_SLOTS;i++)
        if(bench->slots[i].bytes>largest)largest=bench->slots[i].bytes;
    if(!largest)return true;
    void *scratch=memalign(32,largest);
    if(!scratch)return false;
    bool ok=true;
    for(unsigned i=0;i<TOWN_TMEM_SLOTS&&ok;i++){
        TownTmemSlot *s=&bench->slots[i];
        if(s->bytes)ok=transfer(s->backing,scratch,s->bytes,false)&&
            dnd_gx_preload_image(&s->region,s->address,s->capacity,scratch,s->bytes,s->width,s->height,s->format);
    }
    free(scratch);
    return ok;
}
unsigned char *animaltown_tmem_preload(const void *source,int bytes,int width,int height,int format) {
    // Limit this experiment to one mip and native non-indexed, non-split
    // formats. RGBA8 and mip chains need separate bank-aware packing.
    if(!bench||!source||bytes<=0||width<4||height<4||width>1024||height>1024||
       (width&(width-1))||(height&(height-1))||format<0||(format>5&&format!=GX_TF_CMPR)||
       (unsigned)bytes!=GX_GetTexBufferSize((u16)width,(u16)height,(u32)format,GX_FALSE,0))return NULL;
    bench->offered+=(unsigned)bytes;
    if(!bench->layout.budget)return NULL;
    if(!dnd_aram_available()||dnd_aram_stat(2)<bytes+4608*1024||
       dnd_aram_stat(3)<bytes||dnd_aram_stat(4)>=248){bench->denied++;return NULL;}
    // Reuse a retired same-size range first, with a GX fence before overwrite.
    TownTmemSlot *slot=NULL;
    for(unsigned i=0;i<TOWN_TMEM_SLOTS;i++){
        TownTmemSlot *candidate=&bench->slots[i];
        if(candidate->bytes)continue;
        if(candidate->capacity==(unsigned)bytes){slot=candidate;break;}
        if(!candidate->capacity&&!slot)slot=candidate;
    }
    TownTmemLayout next=bench->layout;
    uint32_t address=slot?slot->address:0;
    if(!slot||(!slot->capacity&&!town_tmem_reserve(&next,(unsigned)bytes,&address))){
        bench->denied++;return NULL;
    }
    int backing=dnd_aram_allocate(bytes);
    if(backing<=0||!transfer(backing,(void*)source,(unsigned)bytes,true)||
       !dnd_gx_preload_image(&slot->region,address,(unsigned)bytes,source,(unsigned)bytes,
                             (unsigned)width,(unsigned)height,(unsigned)format)){
        if(backing>0)dnd_aram_dispose(backing);
        bench->denied++;return NULL;
    }
    bench->layout=next;
    slot->address=address;slot->capacity=slot->bytes=(unsigned)bytes;
    slot->backing=backing;slot->width=width;slot->height=height;slot->format=format;
    bench->live+=slot->bytes;bench->admitted++;bench->live_count++;
    return slot->marker;
}
bool animaltown_tmem_release(const void *key) {
    TownTmemSlot *slot=slot_for(key);if(!slot)return false;
    GX_DrawDone();
    dnd_aram_dispose(slot->backing);slot->backing=0;
    bench->live-=slot->bytes;bench->live_count--;slot->bytes=0;return true;
}
void animaltown_tmem_bind(GXTexObj *obj,const void *key,u8 map) {
    TownTmemSlot *slot=slot_for(key);
    if(slot){bench->preloaded_binds++;GX_LoadTexObjPreloaded(obj,&slot->region,map);}
    else {if(bench)bench->normal_binds++;GX_LoadTexObj(obj,map);}
}
int animaltown_tmem_stats(int *r,int count) {
    if(!bench||!r)return -1;
    // Dedicated two-word scratch buffer. Only the standalone benchmark
    // owns the counters. Never change perf selectors inside a measured frame.
    if(count==2){
        if(r[0]==4)return reload_images()?1:-1;
        if(r[0]==1)dnd_gx_counters_begin(GX_PERF1_TX_MEMSTALL);
        else if(r[0]==2)dnd_gx_counters_begin(GX_PERF1_TC_MISS);
        else if(r[0]==3)dnd_gx_counters_end();
        else if(!r[0]){
            DndGxCounters value=dnd_gx_counters_sample();
            r[0]=(int)value.clocks;
            r[1]=(int)value.events;
        }else return -1;
        return 1;
    }
    if(count!=10)return -1;
    r[0]=(int)bench->layout.budget;r[1]=(int)bench->live;
    r[2]=(int)(bench->layout.used[0]+bench->layout.used[1]);r[3]=(int)bench->offered;
    r[4]=(int)bench->admitted;r[5]=(int)bench->live_count;
    r[6]=(int)bench->preloaded_binds;r[7]=(int)bench->normal_binds;
    r[8]=(int)bench->denied;r[9]=(int)sizeof(*bench);
    return 1;
}
int animaltown_tmem_stop(void) {
    if(!bench||bench->live_count)return -1;
    if(bench->layout.budget){GX_DrawDone();GX_SetTexRegionCallback(bench->previous);GX_InvalidateTexAll();}
    free(bench);bench=NULL;return 1;
}
#endif
