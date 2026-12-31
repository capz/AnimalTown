/* Candidate file loader for the cooker's one-atlas, unanimated building
 * parts. It uses the SDK's existing model handle, executor, parser, shared
 * texture leases and cancellation path. No new per-slot storage. */
typedef struct { const char *name; unsigned length,hash; } TownStaticAsset;
static const TownStaticAsset town_static_assets[] = {
#include "native-static-assets.inc"
};
typedef struct {
    unsigned char metadata[640]; /* Directory, small sections and alignment gaps. */
    unsigned mesh,mesh_bytes,atlas,atlas_bytes;
    unsigned char *pixels;
    unsigned expected;
} TownStaticLoad;

/* Consult the debug setting only in dnd_model_begin. Pending reads and
 * published models keep the representation they already own. */
static atomic_uint town_static_enabled=1;
void animaltown_static_buildings_enabled(int enabled){
    atomic_store_explicit(&town_static_enabled,enabled!=0,memory_order_relaxed);
}
static const TownStaticAsset *town_static_asset(const DndString *path){
    if(!path||!atomic_load_explicit(&town_static_enabled,memory_order_relaxed))return NULL;
    unsigned start=path->length;
    while(start&&path->chars[start-1]!='/')start--;
    unsigned n=path->length-start;
    for(unsigned i=0;i<sizeof(town_static_assets)/sizeof(*town_static_assets);i++){
        const TownStaticAsset *asset=&town_static_assets[i];
        unsigned j=0;
        while(j<n&&asset->name[j]&&path->chars[start+j]==(unsigned char)asset->name[j])j++;
        if(j==n&&!asset->name[j])return asset;
    }
    return NULL;
}

/* The SDK reserves staged for restoration, which disallows an open file.
 * All exits release this private owner before dropping the file token. */
static TownStaticLoad *town_static_load(const DndModel *m){
    return m->file&&m->residency_disabled?(TownStaticLoad*)m->staged:NULL;
}
static void town_static_cleanup(DndModel *m){
    TownStaticLoad *s=town_static_load(m);
    if(!s)return;
    dnd_model_free(s->pixels,&texture_cache_bytes);
    dnd_model_free(s,&m->bytes);
    m->staged=NULL;
}
static bool town_static_begin(DndModel *m,const TownStaticAsset *asset){
    if(asset->length!=m->length||m->length>256*1024)return false;
    TownStaticLoad *s=dnd_model_alloc(sizeof(*s),&m->bytes,m->budget);
    if(!s)return false;
    s->expected=asset->hash;
    m->hash=2166136261u;
    m->staged=(unsigned char*)s;
    m->residency_disabled=true;
    return true;
}

/* Validate all bounds before allocating either GX destination. No texture
 * trailers, skins, animation or optional villager metadata in this cohort. */
static bool town_static_directory(DndModel *m,TownStaticLoad *s){
    const unsigned char *p=s->metadata;
    unsigned version=dnd_model_u32(p+4);
    if(dnd_model_u32(p)!=0x444e444du||(version!=1&&version!=2&&version!=3)||
       dnd_model_u32(p+8)!=m->length||dnd_model_u32(p+12)!=6||
       dnd_model_u32(p+112)==0x41544d33u)return false;
    unsigned end=160;
    for(unsigned i=0;i<6;i++){
        const unsigned char *d=p+16+16*i;
        unsigned off=dnd_model_u32(d+4),size=dnd_model_u32(d+8);
        if(dnd_model_u32(d)!=i+1||(off&31)||off<end||off>m->length||
           size<4||size>m->length-off)return false;
        end=off+size;
        if(i==1){s->mesh=off;s->mesh_bytes=size;}
        if(i==3){
            if(size!=4&&(size<=32||size>32+64*64*5))return false;
            s->atlas=off+(size==4?4:32);s->atlas_bytes=end-s->atlas;
        }
        if(i>=4&&size!=4)return false;
    }
    if(m->length!=((end+31u)&~31u)||
       m->length-s->mesh_bytes-s->atlas_bytes>sizeof(s->metadata))return false;
    m->package=dnd_model_alloc_uninitialized(s->mesh_bytes,&m->bytes,m->budget);
    if(!m->package)return false;
    if(s->atlas_bytes){
        /* Reserve the logical charge while validating descriptors. The SDK
         * applies it normally at texture_acquire. A cache hit frees this
         * pending owner, a miss adopts it without copying a second atlas. */
        unsigned charge=(s->atlas_bytes+63u)&~31u;
        if(charge>m->budget-m->bytes)return false;
        s->pixels=dnd_model_alloc_uninitialized(s->atlas_bytes,&texture_cache_bytes,DND_MODEL_LIMIT);
        if(!s->pixels)return false;
        m->budget-=charge;
    }
    return true;
}

