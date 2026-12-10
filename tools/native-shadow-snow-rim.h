/* Compare the cylinder surface's upright direction with the player's upright.
 * Projective GX coordinates recover tan(angle) from existing positions, even
 * on raised terraces. No normals, geometry scans or per-frame uploads. */
#ifndef ANIMALTOWN_SNOW_RIM_H
#define ANIMALTOWN_SNOW_RIM_H
#include <stdint.h>
#include <math.h>
enum { SU_SNOW_BODY=227,SU_SNOW_RIM_WIDTH=32,SU_SNOW_RIM_HEIGHT=4,SU_SNOW_RIM_BYTES=128 };
#define SU_SNOW_RIM_MAX_TAN .57735026919f /* white at thirty degrees */
/* I8's 8x4 GX blocks: each eight-sample segment repeats in all four rows. */
#define SU_SNOW_RIM_TILE(a,b,c,d,e,f,g,h) a,b,c,d,e,f,g,h,a,b,c,d,e,f,g,h,a,b,c,d,e,f,g,h,a,b,c,d,e,f,g,h
#define SU_SNOW_RIM_PIXELS \
    SU_SNOW_RIM_TILE(255,241,226,211,195,179,162,145), \
    SU_SNOW_RIM_TILE(128,111,93,74,56,37,19,0), \
    SU_SNOW_RIM_TILE(0,19,37,56,74,93,111,128), \
    SU_SNOW_RIM_TILE(145,162,179,195,211,226,241,255)
typedef struct {
    float focus,radius,spread;
    int active,body,gain;
} SuSnowRim;
static inline void su_snow_rim_view(SuSnowRim *v,int focus_mm,int eye_mm,int radius_mm,int back_mm,int snow_mm,int terrace_mm,int spread){
    /* Preserve the existing bridge/control record; camera position and terrace
     * height no longer influence the response. The player is upright at focus. */
    (void)eye_mm;(void)back_mm;(void)snow_mm;(void)terrace_mm;
    v->active=radius_mm>0;v->radius=radius_mm*.001f;v->focus=focus_mm*.001f;v->spread=spread/100.f;
}
static inline int su_snow_rim_page(const SuSnowRim *v,float z,int whole){
    /* Angular response applies on either side of the player. Keep the existing
     * snow draw and its zero-strength bypass; no new visibility collection. */
    (void)whole;return v&&v->active&&v->gain>0&&v->spread>0&&isfinite(z);
}
static inline void su_snow_rim_matrix(const SuSnowRim *v,const float *world,float uv[3][4]){
    float scale=((31.f/64)/SU_SNOW_RIM_MAX_TAN)*v->spread;
    for(int c=0;c<4;c++){
        float y=world[c*4+1],z=world[c*4+2];
        if(c==3){y+=v->radius;z-=v->focus;}
        /* S/Q=.5+scale*tan(angle), T/Q=.5. Dividing by radial Y cancels
         * height/snow scaling instead of making elevated snow brighter. */
        uv[0][c]=y*.5f+z*scale;uv[1][c]=y*.5f;uv[2][c]=y;
    }
}
#endif
