/* Only the gameplay build includes this sampler. The standalone benchmark
 * owns the same pair of GX counters and has its own measurement windows.
 * The second counter can observe one event at a time. Switch only after
 * presentation, never between the two halves of an antialiased frame. */
#include <stdio.h>
#define TOWN_TMEM_WINDOW 30u
static struct {
    bool active, misses, invalid, have_misses, have_stalls;
    unsigned frames, misses_per_frame, stall_tenths;
    uint64_t clocks, events;
} town_gp;

void animaltown_tmem_overlay_frame(bool visible) {
    if(!visible){
        if(town_gp.active){
            dnd_gx_counters_end();
            memset(&town_gp,0,sizeof(town_gp));
        }
        return;
    }
    if(!town_gp.active){
        town_gp.active=true;
        dnd_gx_counters_begin(GX_PERF1_TX_MEMSTALL);
        return;
    }
    DndGxCounters sample=dnd_gx_counters_sample();
    if(!sample.clocks)town_gp.invalid=true;
    town_gp.clocks+=sample.clocks;
    town_gp.events+=sample.events;
    if(++town_gp.frames<TOWN_TMEM_WINDOW)return;
    if(town_gp.misses){
        town_gp.have_misses=!town_gp.invalid;
        town_gp.misses_per_frame=(unsigned)((town_gp.events+TOWN_TMEM_WINDOW/2)/TOWN_TMEM_WINDOW);
    }else{
        town_gp.have_stalls=!town_gp.invalid&&town_gp.events<=town_gp.clocks;
        if(town_gp.have_stalls)
            town_gp.stall_tenths=(unsigned)((town_gp.events*1000u+town_gp.clocks/2)/town_gp.clocks);
    }
    town_gp.frames=0;
    town_gp.clocks=town_gp.events=0;
    town_gp.invalid=false;
    town_gp.misses=!town_gp.misses;
    dnd_gx_counters_begin(town_gp.misses?GX_PERF1_TC_MISS:GX_PERF1_TX_MEMSTALL);
}

void animaltown_tmem_overlay_lines(char *usage,char *stalls,unsigned capacity) {
    char misses[16]="--";
    if(town_gp.have_misses)snprintf(misses,sizeof(misses),"%u",town_gp.misses_per_frame);
    if(bench&&bench->layout.budget)
        snprintf(usage,capacity,"TMEM: %u/%u KIB  MISS/F: %s",bench->live/1024u,bench->layout.budget/1024u,misses);
    else snprintf(usage,capacity,"TMEM: OFF  MISS/F: %s",misses);
    if(town_gp.have_stalls)
        snprintf(stalls,capacity,"TEXTURE STALLS: %u.%u%%",town_gp.stall_tenths/10,town_gp.stall_tenths%10);
    else snprintf(stalls,capacity,"TEXTURE STALLS: --");
}
