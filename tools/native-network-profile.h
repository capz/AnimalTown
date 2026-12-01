#ifndef ANIMALTOWN_NETWORK_PROFILE_H
#define ANIMALTOWN_NETWORK_PROFILE_H
#include "dnd_managed.h"
#include <stddef.h>
#include <stdint.h>

enum {
    TOWN_QNET_COHERENT=1, TOWN_QNET_COMPLETE=2, TOWN_QNET_REQUESTED_EXACT=4,
    TOWN_QNET_WINDOW=8, TOWN_QNET_BRIDGE_STATIC=16, TOWN_QNET_TLS_STATIC=32,
    TOWN_QNET_FROZEN=64
};
enum { TOWN_QNET_MBEDTLS=1, TOWN_QNET_PEM=2 };

/* QNET16 schema1: schema, flags, coverage, requested-live bytes, window/lifetime
 * peak bytes, live allocations, window/lifetime peak allocations, allocation
 * failures, ledger overflow, accounting errors, ledger capacity, declared
 * instrumentation static bytes, linked bridge static bytes, linked TLS static
 * bytes. Last two are zero without their corresponding validity flags. The
 * instrumentation total excludes linker padding; it is not total native RAM. */

/* Called under the SDK managed execution gate, like the network/TLS bridges.
 * Starting a window retains live allocations and their lifetime high water.
 * Stopping freezes the snapshot; subsequent close/reset cannot rewrite it. */
void animaltown_network_profile_window(int enabled);
int animaltown_network_profile_snapshot(DndArray *data);
uint32_t animaltown_network_profile_longest(void);
uint32_t animaltown_network_profile_calls(void);
int animaltown_network_profile_timing_valid(void);

/* Supported mbedTLS platform allocators plus the SDK-owned PEM buffer. These
 * track requested bytes, not libc overhead or memory owned by libogc. */
void *animaltown_tls_profile_calloc(size_t count,size_t bytes);
void *animaltown_tls_profile_malloc(size_t bytes);
void animaltown_tls_profile_free(void *pointer);

int animaltown_profile_net_start(int,int,int,int);
int animaltown_profile_net_status(void);
int animaltown_profile_net_open(int);
int animaltown_profile_net_bind(int,int,int);
int animaltown_profile_net_listen(int,int);
int animaltown_profile_net_accept(int,DndArray*);
int animaltown_profile_net_connect(int,int,int);
int animaltown_profile_net_connected(int);
int animaltown_profile_net_read(int,DndArray*,int,int,DndArray*);
int animaltown_profile_net_write(int,DndArray*,int,int,int,int);
int animaltown_profile_net_endpoint(int,DndArray*,int);
int animaltown_profile_net_option(int,int,int);
int animaltown_profile_net_close(int);
int animaltown_profile_net_stop(void);
int animaltown_profile_net_tls_configure(DndArray*,DndArray*,int64_t);
int animaltown_profile_net_tls_configure_local_clock(DndArray*,DndArray*,int64_t);
int animaltown_profile_net_tls_reset(void);
int animaltown_profile_net_tls_random(int,DndArray*,int,int);
int animaltown_profile_net_tls_start(int,DndString*);
int animaltown_profile_net_tls_handshake(int);
#endif