/* Five monotonic spans. Never form a pointer outside its actual allocation,
 * even for zero-byte atlases. Full-package FNV includes every padding byte. */
static unsigned char *town_static_span(DndModel *m,TownStaticLoad *s,unsigned pos,unsigned *size){
    if(pos<s->mesh){*size=s->mesh-pos;return s->metadata+pos;}
    if(pos<s->mesh+s->mesh_bytes){*size=s->mesh+s->mesh_bytes-pos;return m->package+(pos-s->mesh);}
    if(pos<s->atlas){*size=s->atlas-pos;return s->metadata+(pos-s->mesh_bytes);}
    if(pos<s->atlas+s->atlas_bytes){*size=s->atlas+s->atlas_bytes-pos;return s->pixels+(pos-s->atlas);}
    *size=m->length-pos;
    return s->metadata+(pos-s->mesh_bytes-s->atlas_bytes);
}
static unsigned town_static_hash(unsigned hash,const unsigned char *p,unsigned size){
    while(size--)hash=(hash^*p++)*16777619u;
    return hash;
}
static bool town_static_section(DndModel *m,TownStaticLoad *s,unsigned i,unsigned off,
                                unsigned length,unsigned expected,const unsigned char **data,unsigned *bytes){
    unsigned available;
    const unsigned char *p=town_static_span(m,s,off,&available);
    unsigned pixels=i==3?s->atlas_bytes:0;
    if(pixels>length||length-pixels>available)return false;
    unsigned count=dnd_model_u32(p);
    if((i==3&&count!=(pixels?1u:0u))||(i>=4&&count))return false;
    unsigned hash=dnd_model_hash(p,length-pixels);
    if(town_static_hash(hash,s->pixels,pixels)!=expected)return false;
    *data=p;*bytes=length-pixels;
    return true;
}

static bool validate(DndModel *m,unsigned char *package,bool restoring);
extern int animaltown_model_read_page(int token,void *page,int count);
/* Reuse the storage reader's single aligned stack page. Only the fd and page
 * cross the executor boundary. Keep this frame separate from the parser. */
static __attribute__((noinline)) int town_static_read(DndModel *m,TownStaticLoad *s){
    _Alignas(32) unsigned char page[4096];
    unsigned n=m->length-m->position;
    if(n>sizeof(page))n=sizeof(page);
    int got=animaltown_model_read_page(m->file,page,(int)n);
    if(got<=0||(unsigned)got>n)return -1;
    m->hash=town_static_hash(m->hash,page,(unsigned)got);
    unsigned used=0;
    while(used<(unsigned)got){
        unsigned size;
        unsigned char *destination;
        if(m->position<160){size=160-m->position;destination=s->metadata+m->position;}
        else destination=town_static_span(m,s,m->position,&size);
        if(size>(unsigned)got-used)size=(unsigned)got-used;
        if(!size)return -1;
        memcpy(destination,page+used,size);
        used+=size;m->position+=size;
        if(m->position==160&&!town_static_directory(m,s))return -1;
    }
    return m->position==m->length;
}
static int town_static_step(DndModel *m,TownStaticLoad *s){
    int result=town_static_read(m,s);
    if(!result)return 0;
    if(result>0&&(m->hash!=s->expected||!validate(m,s->metadata,false)))result=-1;
    /* A failed step is terminal. A second step cannot retry using a partially
     * validated directory. Model disposal still owns all parsed descriptors. */
    town_static_cleanup(m);
    int file=m->file;m->file=0;
    dnd_fs_close(file);
    int slot=town_building_slot(m);
    if(result<0||slot<0)return -1;
    town_retained_buildings[slot]=m->token;
    m->ready=true;
    return 1;
}
