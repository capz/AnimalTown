/* SPDX-License-Identifier: MIT. libc uses the console RTC, without a network. */
#include <time.h>
static int animaltown_clock_second_value;
int animaltown_clock(void) {
    time_t now=time(0);struct tm local;
    if(!localtime_r(&now,&local)||local.tm_year<100||local.tm_year>199) {
        animaltown_clock_second_value=0;
        return 0; /* Invalid sample. Never pass it off as an RTC rollback. */
    }
    animaltown_clock_second_value=local.tm_sec>=0&&local.tm_sec<60?local.tm_sec:59;
    return local.tm_min|(local.tm_hour<<6)|(local.tm_mday<<11)|((local.tm_mon+1)<<16)|(local.tm_wday<<20)|((local.tm_year-100)<<23);
}
/* ReadClock and ReadSecond share one RTC snapshot, including at minute rollover. */
int animaltown_clock_second(void) { return animaltown_clock_second_value; }
int animaltown_card_debug=0;
int animaltown_card_mount_error=0;
int animaltown_card_recovery_error=0;
/* Only entropy for new town seeds. TownClock owns all day and month math. */
int animaltown_calendar(void) { return animaltown_clock(); }
