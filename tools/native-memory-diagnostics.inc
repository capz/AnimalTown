/* Diagnostic builds only. This ledger never allocates, modifies a returned
 * pointer, or touches libc while locked. The single-core target can preempt
 * between application and native workers. Protect metadata only and never
 * spin on an interrupted owner. Host fixtures use C11 synchronization. */
#ifdef GEKKO
#include <gccore.h>
static unsigned town_lock(void){return IRQ_Disable();}
static void town_unlock(unsigned saved){IRQ_Restore(saved);}
#else
#include <stdatomic.h>
static atomic_flag town_guard=ATOMIC_FLAG_INIT;
static unsigned town_lock(void){
    while(atomic_flag_test_and_set_explicit(&town_guard,memory_order_acquire)){}
    return 0;
}
static void town_unlock(unsigned saved){
    (void)saved;atomic_flag_clear_explicit(&town_guard,memory_order_release);
}
#endif

enum { TOWN_LEDGER_LIMIT=2048, TOWN_LEDGER_FULL=2, TOWN_LEDGER_INVALID=4,
       TOWN_LEDGER_SYSTEM=8, TOWN_LEDGER_TOP=10 };
/* Four owner bits leave more than a full console's addressable MEM1 for
 * request size. A full table invalidates attribution, never admission. */
typedef struct {void *pointer;uint32_t tag;} TownAllocation;
#define TOWN_REQUEST(tag) ((tag)&UINT32_C(0x0fffffff))
#define TOWN_OWNER(tag) ((tag)>>28)
typedef struct {uint32_t live,peak;} TownOwnerBytes;
static struct {
    TownAllocation entries[TOWN_LEDGER_LIMIT];
    TownOwnerBytes owner[TOWN_MEM_OWNERS];
    uint32_t top[TOWN_LEDGER_TOP];
    uint32_t count,live,peak,dirty,flags;
    uint32_t failures,failed_bytes,alignment,failed_owner,cause;
} ledger;
_Static_assert(TOWN_MEM_OWNERS==12,"qualification owner table changed");
#ifdef GEKKO
_Static_assert(sizeof(ledger)<=16*1024+256,"MEM1 diagnostic ledger exceeded its cap");
#endif

static void town_rank(uint32_t tag){
    if(TOWN_REQUEST(tag)<=TOWN_REQUEST(ledger.top[TOWN_LEDGER_TOP-1]))return;
    unsigned i=TOWN_LEDGER_TOP-1;
    while(i&&TOWN_REQUEST(tag)>TOWN_REQUEST(ledger.top[i-1])){
        ledger.top[i]=ledger.top[i-1];--i;
    }
    ledger.top[i]=tag;
}
static void town_register(void *pointer,unsigned owner,size_t bytes){
    if(!pointer||!bytes)return;
    unsigned saved=town_lock();
    if(ledger.count==TOWN_LEDGER_LIMIT)ledger.flags|=TOWN_LEDGER_FULL;
    else if(owner>=TOWN_MEM_OWNERS||bytes>0x0fffffffu||bytes>UINT32_MAX-ledger.live)
        ledger.flags|=TOWN_LEDGER_INVALID;
    else{
        uint32_t tag=(owner<<28)|(uint32_t)bytes;
        ledger.entries[ledger.count++]=(TownAllocation){pointer,tag};
        TownOwnerBytes *group=&ledger.owner[owner];
        group->live+=(uint32_t)bytes;
        if(group->live>group->peak)group->peak=group->live;
        ledger.live+=(uint32_t)bytes;
        if(ledger.live>ledger.peak){
            /* Freeze a single co-resident cohort. Only rebuild when a
             * release occurred since the last record. */
            ledger.peak=ledger.live;
            if(ledger.dirty){
                memset(ledger.top,0,sizeof(ledger.top));
                for(unsigned i=0;i<ledger.count;i++)town_rank(ledger.entries[i].tag);
                ledger.dirty=0;
            }else town_rank(tag);
        }
    }
    town_unlock(saved);
}
static uint32_t town_unregister(void *pointer){
    if(!pointer)return 0;
    uint32_t tag=0;
    unsigned saved=town_lock();
    /* External allocations (e.g. SDK framebuffers) can be released by a
     * wrapped free. They were never charged to a bundled request owner. */
    for(unsigned i=ledger.count;i>0;i--){
        if(ledger.entries[i-1].pointer!=pointer)continue;
        tag=ledger.entries[i-1].tag;
        ledger.entries[i-1]=ledger.entries[--ledger.count];
        uint32_t amount=TOWN_REQUEST(tag);
        TownOwnerBytes *group=&ledger.owner[TOWN_OWNER(tag)];
        if(amount>group->live||amount>ledger.live)ledger.flags|=TOWN_LEDGER_INVALID;
        else{group->live-=amount;ledger.live-=amount;}
        ledger.dirty=1;break;
    }
    town_unlock(saved);return tag;
}
void animaltown_memory_rejected(unsigned owner,unsigned cause,size_t bytes,size_t alignment){
    unsigned saved=town_lock();
    if(ledger.failures==INT_MAX)ledger.flags|=TOWN_LEDGER_INVALID;
    else ledger.failures++;
    ledger.failed_bytes=town_memory_clamp(bytes);
    ledger.alignment=town_memory_clamp(alignment);
    ledger.failed_owner=owner;ledger.cause=cause;
    town_unlock(saved);
}
void animaltown_owned_free(void *pointer){
    town_unregister(pointer);free(pointer);
}
void animaltown_memory_diagnostics(uint32_t out[56]){
    unsigned saved=town_lock();
    out[0]=1|ledger.flags;out[1]=out[2]=0;
    out[3]=ledger.failures;out[4]=ledger.failed_bytes;out[5]=ledger.alignment;
    out[6]=ledger.failed_owner;out[7]=ledger.cause;
    out[8]=ledger.live;out[9]=ledger.peak;out[10]=sizeof(ledger);out[11]=ledger.count;
    for(unsigned i=0;i<TOWN_MEM_OWNERS;i++){
        out[12+2*i]=ledger.owner[i].live;out[13+2*i]=ledger.owner[i].peak;
    }
    for(unsigned i=0;i<TOWN_LEDGER_TOP;i++){
        out[36+2*i]=TOWN_OWNER(ledger.top[i]);out[37+2*i]=TOWN_REQUEST(ledger.top[i]);
    }
    town_unlock(saved);
#if defined(DND_GAMECUBE_STORAGE) || defined(ANIMALTOWN_MEMORY_TEST)
    struct mallinfo info=mallinfo();
    size_t available=(size_t)info.fordblks;
    if(available<=INT_MAX){
        out[1]=(uint32_t)available;
        out[2]=town_memory_clamp(SYS_GetArena1Size());out[0]|=TOWN_LEDGER_SYSTEM;
    }
#endif
}
