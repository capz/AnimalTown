/* One retained ground-ring vertex/index allocation. Compact the index prefix
 * between frames and choose a prepared subset by count only while drawing.
 * The shader's legacy representative triangle comes from the original slot
 * order, not the compact order: preserve page selection even after culling. */
/* Keep the allocation guard in sync with GroundRingPlan. */
enum { GROUND_RING_CELLS=64*44, GROUND_RING_VERTICES=GROUND_RING_CELLS*4, GROUND_RING_INDICES=GROUND_RING_CELLS*6 };
static const DndDrawVertex *ground_ring_anchor;
const DndDrawVertex *animaltown_ground_ring_anchor(void){return ground_ring_anchor;}

static int ground_ring_quad(const uint16_t *ix,int at){
    int v=ix[at];
    if(v%4||v>=GROUND_RING_VERTICES||ix[at+1]!=v+1||ix[at+2]!=v+2||
       ix[at+3]!=v||ix[at+4]!=v+2||ix[at+5]!=v+3)return -1;
    return v;
}
int animaltown_ground_ring_update(int token,DndArray *data,int base_count,int full_count){
    Resource *r=find(token,MESH);
    if(dnd_device_active()||dnd_raw_depth()||!r||!r->dynamic||r->format!=1||r->geometry||
       r->terrain_parent||r->holds||r->commands||r->vertices!=GROUND_RING_VERTICES||
       r->bytes!=(int)(GROUND_RING_VERTICES*sizeof(DndDrawVertex)+GROUND_RING_INDICES*2)||
       base_count<0||full_count<base_count||full_count>GROUND_RING_INDICES||
       base_count%6||full_count%6||!data||data->element_size!=2||data->elements_are_references||
       (uint32_t)full_count>data->length)return -1;
    const uint16_t *ix=(const uint16_t*)data->data;
    int previous=-1;
    for(int i=0;i<full_count;i+=6){
        if(i==base_count)previous=-1;
        int v=ground_ring_quad(ix,i);
        if(v<0||v<=previous)return -1;
        previous=v;
    }
    /* Ensure the disjoint sorted partitions don't submit a cell twice. */
    for(int a=0,b=base_count;a<base_count&&b<full_count;){
        if(ix[a]==ix[b])return -1;
        if(ix[a]<ix[b])a+=6;else b+=6;
    }
    uint16_t *target=(uint16_t*)(r->data+GROUND_RING_VERTICES*sizeof(DndDrawVertex));
    if(full_count)memcpy(target,ix,(size_t)full_count*2);
    /* Index data is emitted by the CPU into GX FIFO, not fetched by GX.
     * Vertex writes keep the existing SDK flush and cache invalidation. */
    /* For the marked dynamic mesh, reuse canvas-only count/capacity fields
     * as the full and base index counts. Avoid expanding the resource table. */
    r->capacity=base_count;r->count=full_count;r->dynamic=2;
    r->indices=full_count;
    TOWN_COUNT(TOWN_MESH_UPDATES);return 1;
}
int animaltown_ground_ring_select(int token,int full){
    Resource *r=find(token,MESH);
    if(dnd_device_pass()!=1||dnd_raw_depth()||!r||r->dynamic!=2||(full!=0&&full!=1))return -1;
    int n=full?r->count:r->capacity;
    if(n==0)return -1; /* SDK treats zero indices as an unindexed mesh. */
    r->indices=n;return 1;
}

static int ground_ring_submit(Resource *r,int tex,DndDrawTexture tx,const DndDrawMaterial *material,const float *transform){
    if(r->indices==0)return 0;
    const DndDrawVertex *v=(const DndDrawVertex*)r->data;
    const uint16_t *ix=(const uint16_t*)(r->data+GROUND_RING_VERTICES*sizeof(DndDrawVertex));
    const DndDrawTexture *texture=tex?&tx:NULL;
    int count=r->indices;
    ground_ring_anchor=v;
    bool indexed=r->uniform_color?
        dnd_draw_backend_mesh(v,ix,count,r->mesh_color,texture,material,transform):
        dnd_draw_backend_mesh_colors(v,ix,count,texture,material,transform);
    ground_ring_anchor=NULL;
    if(!indexed){
        /* The SDK's expanded fallback formerly partitioned the ring into
         * 128-cell submissions (768 indices). Merge both sorted partitions in
         * original slot order and preserve each submission's legacy anchor.
         * Never reorder the fallback's per-page material lookup or include
         * culled triangles simply to align a staging span. */
        int a=0,b=r->capacity;
        for(int first=0;first<GROUND_RING_VERTICES;first+=512){
            int end=first+512,n=0;
            while(a<r->capacity||b<count){
                bool base=a<r->capacity&&(b>=count||ix[a]<ix[b]);
                int i=base?a:b;
                if(ix[i]>=end)break;
                for(int j=0;j<6;j++)staging[n++]=v[ix[i+j]];
                if(base)a+=6;else b+=6;
            }
            if(n){
                ground_ring_anchor=v+first;
                dnd_draw_backend_vertices(staging,n,0x90,texture,material,transform);
                ground_ring_anchor=NULL;
            }
        }
    }
    dnd_performance_add_triangles((uint32_t)count/3);
    return 0;
}
