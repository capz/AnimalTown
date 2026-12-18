/* Host fixture for the exact include used by the pinned SDK overlay. */
#include <assert.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

typedef struct { int cell; } DndDrawVertex;
typedef struct { int unused; } DndDrawTexture;
typedef struct { int unused; } DndDrawMaterial;
typedef struct { unsigned length,element_size; bool elements_are_references; void *data; } DndArray;
typedef struct {
    unsigned char *data;
    int dynamic,format,geometry,terrain_parent,holds,vertices,bytes,indices,count,capacity;
    void *commands;
    bool uniform_color;
    uint32_t mesh_color;
} Resource;
enum { MESH=3 };
static Resource ring;
static DndDrawVertex staging[768];
static int frame,raw,updates,triangles,seen_count,direct_calls,anchor_cell;
static bool support_indexed=true;
static Resource *find(int token,int kind){return token==7&&kind==MESH?&ring:NULL;}
static int dnd_device_active(void){return frame;}
static int dnd_device_pass(void){return frame?1:0;}
static int dnd_raw_depth(void){return raw;}
#define TOWN_MESH_UPDATES 0
#define TOWN_COUNT(x) do { assert((x)==TOWN_MESH_UPDATES);updates++; } while(0)
static void dnd_performance_add_triangles(uint32_t n){triangles+=(int)n;}
const DndDrawVertex *animaltown_ground_ring_anchor(void);
static bool dnd_draw_backend_mesh(const DndDrawVertex *v,const uint16_t *ix,int n,
    uint32_t color,const DndDrawTexture *t,const DndDrawMaterial *m,const float *world){
    (void)color;(void)t;(void)m;(void)world;
    assert(animaltown_ground_ring_anchor()==v);
    if(!support_indexed)return false;
    seen_count=n;anchor_cell=v[0].cell;
    for(int i=0;i<n;i+=6)assert(ix[i]%4==0);
    return true;
}
static bool dnd_draw_backend_mesh_colors(const DndDrawVertex *v,const uint16_t *ix,int n,
    const DndDrawTexture *t,const DndDrawMaterial *m,const float *world){
    return dnd_draw_backend_mesh(v,ix,n,0,t,m,world);
}
static void dnd_draw_backend_vertices(const DndDrawVertex *v,int n,int primitive,
    const DndDrawTexture *t,const DndDrawMaterial *m,const float *world){
    (void)t;(void)m;(void)world;
    assert(primitive==0x90&&n<=768&&n%6==0);
    assert(animaltown_ground_ring_anchor()!=NULL);
    int anchor=animaltown_ground_ring_anchor()->cell;
    assert(anchor%128==0);
    for(int i=0;i<n;i++)assert(v[i].cell>=anchor&&v[i].cell<anchor+128);
    seen_count+=n;direct_calls++;
}
#include "native-ground-ring.inc"

static void quad(uint16_t *ix,int at,int cell){
    int v=cell*4;
    ix[at]=(uint16_t)v;ix[at+1]=(uint16_t)(v+1);ix[at+2]=(uint16_t)(v+2);
    ix[at+3]=(uint16_t)v;ix[at+4]=(uint16_t)(v+2);ix[at+5]=(uint16_t)(v+3);
}
int main(void){
    ring.vertices=GROUND_RING_VERTICES;ring.format=1;ring.dynamic=1;
    ring.bytes=GROUND_RING_VERTICES*sizeof(DndDrawVertex)+GROUND_RING_INDICES*2;
    ring.data=calloc(1,(size_t)ring.bytes);assert(ring.data);
    DndDrawVertex *vertices=(DndDrawVertex*)ring.data;
    for(int i=0;i<GROUND_RING_VERTICES;i++)vertices[i].cell=i/4;
    uint16_t list[24];DndArray arr={24,2,false,list};
    quad(list,0,1);quad(list,6,129);quad(list,12,0);quad(list,18,130);
    assert(animaltown_ground_ring_update(7,&arr,12,24)==1);
    assert(updates==1&&ring.capacity==12&&ring.count==24);
    assert(animaltown_ground_ring_select(7,0)<0);
    frame=1;
    assert(animaltown_ground_ring_update(7,&arr,12,24)<0&&updates==1);
    assert(animaltown_ground_ring_select(7,0)==1&&ring.indices==12);
    DndDrawTexture tx={0};DndDrawMaterial mat={0};
    assert(ground_ring_submit(&ring,0,tx,&mat,NULL)==0);
    assert(triangles==4&&seen_count==12&&anchor_cell==0&&!animaltown_ground_ring_anchor());
    assert(animaltown_ground_ring_select(7,1)==1&&ring.indices==24);
    support_indexed=false;seen_count=0;direct_calls=0;
    assert(ground_ring_submit(&ring,0,tx,&mat,NULL)==0);
    assert(triangles==12&&seen_count==24&&direct_calls==2&&!animaltown_ground_ring_anchor());
    assert(animaltown_ground_ring_select(7,0)==1);
    seen_count=0;direct_calls=0;
    assert(ground_ring_submit(&ring,0,tx,&mat,NULL)==0);
    assert(triangles==16&&seen_count==12&&direct_calls==2&&!animaltown_ground_ring_anchor());
    raw=1;assert(animaltown_ground_ring_select(7,1)<0);raw=0;frame=0;
    quad(list,12,1); /* overlap */
    assert(animaltown_ground_ring_update(7,&arr,12,24)<0&&updates==1&&ring.count==24);
    quad(list,12,0);list[5]=77; /* malformed winding */
    assert(animaltown_ground_ring_update(7,&arr,12,24)<0&&updates==1);
    quad(list,0,1);
    assert(animaltown_ground_ring_update(7,&arr,0,0)==1&&updates==2);
    frame=1;
    assert(animaltown_ground_ring_select(7,1)<0&&animaltown_ground_ring_select(7,0)<0);
    seen_count=0;assert(ground_ring_submit(&ring,0,tx,&mat,NULL)==0&&!seen_count);
    free(ring.data);
    return 0;
}
