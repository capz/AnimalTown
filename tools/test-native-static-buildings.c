/* Compile against the staged SDK and exercise every eligible cooked part.
 * Real file-load state machine, short reads and deterministic failure points. */
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/types.h>
static unsigned fail_at,allocations;
/* Keep the accounting entirely in the host fixture. model.c also frees
 * ordinary calloc allocations, so match only the aligned model blocks. */
static struct {void *pointer;size_t bytes;} blocks[8192];
static unsigned block_count,live_bytes,peak_bytes;
static void *allocate_aligned(size_t alignment,size_t size){
    if(++allocations==fail_at)return NULL;
    void *p=aligned_alloc(alignment,size);
    if(p){
        assert(block_count<sizeof(blocks)/sizeof(blocks[0]));
        blocks[block_count].pointer=p;
        blocks[block_count++].bytes=size;
        live_bytes+=size;
        if(live_bytes>peak_bytes)peak_bytes=live_bytes;
    }
    return p;
}
static void release_block(void *p){
    for(unsigned i=0;i<block_count;i++)if(blocks[i].pointer==p){
        live_bytes-=blocks[i].bytes;
        blocks[i]=blocks[--block_count];
        break;
    }
    free(p);
}
#define aligned_alloc allocate_aligned
#define free release_block
#include "model.c"
#undef free
#undef aligned_alloc

static unsigned char *source;
static unsigned length,position,max_read=4096,fail_read,reads;
static bool opened;
bool dnd_device_active(void){return false;}
int dnd_fs_open(DndString *path,int mode,int access,int share){
    assert(!opened&&path&&mode==3&&access==1&&share==1);
    opened=true;position=reads=0;return 7;
}
int64_t dnd_fs_length_native(int file){assert(opened&&file==7);return length;}
void dnd_fs_close(int file){assert(opened&&file==7);opened=false;}
int animaltown_model_read_native(int file,void *data,int count){
    assert(opened&&file==7&&count>0&&count<=4096&&(unsigned)count<=length-position);
    if(++reads==fail_read){errno=EIO;return -1;}
    unsigned n=(unsigned)count;if(n>max_read)n=max_read;
    memcpy(data,source+position,n);position+=n;return (int)n;
}
/* Exercise the exact staged storage entry on both executors. */
typedef struct {int fd,access;} FileHandle;
static atomic_uint asset_io_busy;
static bool detach=true,detached,interrupt_once,begin_failure;
static unsigned io_failures;
static void storage_barrier(void){assert(!detached&&!atomic_load(&asset_io_busy));}
static FileHandle *handle(int token){
    static FileHandle file={7,1};
    assert(opened&&token==7&&!detached);return &file;
}
static void fail(int error,const char *message){
    assert(error==EIO&&message&&!detached&&!atomic_load(&asset_io_busy));io_failures++;
}
static int animaltown_model_io_can_detach(void){return detach;}
static int dnd_async_native_begin(void){
    assert(!detached&&atomic_load(&asset_io_busy));
    if(begin_failure)return -1;
    detached=true;return 1;
}
static void dnd_async_native_end(int context){
    assert(detached&&context==1&&atomic_load(&asset_io_busy));
    detached=false;errno=ERANGE;
}
static ssize_t page_read(int file,void *data,size_t count){
    assert(!((uintptr_t)data&31u)&&detached==detach&&atomic_load(&asset_io_busy)==detach);
    if(interrupt_once){interrupt_once=false;errno=EINTR;return -1;}
    return animaltown_model_read_native(file,data,(int)count);
}
#define read page_read
#include "native-static-page.inc"
#undef read

