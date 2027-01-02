#ifndef ANIMALTOWN_TEXTURE_PRELOAD_H
#define ANIMALTOWN_TEXTURE_PRELOAD_H
#include <stdbool.h>
#include <stdint.h>
#ifdef DND_GAMECUBE_STORAGE
#include <gccore.h>
int animaltown_tmem_configure(int kib);
unsigned char *animaltown_tmem_preload(const void *source,int bytes,int width,int height,int format);
bool animaltown_tmem_key(const void *key);
bool animaltown_tmem_release(const void *key);
void animaltown_tmem_bind(GXTexObj *obj,const void *key,u8 map);
#else
static inline int animaltown_tmem_configure(int kib){(void)kib;return -1;}
static inline unsigned char *animaltown_tmem_preload(const void *p,int n,int w,int h,int f){(void)p;(void)n;(void)w;(void)h;(void)f;return 0;}
static inline bool animaltown_tmem_key(const void *p){(void)p;return false;}
static inline bool animaltown_tmem_release(const void *p){(void)p;return false;}
#endif
#endif
