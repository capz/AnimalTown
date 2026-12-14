/* Included only in the two disposable Dolphin study builds. */
static unsigned winter_tick, winter_moves, winter_frames, winter_snow, winter_clears;
static unsigned winter_start_vi, winter_last_vi, winter_missed, winter_max_gap;
static bool winter_snow_drawn, winter_finished;
static unsigned winter_first_vi, winter_pairs, winter_split;
static void winter_part(unsigned part) {
    if (!winter_tick || winter_finished) return;
    unsigned now = VIDEO_GetRetraceCount();
    if (!part) winter_first_vi = now;
    else {
        winter_pairs++;
        if (now != winter_first_vi) winter_split++;
    }
}

static unsigned winter_min_free = ~0u;

void winter_draw(int snow) { winter_snow_drawn = snow != 0; }
void winter_moved(int moved) { if (winter_tick && !winter_finished && moved) winter_moves++; }

/* B starts a deterministic 20 second route. Use normal movement, collisions,
 * snow traffic and animation at the game's fixed 30 Hz simulation rate. */
void winter_input(double *x, double *y, int *run) {
    static const int route[][2] = {
        {0,-1}, {1,0}, {1,1}, {0,1}, {-1,0},
        {-1,-1}, {0,-1}, {1,0}, {0,1}, {-1,0}
    };
    if (winter_tick >= 600 || (!winter_tick && !*run)) return;
    if (!winter_tick) {
        winter_start_vi = winter_last_vi = VIDEO_GetRetraceCount();
        SYS_Report("WINTER START buffers=%u width=%u height=%u aa=%u bytes=%u\n",
            xfb[0] == xfb[1] ? 1u : 2u, mode->fbWidth, mode->xfbHeight,
            display_aa_mode, mode->fbWidth * (display_aa_mode == 2 ? mode->xfbHeight : display_framebuffer_rows(mode)) *
            (xfb[0] == xfb[1] ? 2u : 4u));
    }
    unsigned leg = winter_tick++ / 60;
    *x = route[leg][0];
    *y = route[leg][1];
    *run = 1;
}

static void winter_present(void) {
    bool snow = winter_snow_drawn;
    winter_snow_drawn = false;
    if (!winter_tick || winter_finished) return;
    unsigned vi = VIDEO_GetRetraceCount(), gap = vi - winter_last_vi;
    if (gap > 1) winter_missed += gap - 1;
    if (gap > winter_max_gap) winter_max_gap = gap;
    winter_last_vi = vi;
    if (snow) winter_snow++;
    if (winter_frames++ % 30 == 0) {
        struct mallinfo info = mallinfo();
        unsigned available = SYS_GetArena1Size() + info.fordblks;
        if (available < winter_min_free) winter_min_free = available;
    }
    if (winter_tick >= 600) {
        winter_finished = true;
        SYS_Report("WINTER END ticks=%u moved=%u frames=%u snow=%u clears=%u vi=%u missed=%u maxgap=%u minfree=%u pairs=%u split=%u\n",
            winter_tick, winter_moves, winter_frames, winter_snow, winter_clears,
            vi - winter_start_vi, winter_missed, winter_max_gap, winter_min_free, winter_pairs, winter_split);
    }
}
