/* Exercise the patched loader and GX cache with the actual shipping atlases. */
#include "model.c"
#include <assert.h>
#include <stdio.h>

static bool active;
static int presented;
int dnd_device_fence_insert(void){return presented+1;}
int dnd_device_fence_completed(int fence){return fence>0&&fence<=presented;}
bool dnd_device_active(void){return active;}
void dnd_fs_close(int token){(void)token;}
static DndArray *read_asset(const char *path) {
    FILE *f=fopen(path,"rb");assert(f&&!fseek(f,0,SEEK_END));
    long n=ftell(f);assert(n>0&&n<=3*1024*1024&&!fseek(f,0,SEEK_SET));
    DndArray *a=calloc(1,sizeof(*a)+n);assert(a);a->length=n;a->element_size=1;
    assert(fread(a->data,1,n,f)==(size_t)n&&!fclose(f));return a;
}
static void drain(int token,int cancel) {
    for(unsigned step=0;step<100000;step++){
        int result=dnd_model_residency_step(token,8192,32,cancel);
        if(result==1||result==-3)return;
        assert(result==0||result==2);(void)dnd_aram_service_broker();
    }
    assert(!"ARAM transfer timeout");
}
int main(int argc,char **argv) {
    assert(argc>=23&&dnd_aram_initialize(0));
    DndArray *info=calloc(1,sizeof(*info)+16);assert(info);info->length=info->element_size=4;
    int *report=(int*)info->data;
    for(int file=1;file<argc;file++){
        const char *path=argv[file],*suffix=strstr(path,"-tex128.dndmodel");assert(suffix);
        const char *lod=strstr(path,"-lod1-");if(lod)suffix=lod;
        DndArray *package=read_asset(path);
        int token=dnd_model_begin_bytes(package,3*1024*1024);assert(token);
        DndModel *m=dnd_model_find(token,false);assert(m&&m->town_textures&&m->textures==1);
        DndArray *eyes=calloc(1,sizeof(*eyes)+96);assert(eyes);eyes->element_size=1;eyes->length=96;
        unsigned end=(dnd_model_u32(m->package+100)+dnd_model_u32(m->package+104)+31u)&~31u;
        int present=animaltown_model_eyes(token,eyes);
        assert(present==(m->length==end+96));
        if(present)assert(!memcmp(eyes->data,m->package+end,96));
        DndInstance first={.model=m},second={.model=m};
        unsigned baseline=m->bytes,coarse=texture_cache_bytes;
        assert(animaltown_model_texture_state(token,128,info)==-1);
        assert(animaltown_model_texture(&first,0)->width==32&&m->texture[0].format==14&&coarse==512+32);
        assert(animaltown_model_texture_state(token,128,info)==-1);
        presented++;
        assert(animaltown_model_texture_state(token,32,info)==-1);
        for(int edge=64;edge<=128;edge*=2){
            assert(animaltown_model_texture_state(token,128,info)==edge);
            char name[256];snprintf(name,sizeof(name),"%.*s-tex%d-mip0.bin",(int)(suffix-path),path,edge);
            DndArray *page=read_asset(name);
            assert(report[3]==edge*edge/2&&report[0]>=report[2]+report[3]);
            unsigned before=m->bytes;
            page->data[0]^=1;assert(animaltown_model_texture_apply(token,edge,page)==-1);page->data[0]^=1;
            m->budget=m->bytes;assert(animaltown_model_texture_apply(token,edge,page)==-2);m->budget=3*1024*1024;
            active=true;assert(animaltown_model_texture_apply(token,edge,page)==-1);active=false;
            assert(m->bytes==before&&animaltown_model_texture_apply(token,edge,page)==1);
            DndTexture *t=animaltown_model_texture(&first,0);
            assert(t->format==14&&t->width==(unsigned)edge&&t->levels==(edge==64?2u:3u)&&!memcmp(t->data,page->data,page->length));
            assert(m->bytes==baseline+report[2]&&texture_cache_bytes==coarse+report[2]);free(page);
        }
        // Interleave two actors sharing a ready model, as in a sorted batch.
        assert(animaltown_model_texture(&second,0)->width==32);
        assert(animaltown_model_texture(&first,0)->width==128);
        assert(animaltown_model_texture(&second,0)->width==32);
        presented++;
        assert(animaltown_model_texture(&second,0)->width==128);
        assert(!m->town_textures->mid.data);
        assert(animaltown_model_texture_state(token,64,info)==64);
        assert(!m->town_textures->high.data&&texture_cache_bytes==coarse);
        assert(animaltown_model_texture(&first,0)->width==32);
        char name[256];snprintf(name,sizeof(name),"%.*s-tex64-mip0.bin",(int)(suffix-path),path);
        DndArray *mid=read_asset(name);
        assert(animaltown_model_texture_apply(token,64,mid)==1);free(mid);
        assert(animaltown_model_texture(&first,0)->width==64);
        int shared=dnd_model_begin_bytes(package,3*1024*1024);assert(shared&&animaltown_model_retain(shared)==1);
        // The player has a geometry-only allocation here. Its eye record must
        // already be cached. Never treat vertex bytes as a DNMD directory.
        assert(!animaltown_model_eyes(shared,eyes));
        DndModel *other=dnd_model_find(shared,false);
        DndInstance replacement={.model=other};
        assert(!other->town_textures->mid.data);
        assert(animaltown_model_texture_state(shared,128,info)==-1);
        assert(animaltown_model_texture(&replacement,0)->width==32);
        assert(animaltown_model_texture(&replacement,0)->width==32);
        presented++;
        assert(animaltown_model_texture(&replacement,0)->width==32);
        assert(animaltown_model_texture_state(token,32,info)==-1&&report[1]==0);
        assert(m->bytes==baseline&&texture_cache_bytes==coarse);
        assert(!dnd_model_dispose(shared)&&!memcmp(package->data,m->package,package->length));
        int instance=dnd_model_instance(token,512*1024),aram=dnd_aram_allocate(package->length);assert(instance&&aram);
        assert(!dnd_model_residency_begin(token,aram,0));drain(token,0);assert(!m->ready&&!texture_cache_bytes);
        assert(!dnd_model_residency_begin(token,aram,1));drain(token,1);assert(!m->ready&&!texture_cache_bytes);
        assert(!dnd_model_residency_begin(token,aram,1));drain(token,0);
        assert(m->ready&&texture_cache_bytes==coarse&&animaltown_model_texture_state(token,128,info)==-1);
        assert(animaltown_model_eyes(token,eyes)==present);
        if(present)assert(!memcmp(eyes->data,m->package+end,96));
        free(eyes);
        assert(animaltown_model_texture(&first,0)->width==32);
        assert(animaltown_model_texture_state(token,128,info)==-1);
        presented++;
        assert(animaltown_model_texture_state(token,128,info)==64);
        assert(!dnd_model_instance_dispose(instance)&&!dnd_aram_dispose(aram));
        assert(!dnd_model_dispose(token)&&!texture_cache_bytes&&!dnd_model_live_handles());free(package);
    }
    free(info);printf("Verified three-level villager cache, immediate retirement and ARAM lifecycle on %d packages\n",argc-1);
}
