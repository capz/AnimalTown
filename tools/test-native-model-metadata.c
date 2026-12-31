/* Test the production metadata reader without a console SDK or GPU. Texture
 * entry points are linked only so the complete production include is compiled;
 * reaching one is a fixture error. Pass the authored models with or without tint. */
#include <assert.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct {
    unsigned width,height,levels,size;
    int wrap_s,wrap_t;unsigned short linear,format;int cache;
    unsigned hash,package_offset,compact_offset;
    void *data;
} DndTexture;
typedef struct {
    unsigned length,element_size;
    bool elements_are_references;
    unsigned char data[];
} DndArray;
typedef struct {
    bool ready,retained,restoring;
    unsigned length,nodes,textures,bytes,budget;
    unsigned char *package;
    DndTexture *texture;
    struct TownModelTextures *town_textures;
    void *residency;
} DndModel;
typedef struct {DndModel *model;int town_first_frame;unsigned town_tint;} DndInstance;
static DndModel fixture;
static bool dnd_model_frame_active;
static DndInstance *dnd_instance_find(int token){(void)token;abort();}
static struct {unsigned refs,size,hash;void *data;} texture_cache[512];
static unsigned texture_cache_bytes;
#define TEXTURE_LOADING UINT32_MAX
#define DND_MODEL_LIMIT (16u*1024u*1024u)

static unsigned dnd_model_u32(const unsigned char *p){
    return (unsigned)p[0]<<24|(unsigned)p[1]<<16|(unsigned)p[2]<<8|p[3];
}
static unsigned dnd_model_hash(const void *data,unsigned length){
    const unsigned char *p=data;unsigned hash=2166136261u;
    for(unsigned i=0;i<length;i++)hash=(hash^p[i])*16777619u;
    return hash;
}
static DndModel *dnd_model_find(int token,bool closed){return token==7&&!closed?&fixture:NULL;}
static bool town_building_retained(const DndModel *m){return m->retained;}
static void *dnd_model_alloc(unsigned size,unsigned *used,unsigned budget){
    (void)size;(void)used;(void)budget;abort();
}
static void dnd_model_free(void *p,unsigned *used){(void)p;(void)used;abort();}
static void dnd_model_mark_texture_publication(void){abort();}
static bool dnd_device_active(void){abort();}
static int dnd_device_fence_insert(void){abort();}
static int dnd_device_fence_completed(int fence){(void)fence;abort();}

#include "native-model-textures.inc"

