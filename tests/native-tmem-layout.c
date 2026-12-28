#include "../tools/native-tmem-layout.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>

enum { GX_PERF1_TX_MEMSTALL=1,GX_PERF1_TC_MISS=2 };
typedef struct { uint32_t clocks,events; } DndGxCounters;
static DndGxCounters sample;
static unsigned selector,starts,reads,stops;
static void dnd_gx_counters_begin(unsigned event){selector=event;starts++;}
static void dnd_gx_counters_end(void){selector=0;stops++;}
static DndGxCounters dnd_gx_counters_sample(void){reads++;return sample;}
static struct { TownTmemLayout layout;unsigned live; } fixture,*residency;
#include "../tools/native-tmem-overlay.inc"

static void overlay(void){
    char first[64],second[64];
    animaltown_tmem_overlay_frame(false);
    assert(!starts&&!reads&&!stops);
    animaltown_tmem_overlay_frame(true);
    assert(selector==GX_PERF1_TX_MEMSTALL&&!reads);
    animaltown_tmem_overlay_lines(first,second,sizeof(first));
    assert(strstr(first,"OFF")&&strstr(first,"--")&&strstr(second,"--"));
    // Both totals exceed 32 bits. Missing clocks invalidate a whole window.
    sample=(DndGxCounters){300000000,150000000};
    for(unsigned i=0;i<TOWN_TMEM_WINDOW;i++)animaltown_tmem_overlay_frame(true);
    assert(selector==GX_PERF1_TC_MISS&&starts==2);
    residency=&fixture;residency->live=96*1024;residency->layout.budget=128*1024;
    sample=(DndGxCounters){6000000,142};
    for(unsigned i=0;i<TOWN_TMEM_WINDOW;i++)animaltown_tmem_overlay_frame(true);
    animaltown_tmem_overlay_lines(first,second,sizeof(first));
    assert(strstr(first,"96/128 KIB")&&strstr(first,"142")&&strstr(second,"50.0%"));
    assert(selector==GX_PERF1_TX_MEMSTALL&&reads==2*TOWN_TMEM_WINDOW);
    sample.clocks=0;animaltown_tmem_overlay_frame(true);
    sample.clocks=6000000;
    for(unsigned i=1;i<TOWN_TMEM_WINDOW;i++)animaltown_tmem_overlay_frame(true);
    animaltown_tmem_overlay_lines(first,second,sizeof(first));
    assert(strstr(second,"--")&&strstr(first,"142"));
    animaltown_tmem_overlay_frame(false);
    animaltown_tmem_overlay_frame(false);
    assert(stops==1&&!selector);
    animaltown_tmem_overlay_frame(true);
    animaltown_tmem_overlay_lines(first,second,sizeof(first));
    assert(strstr(first,"--")&&strstr(second,"--"));
    animaltown_tmem_overlay_frame(false);
    puts("TMEM overlay: live usage, event windows, clock validity and reset passed");
}
int main(void){
    overlay();
    TownTmemLayout p;
    assert(!town_tmem_layout(&p,-1)&&!town_tmem_layout(&p,384));
    assert(town_tmem_layout(&p,0));uint32_t at;
    assert(!town_tmem_reserve(&p,32,&at));
    for(int k=128;k<=512;k*=2){
        assert(town_tmem_layout(&p,k));
        uint32_t end=0;
        for(unsigned m=0;m<TOWN_TMEM_MAPS;m++){
            assert(p.cache_offset[m]==end);
            assert(!(end%p.cache_bytes[m]));
            end+=p.cache_bytes[m];
        }
        assert(end<=TOWN_TMEM_BANK-p.bank_bytes);
        assert(!town_tmem_reserve(&p,1,&at));
        assert(!town_tmem_reserve(&p,p.bank_bytes+32,&at));
        unsigned n=0;
        while(town_tmem_reserve(&p,8192,&at)){
            unsigned bank=at/TOWN_TMEM_BANK;
            assert(bank<2&&at%TOWN_TMEM_BANK>=TOWN_TMEM_BANK-p.bank_bytes);
            assert(at%TOWN_TMEM_BANK+8192<=TOWN_TMEM_BANK);
            assert(!(at&31));n++;
        }
        assert(n*8192==p.budget);
        assert(p.used[0]==p.bank_bytes&&p.used[1]==p.bank_bytes);
        assert(!town_tmem_reserve(&p,32,&at));
    }
    puts("TMEM region plans: bounds, alignment, exhaustion and bank separation passed");
    return 0;
}
