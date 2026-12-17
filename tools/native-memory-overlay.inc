/* Included by the pinned SDK performance panel. Sample between frames and
 * reuse the formatted rows. The display path never scans or collects a heap. */
#include "native-frame-counters.h"
#include "dnd_aram.h"
#include "dnd_draw.h"

extern unsigned animaltown_terrain_idle_bytes(void);
static char town_memory_lines[4][DND_PERFORMANCE_COLUMNS];

void animaltown_overlay_memory(DndManagedHeap *heap, unsigned idle_textures) {
    if (!dnd_performance_visible() || dnd_device_active()) return;
    uint32_t values[16];
    if (animaltown_managed_qualification(heap, values) == TOWN_QUAL_MANAGED_VALID) {
        memory_line(town_memory_lines[0], "HEAP", values[2], values[4]);
        snprintf(town_memory_lines[1], DND_PERFORMANCE_COLUMNS,
                 "FREE BLOCK HEAP %uK  SAVE %uK", values[6] / 1024, values[7] / 1024);
    } else {
        strcpy(town_memory_lines[0], "HEAP: --");
        strcpy(town_memory_lines[1], "FREE BLOCK HEAP --  SAVE --");
    }
    snprintf(town_memory_lines[2], DND_PERFORMANCE_COLUMNS,
             "IDLE TEX %u KIB  ARCHIVE %u KIB",
             idle_textures / 1024, animaltown_terrain_idle_bytes() / 1024);

    if (dnd_aram_available())
        snprintf(town_memory_lines[3], DND_PERFORMANCE_COLUMNS,
                 "ARAM FREE BLOCK: %u KIB", (unsigned)dnd_aram_stat(3) / 1024);
    else strcpy(town_memory_lines[3], "ARAM FREE BLOCK: --");
    town_memory_ready = true;
}