static void put(unsigned char *p,unsigned value){
    p[0]=value>>24;p[1]=value>>16;p[2]=value>>8;p[3]=value;
}
static void rehash(unsigned char *p,unsigned length){put(p+length-4,dnd_model_hash(p,length-4));}
static unsigned char *read_asset(const char *path,unsigned *length){
    FILE *f=fopen(path,"rb");assert(f&&!fseek(f,0,SEEK_END));
    long size=ftell(f);assert(size>=160&&size<=16*1024*1024&&!fseek(f,0,SEEK_SET));
    unsigned char *bytes=malloc((size_t)size);assert(bytes);
    assert(fread(bytes,1,(size_t)size,f)==(size_t)size&&!fclose(f));
    *length=(unsigned)size;return bytes;
}
static void expect(DndArray *eyes,const unsigned char *expected,bool valid){
    memset(eyes->data,0xa5,96);
    assert(animaltown_model_eyes(7,eyes)==(valid?1:0));
    for(unsigned i=0;i<96;i++)assert(eyes->data[i]==(valid?expected[i]:0xa5));
}
static void check_package(const char *path,DndArray *eyes){
    unsigned length;
    unsigned char *bytes=read_asset(path,&length);
    unsigned offset=dnd_model_u32(bytes+100),size=dnd_model_u32(bytes+104);
    assert(offset<=length&&size<=length-offset);
    unsigned end=(offset+size+31u)&~31u;
    assert(end<=length&&(length-end==224||length-end==96));
    unsigned trailer=length-end;
    unsigned char saved[224];memcpy(saved,bytes+end,trailer);
    fixture=(DndModel){.ready=true,.length=length,.nodes=dnd_model_u32(bytes+dnd_model_u32(bytes+20)),.package=bytes};
    expect(eyes,saved,true);

    /* No corruption in either independent record may leak an eye profile. */
    for(unsigned i=0;i<trailer;i++){
        bytes[end+i]^=1;expect(eyes,saved,false);bytes[end+i]^=1;
    }
    /* ATEY-only legacy files remain supported; every other partial suffix
     * fails, even when it happens to contain a complete ATEY prefix. */
    for(unsigned suffix=0;suffix<=trailer;suffix++){
        fixture.length=end+suffix;put(bytes+8,fixture.length);
        expect(eyes,saved,suffix==96||suffix==224);
    }
    fixture.length=length;put(bytes+8,length);

    unsigned char *eye=bytes+end,*tint=eye+96;
    const unsigned bad_eye_fields[]={4,5,6,7,30,34,36,38,42,56,58};
    for(unsigned i=0;i<sizeof(bad_eye_fields)/sizeof(*bad_eye_fields);i++){
        eye[bad_eye_fields[i]]=255;rehash(eye,96);expect(eyes,saved,false);
        memcpy(eye,saved,96);
    }
    eye[6]=2;eye[8]=eye[9]=0;rehash(eye,96);expect(eyes,saved,false);memcpy(eye,saved,96);
    eye[40]=0x7f;eye[41]=0xff;rehash(eye,96);expect(eyes,saved,false);memcpy(eye,saved,96);
    eye[34]=1;eye[32]=0xff;eye[33]=0xff;rehash(eye,96);expect(eyes,saved,false);memcpy(eye,saved,96);

    if(trailer==224){
        /* Recompute checksums so these cases exercise the format contract, not
         * merely rejection of bad hashes. The seven slots have stable IDs. */
        const unsigned bad_tint_fields[]={7,8,9,116};
        const unsigned char bad_tint_values[]={0,0,31,1};
        for(unsigned i=0;i<sizeof(bad_tint_fields)/sizeof(*bad_tint_fields);i++){
            tint[bad_tint_fields[i]]=bad_tint_values[i];rehash(tint,128);expect(eyes,saved,false);
            memcpy(tint,saved+96,128);
        }
        tint[9]=0;tint[10]='x';rehash(tint,128);expect(eyes,saved,false);memcpy(tint,saved+96,128);
        memset(tint+4,0,4);rehash(tint,128);expect(eyes,saved,false);memcpy(tint,saved+96,128);
        memset(tint+4,0,120);rehash(tint,128);expect(eyes,saved,true);
        memcpy(tint+4+6*16,(unsigned char[]){0,0,0,1,'S','e','v','e','n'},9);
        rehash(tint,128);expect(eyes,saved,true);memcpy(tint,saved+96,128);
    }

    /* Reject invalid directory ranges before dereferencing trailer data. */
    put(bytes+100,UINT32_MAX);expect(eyes,saved,false);put(bytes+100,offset);
    put(bytes+104,UINT32_MAX);expect(eyes,saved,false);put(bytes+104,size);
    put(bytes+100,offset+1);expect(eyes,saved,false);put(bytes+100,offset);
    put(bytes+96,5);expect(eyes,saved,false);put(bytes+96,6);
    put(bytes+8,length-1);expect(eyes,saved,false);put(bytes+8,length);
    bytes[0]^=1;expect(eyes,saved,false);bytes[0]^=1;
    put(bytes+4,1);expect(eyes,saved,false);
    put(bytes+4,2);expect(eyes,saved,false);put(bytes+4,3);
    fixture.nodes=0;expect(eyes,saved,false);
    fixture.nodes=dnd_model_u32(bytes+dnd_model_u32(bytes+20));
    fixture.ready=false;expect(eyes,saved,false);fixture.ready=true;
    fixture.retained=true;fixture.package=NULL;expect(eyes,saved,false);fixture.package=bytes;fixture.retained=false;
    eyes->length=95;expect(eyes,saved,false);eyes->length=96;
    eyes->element_size=4;expect(eyes,saved,false);eyes->element_size=1;
    eyes->elements_are_references=true;expect(eyes,saved,false);eyes->elements_are_references=false;
    assert(!animaltown_model_eyes(0,eyes)&&!animaltown_model_eyes(7,NULL));
    expect(eyes,saved,true);
    assert(!memcmp(saved,bytes+end,trailer));
    free(bytes);
}
int main(int argc,char **argv){
    (void)town_model_textures_init;
    assert(argc>1);
    DndArray *eyes=calloc(1,sizeof(*eyes)+96);assert(eyes);eyes->length=96;eyes->element_size=1;
    for(int i=1;i<argc;i++)check_package(argv[i],eyes);
    free(eyes);
    printf("Native ATEY/TNT1 lookup: %d authored packages, legacy ATEY, bounded suffixes and malformed records passed\n",argc-1);
    return 0;
}
