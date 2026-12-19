#include "native-tmem-benchmark.h"
#ifdef DND_GAMECUBE_STORAGE
#include "native-tmem-layout.h"
#include <stdlib.h>
#include <malloc.h>
#include <string.h>
#define TOWN_TMEM_SLOTS 96
/* Marker is an aligned, unique identity for DndDrawTexture comparisons.
 * It is NOT a source of pixels. Only the preloaded binding may use it. */
typedef struct {
    unsigned char marker[32] __attribute__((aligned(32)));
    GXTexRegion region;
    unsigned bytes;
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
    if(bench||!town_tmem_layout(&layout,kib))return -1;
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
unsigned char *animaltown_tmem_preload(const void *source,int bytes,int width,int height,int format) {
    // Limit this experiment to one mip and native non-indexed, non-split
    // formats. RGBA8 and mip chains need separate bank-aware packing.
    if(!bench||!source||bytes<=0||width<4||height<4||width>1024||height>1024||
       (width&(width-1))||(height&(height-1))||format<0||format>5||
       (unsigned)bytes!=GX_GetTexBufferSize((u16)width,(u16)height,(u32)format,GX_FALSE,0))return NULL;
    bench->offered+=(unsigned)bytes;
    if(!bench->layout.budget)return NULL;
    TownTmemSlot *slot=NULL;
    for(unsigned i=0;i<TOWN_TMEM_SLOTS;i++)if(!bench->slots[i].bytes){slot=&bench->slots[i];break;}
    uint32_t address;
    if(!slot||!town_tmem_reserve(&bench->layout,(unsigned)bytes,&address)){bench->denied++;return NULL;}
    GXTexObj obj;
    GX_InitTexObj(&obj,(void*)source,(u16)width,(u16)height,(u8)format,GX_CLAMP,GX_CLAMP,GX_FALSE);
    GX_InitTexPreloadRegion(&slot->region,address,(unsigned)bytes,0,0);
    // Source is still owned by the resource. Complete every previous reader,
    // flush CPU writes, complete the preload, THEN let the caller free MEM1.
    GX_DrawDone();DCFlushRange((void*)source,(u32)bytes);
    GX_PreloadEntireTexture(&obj,&slot->region);GX_TexModeSync();GX_DrawDone();
    slot->bytes=(unsigned)bytes;
    bench->live+=slot->bytes;bench->admitted++;bench->live_count++;
    return slot->marker;
}
bool animaltown_tmem_release(const void *key) {
    TownTmemSlot *slot=slot_for(key);if(!slot)return false;
    bench->live-=slot->bytes;bench->live_count--;slot->bytes=0;return true;
}
void animaltown_tmem_bind(GXTexObj *obj,const void *key,u8 map) {
    TownTmemSlot *slot=slot_for(key);
    if(slot){bench->preloaded_binds++;GX_LoadTexObjPreloaded(obj,&slot->region,map);}
    else {if(bench)bench->normal_binds++;GX_LoadTexObj(obj,map);}
}
int animaltown_tmem_stats(int *r,int count) {
    if(!bench||!r||count!=10)return -1;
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
