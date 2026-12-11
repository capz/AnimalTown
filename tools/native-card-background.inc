/* Include after the card API declarations. Only libogc calls with native
 * buffers are allowed to release the managed gate. The enclosing adapter
 * copies between its native sector buffer and managed arrays under the gate. */
#include <stdatomic.h>
#include "dnd_async.h"

static atomic_bool animaltown_card_busy;

void animaltown_card_wait_io(void) {
    while (atomic_load_explicit(&animaltown_card_busy, memory_order_acquire))
        dnd_async_wait_external();
}

static int animaltown_card_begin_io(void) {
    animaltown_card_wait_io();
    if (!dnd_async_running() || dnd_async_context() != 1 || dnd_async_critical_depth[1] != 0)
        return -1;
    atomic_store_explicit(&animaltown_card_busy, true, memory_order_release);
    int context = dnd_async_native_begin();
    if (context < 0)
        atomic_store_explicit(&animaltown_card_busy, false, memory_order_release);
    return context;
}

static void animaltown_card_end_io(int context) {
    if (context < 0)
        return;
    dnd_async_native_end(context);
    atomic_store_explicit(&animaltown_card_busy, false, memory_order_release);
    dnd_async_wake();
}

/* A macro keeps the pinned SDK's real libogc signatures and does not change
 * the ordinary synchronous behavior of the application executor. */
#define ANIMALTOWN_CARD_IO(call) __extension__ ({ \
    int audit_io_context = animaltown_card_begin_io(); \
    s32 audit_io_result = (call); \
    animaltown_card_end_io(audit_io_context); \
    audit_io_result; \
})

#define CARD_Mount(...) ANIMALTOWN_CARD_IO(CARD_Mount(__VA_ARGS__))
#define CARD_Unmount(...) ANIMALTOWN_CARD_IO(CARD_Unmount(__VA_ARGS__))
#define CARD_Read(...) ANIMALTOWN_CARD_IO(CARD_Read(__VA_ARGS__))
#define CARD_Write(...) ANIMALTOWN_CARD_IO(CARD_Write(__VA_ARGS__))
#define CARD_Create(...) ANIMALTOWN_CARD_IO(CARD_Create(__VA_ARGS__))
#define CARD_Delete(...) ANIMALTOWN_CARD_IO(CARD_Delete(__VA_ARGS__))
#define CARD_SetStatus(...) ANIMALTOWN_CARD_IO(CARD_SetStatus(__VA_ARGS__))
