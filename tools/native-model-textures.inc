/* Coarse canonical DNMD/ARAM data never changes. Detail owns independent
 * ordinary shared-cache leases, published/retired only between GX frames. */
typedef struct {DndTexture image;float density;} TownTextureDetail;
struct TownModelTextures {unsigned mask,drawn;TownTextureDetail detail[];};
static bool town_model_textures_init(DndModel *m,const unsigned char *package) {
    if(dnd_model_u32(package+112)!=0x41544d32u)return true;
    unsigned mask=dnd_model_u32(package+116);
    if(m->textures>32 || (m->textures<32 && (mask>>m->textures)) || !mask)return false;
    m->town_textures=dnd_model_alloc(sizeof(*m->town_textures)+m->textures*sizeof(TownTextureDetail),&m->bytes,m->budget);
    if(!m->town_textures)return false;
    m->town_textures->mask=mask;
    for(unsigned i=0;i<m->textures;i++){
        float density=dnd_model_f32(package+(i<8?120+i*4:152));
        m->town_textures->detail[i].density=isfinite(density)&&density>0?density:1;
    }
    return true;
}
static void town_model_texture_drop(DndModel *m,unsigned i) {
    if(!m->town_textures)return;
    DndTexture *t=&m->town_textures->detail[i].image;
    if(t->data){
        m->bytes-=(t->size+63u)&~31u;
        if(--texture_cache[t->cache].refs==0){
            dnd_model_free(texture_cache[t->cache].data,&texture_cache_bytes);
            texture_cache[t->cache].data=NULL;
        }
        memset(t,0,sizeof(*t));
        dnd_model_mark_texture_publication();
    }
}
DndTexture *animaltown_model_texture(DndModel *m,unsigned i) {
    if(m->town_textures){
        m->town_textures->drawn|=1u<<i;
        if(m->town_textures->detail[i].image.data)return &m->town_textures->detail[i].image;
    }
    return &m->texture[i];
}
int animaltown_model_texture_state(int token,float pixels,DndArray *info) {
    if(!info||info->element_size!=4||info->length!=4||dnd_device_active())return -1;
    int *out=(int*)info->data;out[0]=out[1]=out[2]=out[3]=0;
    DndModel *m=dnd_model_find(token,false);
    if(!m||!m->town_textures||!m->ready||m->residency||m->restoring)return -1;
    int next=-1;
    for(unsigned i=0;i<m->textures;i++){
        if(!(m->town_textures->mask&(1u<<i)))continue;
        DndTexture *base=&m->texture[i],*detail=&m->town_textures->detail[i].image;
        float threshold=m->town_textures->detail[i].density*.75f;
        /* Texel-footprint hysteresis is independent of geometry LOD. Hidden
         * models immediately release optional detail without any I/O. */
        if(detail->data&&pixels<threshold*.75f)town_model_texture_drop(m,i);
        if(detail->data)out[1]+=(int)((detail->size+63u)&~31u);
        else if(next<0&&pixels>threshold&&(m->town_textures->drawn&(1u<<i))){
            if(base->levels!=1||base->width>64||base->height>64||base->size!=base->width*base->height*4)continue;
            unsigned charge=(base->size*5+63u)&~31u;
            unsigned source=base->size*4+32;
            out[0]=(int)(charge+source+16*1024);out[2]=(int)charge;out[3]=(int)source;next=(int)i;
        }
    }
    return next;
}
/* Assemble directly into the shared GPU allocation. The coarse mip is already
 * resident, so it is never read again and no full-chain staging copy exists. */
static bool town_texture_acquire(DndModel *m,DndTexture *t,const unsigned char *fine,unsigned fine_bytes,const DndTexture *coarse,unsigned hash) {
    unsigned charge=(t->size+63u)&~31u;
    if(charge>m->budget||m->bytes>m->budget-charge)return false;
    const unsigned char *low=coarse->data;
    for(unsigned i=0;i<coarse->size;i++)hash=(hash^low[i])*16777619u;
    t->hash=hash;int slot=-1;
    for(int i=0;i<512;i++){
        if(!texture_cache[i].refs){if(slot<0)slot=i;}
        else if(texture_cache[i].refs!=TEXTURE_LOADING&&texture_cache[i].size==t->size&&texture_cache[i].hash==hash&&
                !memcmp(texture_cache[i].data,fine,fine_bytes)&&!memcmp((const unsigned char*)texture_cache[i].data+fine_bytes,low,coarse->size)){
            texture_cache[i].refs++;t->cache=i;t->data=texture_cache[i].data;m->bytes+=charge;return true;
        }
    }
    if(slot<0)return false;
    void *copy=dnd_model_alloc(t->size,&texture_cache_bytes,DND_MODEL_LIMIT);if(!copy)return false;
    memcpy(copy,fine,fine_bytes);memcpy((unsigned char*)copy+fine_bytes,low,coarse->size);
    texture_cache[slot].data=copy;texture_cache[slot].size=t->size;texture_cache[slot].hash=hash;
#ifdef DND_GAMECUBE_STORAGE
    DCFlushRange(copy,t->size);
#endif
    dnd_model_mark_texture_publication();texture_cache[slot].refs=1;t->cache=slot;t->data=copy;m->bytes+=charge;return true;
}
int animaltown_model_texture_apply(int token,int index,DndArray *source) {
    DndModel *m=dnd_model_find(token,false);
    if(!m||!m->town_textures||!m->ready||m->residency||m->restoring||dnd_device_active()||index<0||
       (unsigned)index>=m->textures||!(m->town_textures->mask&(1u<<index))||!(m->town_textures->drawn&(1u<<index))||
       !source||source->element_size!=1)return -1;
    DndTexture *base=&m->texture[index],*detail=&m->town_textures->detail[index].image;
    if(detail->data)return 0;
    unsigned w=base->width*2,h=base->height*2,size=base->size*5,fine_bytes=base->size*4;
    const unsigned char *p=source->data;
    if(base->levels!=1||w>128||h>128||source->length!=32+fine_bytes||
       dnd_model_u32(p)!=0x414d4950u||dnd_model_u32(p+4)!=1||dnd_model_u32(p+8)!=w||dnd_model_u32(p+12)!=h||
       dnd_model_u32(p+16)!=fine_bytes||dnd_model_u32(p+20)!=base->hash||dnd_model_u32(p+28)!=0)return -1;
    unsigned fine_hash=dnd_model_hash(p+32,fine_bytes);if(fine_hash!=dnd_model_u32(p+24))return -1;
    *detail=*base;detail->width=w;detail->height=h;detail->levels=2;detail->size=size;detail->data=NULL;detail->cache=-1;
    if(!town_texture_acquire(m,detail,p+32,fine_bytes,base,fine_hash)){memset(detail,0,sizeof(*detail));return -2;}
    return 1;
}
