/* Camera-dependent cylinder rim without normals, geometry scans or uploads.
 * GX projects existing positions onto the grazing ray at the forward horizon.
 * This is a camera-parallel Fresnel approximation local to that narrow band. */
#ifndef ANIMALTOWN_SNOW_RIM_H
#define ANIMALTOWN_SNOW_RIM_H
#include <stdint.h>
#include <math.h>
enum { SU_SNOW_BODY=227,SU_SNOW_RIM_WIDTH=32,SU_SNOW_RIM_HEIGHT=4,SU_SNOW_RIM_BYTES=128 };
#define SU_SNOW_RIM_DOT .06f
/* I8's 8x4 GX blocks: each eight-sample segment repeats in all four rows. */
#define SU_SNOW_RIM_TILE(a,b,c,d,e,f,g,h) a,b,c,d,e,f,g,h,a,b,c,d,e,f,g,h,a,b,c,d,e,f,g,h,a,b,c,d,e,f,g,h
#define SU_SNOW_RIM_PIXELS \
    SU_SNOW_RIM_TILE(255,253,252,250,248,247,245,244), \
    SU_SNOW_RIM_TILE(242,241,240,239,238,237,235,235), \
    SU_SNOW_RIM_TILE(234,233,232,231,231,230,229,229), \
    SU_SNOW_RIM_TILE(228,228,228,227,227,227,227,227)
typedef struct {
    float focus,radius,ray_y,ray_z,offset,near_z,band;
    int eye_mm,radius_mm,back_mm,snow_mm,terrace_mm,active;
} SuSnowRim;
static inline void su_snow_rim_view(SuSnowRim *v,int focus_mm,int eye_mm,int radius_mm,int back_mm,int snow_mm,int terrace_mm){
    if(radius_mm<=0||eye_mm<=snow_mm+terrace_mm||back_mm<0||snow_mm<0||terrace_mm<=0){v->active=0;return;}
    if(v->eye_mm!=eye_mm||v->radius_mm!=radius_mm||v->back_mm!=back_mm||v->snow_mm!=snow_mm||v->terrace_mm!=terrace_mm){
        float radius=radius_mm*.001f,y=radius+eye_mm*.001f,z=back_mm*.001f;
        float distance=sqrtf(y*y+z*z),direction=atan2f(z,y),low=radius+snow_mm*.001f,high=low+terrace_mm*.001f;
        float a=direction-acosf(low/distance),b=direction-acosf(high/distance);
        float ay=low*cosf(a),az=low*sinf(a),by=high*cosf(b),bz=high*sinf(b);
        float dy=by-ay,dz=bz-az,length=sqrtf(dy*dy+dz*dz);
        /* One grazing plane meets BOTH supported terrace horizons. Intermediate
         * ramp heights interpolate; no page needs elevation collection. */
        v->radius=radius;v->ray_y=-dz/length;v->ray_z=dy/length;
        v->offset=-(v->ray_y*ay+v->ray_z*az);
        v->band=radius*SU_SNOW_RIM_DOT*fminf(-v->ray_y*sinf(a)+v->ray_z*cosf(a),-v->ray_y*sinf(b)+v->ray_z*cosf(b));
        v->near_z=radius*b+radius*SU_SNOW_RIM_DOT+1;
        v->eye_mm=eye_mm;v->radius_mm=radius_mm;v->back_mm=back_mm;v->snow_mm=snow_mm;v->terrace_mm=terrace_mm;
    }
    v->focus=focus_mm*.001f;v->active=1;
}
static inline int su_snow_rim_page(const SuSnowRim *v,float z,int whole){
    /* Reuse the page already identified for shadows. No vertex/bounds pass.
     * The diagnostic ground ring spans the view, so it cannot use page rejection. */
    return v&&v->active&&isfinite(z)&&(whole||floorf(z/8)*8<=v->focus+v->near_z);
}
static inline void su_snow_rim_matrix(const SuSnowRim *v,const float *world,float uv[3][4]){
    float scale=(31.f/32)/v->band;
    for(int c=0;c<4;c++){
        float y=world[c*4+1],z=world[c*4+2];
        if(c==3){y+=v->radius;z-=v->focus;}
        uv[0][c]=(v->ray_y*y+v->ray_z*z)*scale;
        uv[1][c]=uv[2][c]=0;
    }
    uv[0][3]+=v->offset*scale+.5f/32;uv[1][3]=.5f;
}
#endif
