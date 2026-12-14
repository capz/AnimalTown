#include "dnd_managed.h"
#include "dnd_platform_font_pages.h"

static DndPlatformFontPages *pages;

static void release_pages(void)
{
    dnd_platform_font_pages_close(pages);
    pages = NULL;
    dnd_platform_font_shutdown();
}

int animaltown_platform_page(int page, DndArray *pixels, DndArray *metrics)
{
    if (page < 0) {
        release_pages();
        return 1;
    }
    if (page >= DND_PLATFORM_PAGE_COUNT ||
        !pixels || pixels->elements_are_references || pixels->element_size != 1 || pixels->length != DND_PLATFORM_PAGE_IA4_BYTES ||
        !metrics || metrics->elements_are_references || metrics->element_size != 4 || metrics->length != DND_PLATFORM_METADATA)
        return 0;

    if (!pages) {
        pages = dnd_platform_font_pages_open();
        if (!pages) {
            release_pages();
            return 0;
        }
    }
    int copied = dnd_platform_font_page_read_ia4(pages, page, pixels->data, pixels->length,
                                        (int32_t *)metrics->data, metrics->length);
    if (page == DND_PLATFORM_PAGE_COUNT - 1) release_pages();
    return copied;
}
