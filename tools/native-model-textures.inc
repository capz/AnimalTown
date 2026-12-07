/* Coarse canonical DNMD/ARAM data never changes. Detail owns independent
 * ordinary shared-cache leases, published/retired only between GX frames. */
typedef struct {DndTexture image;float density;} TownTextureDetail;
struct TownModelTextures {unsigned mask,drawn;TownTextureDetail detail[];};
static bool town_model_textures_init(DndModel *m,const unsigned char *package) {
    if(dnd_model_u32(package+112)!=0x41544d31u)return true;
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
    if(!info||info->element_size!=4||info->length!=3||dnd_device_active())return -1;
    int *out=(int*)info->data;out[0]=out[1]=out[2]=0;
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
            out[0]=(int)(charge*2+16*1024);out[2]=(int)charge;next=(int)i;
        }
    }
    return next;
}
static unsigned town_texture_le32(const unsigned char *p){return (unsigned)p[0]|(unsigned)p[1]<<8|(unsigned)p[2]<<16|(unsigned)p[3]<<24;}
int animaltown_model_texture_apply(int token,int index,DndArray *source) {
    DndModel *m=dnd_model_find(token,false);
    if(!m||!m->town_textures||!m->ready||m->residency||m->restoring||dnd_device_active()||index<0||
       (unsigned)index>=m->textures||!(m->town_textures->mask&(1u<<index))||!(m->town_textures->drawn&(1u<<index))||
       !source||source->element_size!=1)return -1;
    DndTexture *base=&m->texture[index],*detail=&m->town_textures->detail[index].image;
    if(detail->data)return 0;
    unsigned w=base->width*2,h=base->height*2,size=base->size*5;
    const unsigned char *p=source->data;
    if(base->levels!=1||w>128||h>128||source->length!=32+size||
       town_texture_le32(p)!=0x58544e44u||town_texture_le32(p+4)!=2||town_texture_le32(p+8)!=6||
       town_texture_le32(p+12)!=w||town_texture_le32(p+16)!=h||town_texture_le32(p+20)!=size||
       town_texture_le32(p+24)!=2||town_texture_le32(p+28)!=0||
       memcmp(p+32+w*h*4,base->data,base->size))return -1;
    *detail=*base;detail->width=w;detail->height=h;detail->levels=2;detail->size=size;detail->data=NULL;detail->cache=-1;
    if(!texture_acquire(m,detail,p+32)){memset(detail,0,sizeof(*detail));return -2;}
    return 1;
}
