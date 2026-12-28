#ifndef ANIMALTOWN_TMEM_BENCHMARK_H
#define ANIMALTOWN_TMEM_BENCHMARK_H
#include <stdbool.h>
#include <stdint.h>
#ifdef DND_GAMECUBE_STORAGE
#include <gccore.h>
int animaltown_tmem_configure(int kib);
int animaltown_tmem_stop(void);
int animaltown_tmem_stats(int *result,int count);
unsigned char *animaltown_tmem_preload(const void *source,int bytes,int width,int height,int format);
bool animaltown_tmem_key(const void *key);
bool animaltown_tmem_release(const void *key);
void animaltown_tmem_bind(GXTexObj *obj,const void *key,u8 map);
void animaltown_tmem_overlay_frame(bool visible);
void animaltown_tmem_overlay_lines(char *usage,char *stalls,unsigned capacity);
#else
static inline int animaltown_tmem_configure(int kib){(void)kib;return -1;}
static inline int animaltown_tmem_stop(void){return -1;}
static inline int animaltown_tmem_stats(int *r,int n){(void)r;(void)n;return -1;}
static inline unsigned char *animaltown_tmem_preload(const void *p,int n,int w,int h,int f){(void)p;(void)n;(void)w;(void)h;(void)f;return 0;}
static inline bool animaltown_tmem_key(const void *p){(void)p;return false;}
static inline bool animaltown_tmem_release(const void *p){(void)p;return false;}
#endif
#endif
