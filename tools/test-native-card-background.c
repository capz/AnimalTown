#include <assert.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>

typedef int32_t s32;
static bool running, detached;
static int executor, starts, ends, frames;
int dnd_async_critical_depth[2];

static s32 CARD_Read(void *file, unsigned char *sector, unsigned length,
                     unsigned offset) {
    (void)file;
    assert(!running || detached == (executor == 1));
    if (detached) frames++;
    if (offset != 0) return -3;
    assert(length == 8192);
    sector[0] = 27;
    return 0;
}

static s32 CARD_Write(void *file, const unsigned char *sector, unsigned length,
                      unsigned offset) {
    (void)file;
    assert(detached && length == 8192 && sector[0] == 27);
    frames++;
    return offset == 0 ? 0 : -3;
}

#include "native-card-background.inc"

bool dnd_async_running(void) { return running; }
int dnd_async_context(void) { return executor; }
void dnd_async_wait_external(void) { assert(false); }
void dnd_async_wake(void) { assert(!detached); }
int dnd_async_native_begin(void) {
    assert(executor == 1 && !detached);
    starts++;
    detached = true;
    return 1;
}
void dnd_async_native_end(int context) {
    assert(context == 1 && detached);
    ends++;
    detached = false;
}

int main(void) {
    unsigned char sector[8192] = {0};
    assert(CARD_Read(NULL, sector, sizeof sector, 0) == 0 && sector[0] == 27);
    running = true;
    assert(CARD_Read(NULL, sector, sizeof sector, 0) == 0);
    assert(starts == 0 && ends == 0 && frames == 0);
    executor = 1;
    assert(CARD_Read(NULL, sector, sizeof sector, 0) == 0);
    assert(CARD_Read(NULL, sector, sizeof sector, 8192) == -3);
    assert(starts == 2 && ends == 2 && frames == 2 && !detached);
    assert(CARD_Write(NULL, sector, sizeof sector, 0) == 0);
    assert(CARD_Write(NULL, sector, sizeof sector, 8192) == -3);
    assert(starts == 4 && ends == 4 && frames == 4 && !detached);
    animaltown_card_wait_io();
    puts("Card I/O releases the managed gate on the worker, including removal errors.");
    return 0;
}
