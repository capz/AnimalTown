#ifndef ANIMALTOWN_TMEM_LAYOUT_H
#define ANIMALTOWN_TMEM_LAYOUT_H
#include <stdint.h>
#include <stdbool.h>
#define TOWN_TMEM_BANK (512u*1024u)
#define TOWN_TMEM_MAPS 8
typedef struct {
    uint32_t budget,bank_bytes,used[2],cache_offset[TOWN_TMEM_MAPS],cache_bytes[TOWN_TMEM_MAPS];
} TownTmemLayout;
/* Cache and preload addresses are disjoint in each 512 KiB bank.
 * Bigger cache regions go first, on their natural size boundaries. The slow
 * path uses two 128K regions at 128K preload, one at 256K, none at 512K.
 * Budget zero retains libogc's original layout/callback, not this layout. */
static inline bool town_tmem_layout(TownTmemLayout *p,int kib) {
    if(kib!=0&&kib!=128&&kib!=256&&kib!=512)return false;
    *p=(TownTmemLayout){0};p->budget=(uint32_t)kib*1024u;p->bank_bytes=p->budget/2;
    if(!kib)return true;
    unsigned large=kib==128?2u:kib==256?1u:0u,offset=0;
    for(unsigned i=0;i<TOWN_TMEM_MAPS;i++){
        unsigned size=i<large?128u*1024u:32u*1024u;
        p->cache_offset[i]=offset;p->cache_bytes[i]=size;offset+=size;
    }
    return offset<=TOWN_TMEM_BANK-p->bank_bytes;
}
/* Non-mipmapped, non-RGBA8 images occupy one region. No eviction or reuse
 * during the run: once an image is destroyed its reservation remains empty
 * until restart. This makes allocation and source retirement unambiguous. */
static inline bool town_tmem_reserve(TownTmemLayout *p,uint32_t bytes,uint32_t *address) {
    if(!bytes||(bytes&31)||bytes>p->bank_bytes)return false;
    for(unsigned bank=0;bank<2;bank++){
        if(bytes>p->bank_bytes-p->used[bank])continue;
        *address=bank*TOWN_TMEM_BANK+TOWN_TMEM_BANK-p->bank_bytes+p->used[bank];
        p->used[bank]+=bytes;
        return true;
    }
    return false;
}
#endif
