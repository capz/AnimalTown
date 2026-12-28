/* The immutable model/ARAM package owns the 32px base. Extra cache leases
 * hold 64+32 and 128+64+32 GX chains, never a second model or instance. */
struct TownModelTextures {
    DndTexture mid,high;
    unsigned mid_hash,high_hash,wanted;
    int first_frame;
    /* RetainSelected discards the original package before CreateInstance.
     * Keep only the approved RGBA values alongside the shared atlas leases. */
    unsigned palette[7];
};
_Static_assert(sizeof(struct TownModelTextures)<=160,"Update ModelMemoryPlan descriptor allowance");
static void town_read_palette(DndModel *m,const unsigned char *p) {
    unsigned off=dnd_model_u32(p+100),len=dnd_model_u32(p+104);
    if(off>m->length||len>m->length-off)return;
    unsigned end=(off+len+31u)&~31u;
    if(end>m->length||(m->length-end!=128&&m->length-end!=224))return;
    p+=m->length-128;
    if(dnd_model_u32(p)!=0x544e5431u||dnd_model_hash(p,124)!=dnd_model_u32(p+124))return;
    for(int i=0;i<7;i++)m->town_textures->palette[i]=dnd_model_u32(p+4+16*i);
}
static bool town_model_textures_init(DndModel *m,const unsigned char *package) {
    if(dnd_model_u32(package+112)!=0x41544d33u)return true;
    if(m->textures!=1)return false;
    m->town_textures=dnd_model_alloc(sizeof(*m->town_textures),&m->bytes,m->budget);
    if(!m->town_textures)return false;
    town_read_palette(m,package);
    m->town_textures->mid_hash=dnd_model_u32(package+116);
    m->town_textures->high_hash=dnd_model_u32(package+120);
    return true;
}
static unsigned town_detail_charge(const DndTexture *t) {
    return t->data?(t->size+63u)&~31u:0;
}
static void town_detail_release(DndModel *m,DndTexture *t) {
    if(!t->data)return;
    m->bytes-=town_detail_charge(t);
    if(--texture_cache[t->cache].refs==0){
        dnd_model_free(texture_cache[t->cache].data,&texture_cache_bytes);
        texture_cache[t->cache].data=NULL;
    }
    memset(t,0,sizeof(*t));
    dnd_model_mark_texture_publication();
}
static void town_model_texture_drop(DndModel *m) {
    struct TownModelTextures *d=m->town_textures;
    if(!d)return;
    town_detail_release(m,&d->high);
    town_detail_release(m,&d->mid);
    d->first_frame=0;d->wanted=0;
}
int animaltown_villager_tint;
static unsigned town_model_u16(const unsigned char *p){return (unsigned)p[0]*256u+p[1];}
/* EyeRecord.Valid is also applied by the managed consumer. Check the same
 * bounded v1 contract here before exposing bytes from a native package. */
static bool town_model_eye_valid(const unsigned char *p,unsigned nodes){
    if(dnd_model_u32(p)!=0x41544559u||p[4]!=1||p[5]>=22||
       !p[6]||p[6]>22||p[7]>1||dnd_model_hash(p,92)!=dnd_model_u32(p+92))return false;
    unsigned seen=0;
    for(unsigned i=0;i<p[6];i++){
        unsigned id=p[8+i];
        if(id>=22||(seen&(1u<<id)))return false;
        seen|=1u<<id;
    }
    if(town_model_u16(p+30)>=nodes||p[34]>100||
       (p[34]&&town_model_u16(p+32)>=nodes))return false;
    for(unsigned at=36;at<=44;at+=8){
        int depth=(int)town_model_u16(p+at+4);if(depth>=32768)depth-=65536;
        unsigned radius=town_model_u16(p+at+6);
        if(town_model_u16(p+at)>500||town_model_u16(p+at+2)>1000||
           depth< -500||depth>500||!radius||radius>250)return false;
    }
    unsigned width=town_model_u16(p+56),height=town_model_u16(p+58);
    return width>0&&width<=300&&height>0&&height<=300;
}
/* TNT1 matches DolphinDotNet 499c298b/source/model.c and TexelDolphin's
 * ExportJob.ValidateTints: seven RGB/strength/label slots, reserved zeroes,
 * then FNV-1a32. It contains alternatives, never an active/default selection;
 * Original remains the authored material unless a caller selects a tint. */
static bool town_model_tints_valid(const unsigned char *p){
    if(dnd_model_u32(p)!=0x544e5431u||dnd_model_hash(p,124)!=dnd_model_u32(p+124))return false;
    for(unsigned i=4;i<116;i+=16){
        unsigned color=dnd_model_u32(p+i);bool padding=false;
        if(color&&(!(color&255)||!p[i+4]))return false;
        for(unsigned j=i+4;j<i+16;j++){
            if(!p[j])padding=true;
            else if(!color||padding||p[j]<32||p[j]>126)return false;
        }
    }
    for(unsigned i=116;i<124;i++)if(p[i])return false;
    return true;
}
/* AnimalTown pins the original layout (sdk_model_policy.py). ATEY follows
 * the last aligned section and may be followed by TNT1. Never search inside
 * animation bytes or a retained geometry-only allocation for either record. */
