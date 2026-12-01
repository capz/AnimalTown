#include "native-network-profile.h"
#include "dnd_network.h"
#include "dnd_timing.h"
#include "native-memory-pressure.h"
#include <errno.h>
#include <limits.h>
#include <stdlib.h>
#include <string.h>

/* The SDK execution gate serializes application/service native bridges.
 * network.c/tls.c do not release it and their backend workers never call TLS.
 * Window/snapshot calls use that same gate. No new locks or allocator headers.
 * The ledger stays active from boot, including configuration before a window. */
#define TOWN_TLS_LEDGER_CAPACITY 512u
#ifdef DND_TLS
typedef struct {void *pointer;uint32_t bytes;} TownTlsAllocation;
static TownTlsAllocation tls_allocations[TOWN_TLS_LEDGER_CAPACITY];
#endif
enum { RECORDING=1, STARTED=2, FROZEN=4, ALLOCATION_INVALID=8,
       TIMING_INVALID=16, COUNTER_INVALID=32, FROZEN_TIMING_VALID=64 };
static struct {
    uint32_t live_bytes,window_peak_bytes,lifetime_peak_bytes;
    uint32_t live_count,window_peak_count,lifetime_peak_count;
    uint32_t failures,overflows,errors,longest,calls,status;
} network_profile;
static uint32_t frozen_network[16];
_Static_assert(sizeof(network_profile)+sizeof(frozen_network)<128,"bounded network profile counters");
#if defined(DND_TLS) && defined(GEKKO)
_Static_assert(sizeof(void*)==4&&sizeof(tls_allocations)==4096,"PPC TLS profile ledger is four KiB");
#endif

#ifdef DND_TLS
static void profile_increment(uint32_t *value){
    if(*value==UINT32_MAX)network_profile.status|=COUNTER_INVALID;
    else ++*value;
}
static void profile_accounting_error(void){
    network_profile.status|=ALLOCATION_INVALID;
    profile_increment(&network_profile.errors);
}
static void profile_allocated(void *pointer,size_t bytes){
    if(!pointer){if(bytes)profile_increment(&network_profile.failures);return;}
    if(bytes>UINT32_MAX){profile_accounting_error();return;}
    unsigned empty=TOWN_TLS_LEDGER_CAPACITY;
    for(unsigned i=0;i<TOWN_TLS_LEDGER_CAPACITY;i++){
        if(tls_allocations[i].pointer==pointer){profile_accounting_error();return;}
        if(!tls_allocations[i].pointer&&empty==TOWN_TLS_LEDGER_CAPACITY)empty=i;
    }
    if(empty==TOWN_TLS_LEDGER_CAPACITY){
        network_profile.status|=ALLOCATION_INVALID;
        profile_increment(&network_profile.overflows);return;
    }
    if(bytes>UINT32_MAX-network_profile.live_bytes||network_profile.live_count==UINT32_MAX){
        network_profile.status|=ALLOCATION_INVALID|COUNTER_INVALID;return;
    }
    tls_allocations[empty]=(TownTlsAllocation){pointer,(uint32_t)bytes};
    network_profile.live_bytes+=(uint32_t)bytes;network_profile.live_count++;
    if(network_profile.live_bytes>network_profile.lifetime_peak_bytes)network_profile.lifetime_peak_bytes=network_profile.live_bytes;
    if(network_profile.live_count>network_profile.lifetime_peak_count)network_profile.lifetime_peak_count=network_profile.live_count;
    if(network_profile.status&RECORDING){
        if(network_profile.live_bytes>network_profile.window_peak_bytes)network_profile.window_peak_bytes=network_profile.live_bytes;
        if(network_profile.live_count>network_profile.window_peak_count)network_profile.window_peak_count=network_profile.live_count;
    }
}
void *animaltown_tls_profile_malloc(size_t bytes){
    void *result=malloc(bytes);int saved=errno;
    profile_allocated(result,bytes);errno=saved;return result;
}
void *animaltown_tls_profile_calloc(size_t count,size_t bytes){
    void *result=calloc(count,bytes);int saved=errno;
    if(count&&bytes>SIZE_MAX/count){
        /* Preserve the native calloc result/errno even for unrepresentable
         * requests. A conforming allocator returns NULL for this request. */
        if(result)profile_accounting_error();else profile_increment(&network_profile.failures);
    }else profile_allocated(result,count*bytes);
    errno=saved;return result;
}
void animaltown_tls_profile_free(void *pointer){
    int saved=errno;
    if(pointer){
        unsigned i;for(i=0;i<TOWN_TLS_LEDGER_CAPACITY;i++)if(tls_allocations[i].pointer==pointer)break;
        if(i==TOWN_TLS_LEDGER_CAPACITY)profile_accounting_error();
        else{
            uint32_t bytes=tls_allocations[i].bytes;
            if(!network_profile.live_count||bytes>network_profile.live_bytes)profile_accounting_error();
            else{network_profile.live_bytes-=bytes;network_profile.live_count--;}
            tls_allocations[i]=(TownTlsAllocation){0};
        }
    }
    errno=saved;free(pointer);
}
#endif
static void profile_snapshot(uint32_t out[16]){
    memset(out,0,16*sizeof(*out));out[0]=1;out[1]=TOWN_QNET_COHERENT;
#ifdef DND_TLS
    out[2]=TOWN_QNET_MBEDTLS|TOWN_QNET_PEM;
    if(!(network_profile.status&(ALLOCATION_INVALID|COUNTER_INVALID)))
        out[1]|=TOWN_QNET_COMPLETE|TOWN_QNET_REQUESTED_EXACT;
#endif
    if(network_profile.status&STARTED)out[1]|=TOWN_QNET_WINDOW;
    if(network_profile.status&FROZEN)out[1]|=TOWN_QNET_FROZEN;
    out[3]=network_profile.live_bytes;out[4]=network_profile.window_peak_bytes;out[5]=network_profile.lifetime_peak_bytes;
    out[6]=network_profile.live_count;out[7]=network_profile.window_peak_count;out[8]=network_profile.lifetime_peak_count;
    out[9]=network_profile.failures;out[10]=network_profile.overflows;out[11]=network_profile.errors;
    out[12]=TOWN_TLS_LEDGER_CAPACITY;
    out[13]=(uint32_t)(sizeof(network_profile)+sizeof(frozen_network));
#ifdef DND_TLS
    out[13]+=(uint32_t)sizeof(tls_allocations);
#endif
    /* No supported query proves linked bridge/TLS writable-static residency,
     * libogc ownership, allocator overhead or whole-network native peaks. */
}
void animaltown_network_profile_window(int enabled){
    if(enabled){
        network_profile.status=(network_profile.status&~(FROZEN|FROZEN_TIMING_VALID))|RECORDING|STARTED;
        network_profile.window_peak_bytes=network_profile.live_bytes;
        network_profile.window_peak_count=network_profile.live_count;
        network_profile.longest=network_profile.calls=0;
    }else if(network_profile.status&RECORDING){
        network_profile.status=(network_profile.status&~RECORDING)|FROZEN;
        if(!(network_profile.status&(TIMING_INVALID|COUNTER_INVALID)))network_profile.status|=FROZEN_TIMING_VALID;
        profile_snapshot(frozen_network);
    }
}
int animaltown_network_profile_snapshot(DndArray *data){
    if(!data||data->elements_are_references||data->element_size!=4||data->length<16)return 0;
    if(network_profile.status&FROZEN)memcpy(data->data,frozen_network,sizeof(frozen_network));
    else profile_snapshot((uint32_t*)data->data);
    return 1;
}
uint32_t animaltown_network_profile_longest(void){return network_profile.longest;}
uint32_t animaltown_network_profile_calls(void){return network_profile.calls;}
int animaltown_network_profile_timing_valid(void){
    if(network_profile.status&FROZEN)return (network_profile.status&FROZEN_TIMING_VALID)!=0;
    return (network_profile.status&STARTED)&&!(network_profile.status&(TIMING_INVALID|COUNTER_INVALID));
}
#ifdef DND_TLS
static void profile_operation(int64_t before,int64_t after){
    profile_increment(&network_profile.calls);
    if(before<0||after<before||(uint64_t)(after-before)>UINT32_MAX){network_profile.status|=TIMING_INVALID;return;}
    uint32_t duration=(uint32_t)(after-before);
    if(duration>network_profile.longest)network_profile.longest=duration;
}
/* The generated program alone aliases these exact SDK entry points. Native
 * calls within a bridge remain untouched, avoiding nested/double timing. Clock
 * queries and bookkeeping cannot change the call's incoming/outgoing errno. */