static void clean(void){
    assert(!detached&&!atomic_load(&asset_io_busy));
    assert(!opened&&!dnd_model_live_handles()&&!texture_cache_bytes&&!block_count&&!live_bytes);
    for(int i=0;i<512;i++)assert(!texture_cache[i].refs);
    peak_bytes=0;
    allocations=fail_at=fail_read=0;
}
static int begin_budget(const char *name,int budget){
    char path[128];int n=snprintf(path,sizeof(path),"sd:/Games/AnimalTown/%s",name);
    assert(n>0&&n<(int)sizeof(path));
    DndString *value=calloc(1,sizeof(*value)+2*n);assert(value);
    value->length=n;for(int j=0;j<n;j++)value->chars[j]=(unsigned char)path[j];
    int token=dnd_model_begin(value,budget);free(value);return token;
}
static int begin(const char *name){return begin_budget(name,256*1024);}
static int finish(int token){
    if(!token)return -1;
    int result=0;
    while(!result){
        assert(!dnd_model_stat(token,0));
        result=dnd_model_step(token);
    }
    return result;
}
static void release(int token){
    if(token)assert(!dnd_model_dispose(token));
    clean();
}
static unsigned load_peak(const char *name,int direct){
    int token=begin(name);assert(token);
    DndModel *m=dnd_model_find(token,false);
    assert((town_static_load(m)!=NULL)==direct);
    DndArray *probe=calloc(1,sizeof(*probe)+1);assert(probe);probe->length=probe->element_size=1;
    assert(dnd_model_copy(token,0,probe,1,1)==-1&&dnd_model_copy(token,0,probe,1,0)==-1);
    assert(dnd_model_restore_begin(token)==-1);
    assert(finish(token)==1&&!opened&&position==length&&m->ready&&!m->staged);
    assert(town_building_retained(m)==direct&&m->hash==dnd_model_hash(source,length));
    assert(m->budget==256*1024&&m->length==length);
    assert(animaltown_building_retain(token)==1&&m->residency_disabled);
    assert(dnd_model_stat(token,9)==1&&dnd_model_unload(token)==-1);
    assert(dnd_model_copy(token,0,probe,1,0)==-1&&dnd_model_copy(token,0,probe,1,1)==-1);free(probe);
    int in=dnd_model_instance(token,16*1024);assert(in);
    unsigned peak=peak_bytes;
    assert(!dnd_model_dispose(token)&&!dnd_model_instance_dispose(in));clean();
    return peak;
}
static void toggle_pending(const char *name){
    /* Default on. Only an eligible filename may select the new loader. */
    int ordinary=begin("ordinary.dndmodel");
    assert(ordinary&&!town_static_load(dnd_model_find(ordinary,false)));release(ordinary);
    max_read=127;
    int direct=begin(name);assert(direct);
    DndModel *a=dnd_model_find(direct,false);
    assert(town_static_load(a)&&!dnd_model_step(direct)&&!dnd_model_step(direct));
    animaltown_static_buildings_enabled(0);
    assert(finish(direct)==1&&town_building_retained(a));
    unsigned char *geometry=a->package;
    unsigned cache=texture_cache_bytes;
    int legacy=begin(name);assert(legacy);
    DndModel *b=dnd_model_find(legacy,false);
    assert(!town_static_load(b)&&!dnd_model_step(legacy));
    animaltown_static_buildings_enabled(1);
    assert(finish(legacy)==1&&!town_building_retained(b)&&!b->residency_disabled);
    assert(!memcmp(b->package,source,length)&&animaltown_building_retain(legacy)==1);
    animaltown_static_buildings_enabled(0);
    assert(a->package==geometry&&a->bytes==b->bytes&&texture_cache_bytes==cache);
    assert(town_building_retained(a)&&town_building_retained(b));
    assert(dnd_model_unload(direct)==-1&&dnd_model_unload(legacy)==-1);
    int in=dnd_model_instance(direct,16*1024);assert(in);
    assert(!dnd_model_dispose(direct)&&!dnd_model_dispose(legacy));
    animaltown_static_buildings_enabled(1);
    assert(dnd_instance_find(in)->model->package==geometry&&!dnd_model_instance_dispose(in));
    max_read=4096;clean();
}
static void compare(const char *name){
    max_read=127;detach=false;interrupt_once=true;
    int token=begin(name);assert(finish(token)==1);
    assert(!interrupt_once);max_read=4096;detach=true;
    DndModel *a=dnd_model_find(token,false);
    unsigned cache=texture_cache_bytes;
    int other=dnd_model_begin_data(source,length,256*1024);
    assert(other&&animaltown_building_retain(other)==1);
    DndModel *b=dnd_model_find(other,false);
    assert(a->bytes==b->bytes&&a->hash==b->hash&&a->meshes==b->meshes);
    assert(a->nodes==b->nodes&&!memcmp(a->node,b->node,a->nodes*sizeof(DndNode)));
    assert(a->materials==b->materials&&!memcmp(a->material,b->material,a->materials*sizeof(DndMaterial)));
    assert(a->textures==b->textures&&texture_cache_bytes==cache);
    if(a->textures)assert(!memcmp(a->texture,b->texture,a->textures*sizeof(DndTexture)));
    unsigned size=dnd_model_u32(source+40);
    assert(!memcmp(a->package,b->package,size));
    for(unsigned i=0;i<a->meshes;i++){
        DndMesh x,y;memcpy(&x,&a->mesh[i],sizeof(x));memcpy(&y,&b->mesh[i],sizeof(y));
        assert(x.data-a->package==y.data-b->package&&x.index-a->package==y.index-b->package);
        x.data=x.index=y.data=y.index=NULL;assert(!memcmp(&x,&y,sizeof(x)));
    }
    assert(!dnd_model_dispose(token));
    int duplicate=begin(name);assert(finish(duplicate)==1&&texture_cache_bytes==cache);
    assert(!dnd_model_dispose(duplicate)&&!dnd_model_dispose(other));clean();
}
static void put(unsigned char *p,unsigned n){p[0]=n>>24;p[1]=n>>16;p[2]=n>>8;p[3]=n;}
static void failures(const char *name){
    int token=begin(name);assert(finish(token)==1);
    unsigned steps=reads,requests=allocations;release(token);
    assert(requests==9);
    begin_failure=true;token=begin(name);assert(token&&finish(token)==-1&&!reads);release(token);
    begin_failure=false;interrupt_once=true;
    token=begin(name);assert(finish(token)==1&&!interrupt_once&&reads==steps);release(token);
    for(unsigned i=1;i<=requests;i++){
        fail_at=i;token=begin(name);
        /* SDK may ignore a failed allocation for a zero-count table. */
        int code=finish(token);
        assert(code==(i>7?1:-1));
        if(code<0&&token)assert(!dnd_model_stat(token,0)&&dnd_model_step(token)==-1);
        release(token);
    }
    for(unsigned i=1;i<=steps;i++){
        fail_read=i;token=begin(name);assert(token&&finish(token)==-1);
        assert(dnd_model_restore_begin(token)==-1);release(token);
        token=begin(name);assert(token);
        for(unsigned j=0;j<i;j++)assert(dnd_model_step(token)==(j+1==steps?1:0));
        release(token); /* Including cancellation after successful publication. */
    }
    assert(io_failures==steps);
    length--;assert(!begin(name));length++;clean();
    for(int i=0;i<512;i++)texture_cache[i].refs=TEXTURE_LOADING;
    token=begin(name);assert(token&&finish(token)==-1&&!dnd_model_stat(token,0));
    for(int i=0;i<512;i++)texture_cache[i].refs=0;
    release(token);
    for(unsigned i=0;i<3;i++){
        unsigned off=i==0?36:i==1?length-1:dnd_model_u32(source+36);
        source[off]^=128;token=begin(name);assert(token&&finish(token)==-1);release(token);source[off]^=128;
    }
    /* Force a bad mesh index past both integrity checks to test the parser
     * rollback after a complete atlas has entered the shared cache. */
    unsigned mesh=dnd_model_u32(source+36),size=dnd_model_u32(source+40);
    unsigned char *index=source+mesh+size-4;
    unsigned saved=dnd_model_u32(index),hash=dnd_model_u32(source+44);
    put(index,UINT_MAX);put(source+44,dnd_model_hash(source+mesh,size));
    token=begin(name);assert(token);
    town_static_load(dnd_model_find(token,false))->expected=dnd_model_hash(source,length);
    assert(finish(token)==-1&&texture_cache_bytes);release(token);
    put(index,saved);put(source+44,hash);
}
/* Measure complete room sets with the shipping budget. The model allocator
 * counts actual shared pixels once. The general reader keeps each package,
 * while the static reader retains only the aligned geometry section. */