int animaltown_model_eyes(int token,DndArray *data) {
    DndModel *m=dnd_model_find(token,false);
    if(!m||!m->ready||!m->package||town_building_retained(m)||!data||data->element_size!=1||
       data->length!=96||data->elements_are_references)return 0;
    const unsigned char *p=m->package;
    if(m->length<160+96||dnd_model_u32(p)!=0x444e444du||
       (dnd_model_u32(p+4)!=1&&dnd_model_u32(p+4)!=2)||
       dnd_model_u32(p+8)!=m->length||dnd_model_u32(p+12)!=6||
       dnd_model_u32(p+96)!=6)return 0;
    unsigned last=dnd_model_u32(p+100),size=dnd_model_u32(p+104);
    if(last<160||(last&31)||size<4||last>m->length-96||size>m->length-96-last)return 0;
    unsigned end=last+size;
    unsigned offset=(end+31u)&~31u;
    if(offset>m->length)return 0;
    unsigned trailer=m->length-offset;
    if((trailer!=96&&trailer!=224)||!town_model_eye_valid(p+offset,m->nodes)||
       (trailer==224&&!town_model_tints_valid(p+offset+96)))return 0;
    memcpy(data->data,p+offset,96);
    return 1;
}
/* Backport the approved-instance tint to AnimalTown's pinned runtime. The
 * offline manifest is only a lookup aid. Match the actual resident model
 * and its signed-off slot before publishing an instance color. */
int animaltown_model_tint(int token,int slot,unsigned rgba) {
    DndInstance *in=dnd_instance_find(token);
    if(!in||dnd_device_active()||dnd_model_frame_active)return 0;
    DndModel *m=in->model;
    if(!slot){in->town_tint=0;return 1;}
    in->town_tint=0;
    if(slot<1||slot>7||!m->ready||!(rgba&255)||!m->town_textures||
       m->town_textures->palette[slot-1]!=rgba)return 0;
    in->town_tint=rgba;
    return 1;
}

DndTexture *animaltown_model_texture(DndInstance *in,unsigned i) {
    DndModel *m=in->model;
    struct TownModelTextures *d=m->town_textures;
    if(d){
        /* An existing instance may already have the high chain. Keep every
         * mesh of a new instance on the base through its first present. */
        if(!d->first_frame||!in->town_first_frame){
            in->town_first_frame=dnd_device_fence_insert();
            if(!d->first_frame)d->first_frame=in->town_first_frame;
        }
        if(!dnd_device_fence_completed(in->town_first_frame)||!dnd_device_fence_completed(d->first_frame))
            return &m->texture[i];
        if(d->wanted>=128&&d->high.data)return &d->high;
        if(d->wanted>=64&&d->mid.data)return &d->mid;
    }
    return &m->texture[i];
}
int animaltown_model_texture_state(int token,float target,DndArray *info) {
    if(!info||info->element_size!=4||info->length!=4||dnd_device_active())return -1;
    int *out=(int*)info->data;out[0]=out[1]=out[2]=out[3]=0;
    DndModel *m=dnd_model_find(token,false);
    if(!m||!m->town_textures||!m->ready||m->residency||m->restoring)return -1;
    struct TownModelTextures *d=m->town_textures;
    DndTexture *base=&m->texture[0];
    if(target<=0||base->width!=32||base->height!=32||base->levels!=1||
       base->size!=(base->format==14?512u:4096u)){
        town_model_texture_drop(m);return -1;
    }
    d->wanted=target>=128?128:target>=64?64:32;
    if(d->wanted<128)town_detail_release(m,&d->high);
    if(d->wanted<64)town_detail_release(m,&d->mid);
    out[1]=(int)(town_detail_charge(&d->mid)+town_detail_charge(&d->high));
    if(!d->first_frame||!dnd_device_fence_completed(d->first_frame)||d->wanted==32||d->high.data||(d->wanted==64&&d->mid.data))return -1;
    int edge=d->mid.data?128:64;
    int source=m->texture[0].format==14?edge*edge/2:edge*edge*4;
    int charge=source+(int)(d->mid.data?d->mid.size:m->texture[0].size)+32;
    out[0]=charge+source+16*1024;out[2]=charge;out[3]=source;
    return edge;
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
int animaltown_model_texture_apply(int token,int edge,DndArray *source) {
    DndModel *m=dnd_model_find(token,false);
    if(!m||!m->town_textures||!m->ready||m->residency||m->restoring||dnd_device_active()||
       (edge!=64&&edge!=128)||!source||source->element_size!=1)return -1;
    struct TownModelTextures *d=m->town_textures;
    DndTexture *base=edge==64?&m->texture[0]:&d->mid;
    DndTexture *detail=edge==64?&d->mid:&d->high;
    if(detail->data)return 0;
    unsigned w=(unsigned)edge,bytes=base->format==14?w*w/2:w*w*4;
    unsigned required=m->texture[0].size*(edge==64?1u:5u);
    if(!dnd_device_fence_completed(d->first_frame)||d->wanted<w||!base->data||base->width!=w/2||base->height!=w/2||
       source->length!=bytes||base->size!=required)return -1;
    unsigned hash=dnd_model_hash(source->data,bytes);
    if(hash!=(edge==64?d->mid_hash:d->high_hash))return -1;
    *detail=*base;detail->width=w;detail->height=w;detail->levels=base->levels+1;
    detail->size=bytes+base->size;detail->data=NULL;detail->cache=-1;
    if(!town_texture_acquire(m,detail,source->data,bytes,base,hash)){memset(detail,0,sizeof(*detail));return -2;}
    /* The published chain now owns its own copy of both lower mips. */
    if(edge==128)town_detail_release(m,&d->mid);
    return 1;
}