#define PROFILE_OPERATION(name,parameters,call) \
int animaltown_profile_##name parameters { \
    if(!(network_profile.status&RECORDING))return call; \
    int incoming=errno;int64_t before=dnd_timing_now();errno=incoming; \
    int result=call;int outgoing=errno;int64_t after=dnd_timing_now(); \
    profile_operation(before,after);errno=outgoing;return result; \
}
PROFILE_OPERATION(net_start,(int a,int b,int c,int d),dnd_net_start(a,b,c,d))
PROFILE_OPERATION(net_status,(void),dnd_net_status())
PROFILE_OPERATION(net_open,(int a),dnd_net_open(a))
PROFILE_OPERATION(net_bind,(int a,int b,int c),dnd_net_bind(a,b,c))
PROFILE_OPERATION(net_listen,(int a,int b),dnd_net_listen(a,b))
PROFILE_OPERATION(net_accept,(int a,DndArray *b),dnd_net_accept(a,b))
PROFILE_OPERATION(net_connect,(int a,int b,int c),dnd_net_connect(a,b,c))
PROFILE_OPERATION(net_connected,(int a),dnd_net_connected(a))
PROFILE_OPERATION(net_read,(int a,DndArray *b,int c,int d,DndArray *e),dnd_net_read(a,b,c,d,e))
PROFILE_OPERATION(net_write,(int a,DndArray *b,int c,int d,int e,int f),dnd_net_write(a,b,c,d,e,f))
PROFILE_OPERATION(net_endpoint,(int a,DndArray *b,int c),dnd_net_endpoint(a,b,c))
PROFILE_OPERATION(net_option,(int a,int b,int c),dnd_net_option(a,b,c))
PROFILE_OPERATION(net_close,(int a),dnd_net_close(a))
PROFILE_OPERATION(net_stop,(void),dnd_net_stop())
PROFILE_OPERATION(net_tls_configure,(DndArray *a,DndArray *b,int64_t c),dnd_net_tls_configure(a,b,c))
PROFILE_OPERATION(net_tls_configure_local_clock,(DndArray *a,DndArray *b,int64_t c),dnd_net_tls_configure_local_clock(a,b,c))
PROFILE_OPERATION(net_tls_reset,(void),dnd_net_tls_reset())
PROFILE_OPERATION(net_tls_random,(int a,DndArray *b,int c,int d),dnd_net_tls_random(a,b,c,d))
PROFILE_OPERATION(net_tls_start,(int a,DndString *b),dnd_net_tls_start(a,b))
PROFILE_OPERATION(net_tls_handshake,(int a),dnd_net_tls_handshake(a))
#undef PROFILE_OPERATION
#endif