static unsigned room_set(const char *directory,const char *prefix,unsigned expected,int direct){
    int models[9],instances[9];
    unsigned count=0;
    animaltown_static_buildings_enabled(direct);
    for(unsigned i=0;i<sizeof(town_static_assets)/sizeof(*town_static_assets);i++){
        const TownStaticAsset *asset=&town_static_assets[i];
        if(strncmp(asset->name,prefix,strlen(prefix)))continue;
        assert(count<expected);
        char path[512];int n=snprintf(path,sizeof(path),"%s/%s",directory,asset->name);
        assert(n>0&&n<(int)sizeof(path));
        FILE *file=fopen(path,"rb");assert(file);
        length=asset->length;source=malloc(length);assert(source);
        assert(fread(source,1,length,file)==length&&!fclose(file));
        int token=begin_budget(asset->name,128*1024);
        assert(token&&finish(token)==1);
        free(source);
        DndModel *m=dnd_model_find(token,false);
        assert(m->mesh->stride==16&&m->mesh->small_indices&&town_building_retained(m)==direct);
        if(m->textures&&count)
            assert(m->texture->data==dnd_model_find(models[0],false)->texture->data);
        models[count]=token;
        instances[count]=dnd_model_instance(token,16*1024);
        assert(instances[count]);count++;
    }
    assert(count==expected);
    unsigned peak=peak_bytes;
    fprintf(stderr,"%s direct=%d model allocator live=%u peak=%u\n",prefix,direct,live_bytes,peak);
    for(unsigned i=0;i<count;i++){
        assert(!dnd_model_instance_dispose(instances[i]));
        assert(!dnd_model_dispose(models[i]));
    }
    clean();
    return peak;
}
int main(int argc,char **argv){
    assert(argc==2);
    puts("asset,bytes,fnv32,legacy_peak,candidate_peak,legacy_reads,candidate_reads");
    unsigned maximum=0,reduced=0,source_reads=0,candidate_reads=0;
    for(unsigned i=0;i<sizeof(town_static_assets)/sizeof(*town_static_assets);i++){
        const TownStaticAsset *asset=&town_static_assets[i];
        char path[512];int n=snprintf(path,sizeof(path),"%s/%s",argv[1],asset->name);
        assert(n>0&&n<(int)sizeof(path));
        FILE *file=fopen(path,"rb");assert(file);
        length=asset->length;source=malloc(length);assert(source);
        assert(fread(source,1,length,file)==length&&fgetc(file)==EOF&&!fclose(file));
        assert(dnd_model_hash(source,length)==asset->hash);
        if(!i)toggle_pending(asset->name);
        animaltown_static_buildings_enabled(0);
        unsigned baseline=load_peak(asset->name,0),legacy_reads=reads;source_reads+=reads;
        animaltown_static_buildings_enabled(1);
        unsigned candidate=load_peak(asset->name,1);candidate_reads+=reads;
        assert(candidate<baseline&&reads<=legacy_reads);
        if(baseline>maximum){maximum=baseline;reduced=candidate;}
        printf("%s,%u,%08x,%u,%u,%u,%u\n",asset->name,length,asset->hash,baseline,candidate,legacy_reads,reads);
        compare(asset->name);
        if(!i)failures(asset->name);
        free(source);
    }
    const char *sets[]={"furniture-","interior-0-","interior-1-","interior-2-","interior-3-"};
    for(unsigned i=0;i<5;i++){
        unsigned ordinary=room_set(argv[1],sets[i],i?4:9,0);
        unsigned direct=room_set(argv[1],sets[i],i?4:9,1);
        assert(direct<ordinary && ordinary<180*1024);
    }
    fprintf(stderr,"Static cooked cohort, largest baseline part %u -> %u host model allocator bytes\n",maximum,reduced);
    fprintf(stderr,"Static cooked cohort, 4 KiB native read calls %u -> %u\n",source_reads,candidate_reads);
    return 0;
}
