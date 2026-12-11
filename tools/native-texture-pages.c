#include "dnd_managed.h"
#if __has_include("dnd_platform_font_pages.h")
#include "dnd_platform_font_pages.h"
#else
/* The pinned compiler still exposes the IPL font symbols. */
#include "dnd_ipl_font_pages.h"
#define DndPlatformFontPages DndIplFontPages
#define DND_PLATFORM_PAGE_COUNT DND_IPL_PAGE_COUNT
#define DND_PLATFORM_PAGE_BYTES DND_IPL_PAGE_BYTES
#define DND_PLATFORM_METADATA DND_IPL_METADATA
#define dnd_platform_font_pages_open dnd_ipl_font_pages_open
#define dnd_platform_font_pages_close dnd_ipl_font_pages_close
#define dnd_platform_font_page_read dnd_ipl_font_page_read
#define dnd_platform_font_shutdown dnd_ipl_font_shutdown
#endif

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
        !pixels || pixels->elements_are_references || pixels->element_size != 1 || pixels->length != DND_PLATFORM_PAGE_BYTES ||
        !metrics || metrics->elements_are_references || metrics->element_size != 4 || metrics->length != DND_PLATFORM_METADATA)
        return 0;

    if (!pages) {
        pages = dnd_platform_font_pages_open();
        if (!pages) {
            release_pages();
            return 0;
        }
    }
    int copied = dnd_platform_font_page_read(pages, page, pixels->data, pixels->length,
                                        (int32_t *)metrics->data, metrics->length);
    if (page == DND_PLATFORM_PAGE_COUNT - 1) release_pages();
    return copied;
}
