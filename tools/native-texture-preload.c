#include "native-texture-preload.h"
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
    int backing;
} TownTmemSlot;
typedef struct {
    TownTmemLayout layout;
    GXTexRegion normal[TOWN_TMEM_MAPS],mip[TOWN_TMEM_MAPS];
    unsigned live;
    TownTmemSlot slots[TOWN_TMEM_SLOTS];
} TownTmem;
static TownTmem *residency;
static TownTmemSlot *slot_for(const void *key) {
    if(!residency||!key)return NULL;
    uintptr_t base=(uintptr_t)&residency->slots[0],value=(uintptr_t)key;
    if(value<base)return NULL;
    uintptr_t delta=value-base;
    if(delta>=sizeof(residency->slots)||delta%sizeof(TownTmemSlot))return NULL;
    TownTmemSlot *slot=&residency->slots[delta/sizeof(TownTmemSlot)];
    return slot->bytes?slot:NULL;
}
bool animaltown_tmem_key(const void *key){return slot_for(key)!=NULL;}
static GXTexRegion *cache_region(const GXTexObj *obj,u8 map) {
    /* The production game uses non-indexed native textures. A TLUT could
     * overlap the reserved space; reject that layout before binding. */
    unsigned fmt=GX_GetTexObjFmt(obj);
    if(map>=TOWN_TMEM_MAPS||(fmt>=GX_TF_CI4&&fmt<=GX_TF_CI14))abort();
    return GX_GetTexObjMipMap(obj)?&residency->mip[map]:&residency->normal[map];
}
int animaltown_tmem_configure(int kib) {
    TownTmemLayout layout;
    if(!town_tmem_layout(&layout,kib))return -1;
    if(residency)return residency->layout.budget==layout.budget?1:-1;
    residency=memalign(32,sizeof(*residency));if(!residency)return -1;
    memset(residency,0,sizeof(*residency));residency->layout=layout;
    if(!kib)return 1;
    GX_DrawDone();
    for(unsigned i=0;i<TOWN_TMEM_MAPS;i++){
        unsigned start=layout.cache_offset[i];
        u8 size=layout.cache_bytes[i]==128u*1024u?GX_TEXCACHE_128K:GX_TEXCACHE_32K;
        GX_InitTexCacheRegion(&residency->normal[i],GX_FALSE,start,size,TOWN_TMEM_BANK+start,size);
        GX_InitTexCacheRegion(&residency->mip[i],GX_TRUE,start,size,TOWN_TMEM_BANK+start,size);
    }
    GX_SetTexRegionCallback(cache_region);
    GX_InvalidateTexAll();
    return 1;
}
/* Copy the pixels to ARAM before retiring the CPU allocation.
 * Native ARAM requests borrow the pixel pointer until terminal poll. */
static bool transfer(int token,void *pixels,unsigned size){
    int ticket=dnd_aram_request_memory(token,0,pixels,(int)size,true,1);
    if(ticket<=0)return false;
    int status;
    do{status=dnd_aram_request_poll(ticket);}while(!status);
    return status==1;
}
unsigned char *animaltown_tmem_preload(const void *source,int bytes,int width,int height,int format) {
    // Limit preloading to one mip and native non-indexed, non-split
    // formats. RGBA8 and mip chains need separate bank-aware packing.
    if(!residency||!source||bytes<=0||width<4||height<4||width>1024||height>1024||
       (width&(width-1))||(height&(height-1))||format<0||(format>5&&format!=GX_TF_CMPR)||
       (unsigned)bytes!=GX_GetTexBufferSize((u16)width,(u16)height,(u32)format,GX_FALSE,0))return NULL;
    if(!residency->layout.budget)return NULL;
    if(!dnd_aram_available()||dnd_aram_stat(2)<bytes+4608*1024||
       dnd_aram_stat(3)<bytes||dnd_aram_stat(4)>=248){return NULL;}
    // Reuse a retired same-size range first, with a GX fence before overwrite.
    TownTmemSlot *slot=NULL;
    for(unsigned i=0;i<TOWN_TMEM_SLOTS;i++){
        TownTmemSlot *candidate=&residency->slots[i];
        if(candidate->bytes)continue;
        if(candidate->capacity==(unsigned)bytes){slot=candidate;break;}
        if(!candidate->capacity&&!slot)slot=candidate;
    }
    TownTmemLayout next=residency->layout;
    uint32_t address=slot?slot->address:0;
    if(!slot||(!slot->capacity&&!town_tmem_reserve(&next,(unsigned)bytes,&address))){
        return NULL;
    }
    int backing=dnd_aram_allocate(bytes);
    if(backing<=0||!transfer(backing,(void*)source,(unsigned)bytes)||
       !dnd_gx_preload_image(&slot->region,address,(unsigned)bytes,source,(unsigned)bytes,
                             (unsigned)width,(unsigned)height,(unsigned)format)){
        if(backing>0)dnd_aram_dispose(backing);
        return NULL;
    }
    residency->layout=next;
    slot->address=address;slot->capacity=slot->bytes=(unsigned)bytes;
    slot->backing=backing;
    residency->live+=slot->bytes;
    return slot->marker;
}
bool animaltown_tmem_release(const void *key) {
    TownTmemSlot *slot=slot_for(key);if(!slot)return false;
    GX_DrawDone();
    dnd_aram_dispose(slot->backing);slot->backing=0;
    residency->live-=slot->bytes;slot->bytes=0;return true;
}
void animaltown_tmem_bind(GXTexObj *obj,const void *key,u8 map) {
    TownTmemSlot *slot=slot_for(key);
    if(slot){GX_LoadTexObjPreloaded(obj,&slot->region,map);}
    else {GX_LoadTexObj(obj,map);}
}
#endif
