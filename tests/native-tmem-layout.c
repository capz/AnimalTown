#include "../tools/native-tmem-layout.h"
#include <assert.h>
#include <stdio.h>
#include <string.h>

int main(void){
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
