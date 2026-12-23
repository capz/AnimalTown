/* Immutable geometry in ARAM; bounded MEM1 working set for GX. No movement-time
 * vertex construction, mesh allocation or index generation. DMA preserves the
 * original world UVs, receiver alpha and independent shadow-page draws. */
#include "dnd_aram.h"
#include <errno.h>
#include <stdio.h>
#ifdef DND_GAMECUBE_STORAGE
#include <malloc.h>
#endif
#define TA_SECTIONS 4096
#define TA_PARTS 16384
/* Keep cold metadata allocations small enough for fragmented MEM1 heaps. */
#define TA_META_PARTS 64
#define TA_STAGE 65536
#define TA_KINDS 110
#define TA_PAGE_PARTS (TA_KINDS*2)
#define TA_BYTES (8*1024*1024)
#define TA_ARAM_BLOCK (256*1024)
#define TA_ARAM_BLOCKS (TA_BYTES/TA_ARAM_BLOCK)
#define TA_CACHE (512*1024)
#define TA_CACHE_CHUNK (256*1024)
#define TA_CACHE_LIMIT (1024*1024)
#define TA_BLOCK 1024
typedef struct {int offset,vertices,indices,kind,format;uint32_t color;int uniform,cache,users;} TaPart;
static bool tr_mode;
static TaPart *tr_part(int index);
static int tr_cleanup(void),tr_suspend(void),tr_complete(int section),tr_info(int section,int kind);
static int tr_transfer(int entry,int offset,int buffer,int destination,int bytes);
static int tr_bytes_stat(void);
static int tr_stat(int kind);
static int ta_meta[TA_PARTS/TA_META_PARTS],ta_first[TA_SECTIONS+1],ta_triangles[TA_SECTIONS];
static unsigned char ta_used[TA_CACHE_LIMIT/TA_BLOCK];
/* During baking ta_stage is one hold on ta_cache, not another allocation.
 * Published views only exist after sealing, when that hold has been dropped. */
static int ta_store[TA_ARAM_BLOCKS],ta_store_count;
static int ta_cache,ta_stage,ta_meta_count,ta_bytes,ta_tail,ta_parts,ta_sections,ta_completed,ta_live,ta_peak;
/* The first 512 KiB can be contiguous or split. Later chunks always
 * have independent owners, so growth cannot invalidate published aliases. */
static int ta_capacity,ta_cache_extra[TA_CACHE_LIMIT/TA_CACHE_CHUNK-1],ta_cache_span=TA_CACHE;
static int ta_cache_token(int offset){
    int chunk=offset/TA_CACHE_CHUNK;
    if(chunk==0||offset<ta_cache_span)return ta_cache;
    return ta_cache_extra[chunk-1];
}
static int ta_cache_offset(int offset){return offset<ta_cache_span?offset:offset%TA_CACHE_CHUNK;}
static unsigned ta_bindings,ta_reads;static bool ta_sealed;
static uint32_t ta_sync_reads,ta_sync_us,ta_sync_bytes;
extern uint32_t animaltown_profile_clock(void);
/* Runtime travel/prefetch and cold-resume binds remain pending across calls.
 * The broker owns the
 * cache/ARAM transfer holds; a separate view hold prevents handle reuse. */
static int ta_request,ta_pending_view,ta_pending_entry=-1,ta_pending_block,ta_pending_blocks,ta_pending_bytes;
static TaPart *ta_part(int index){
    if(tr_mode)return tr_part(index);
    if(index<0||index>=ta_parts)return NULL;
    Resource *r=find(ta_meta[index/TA_META_PARTS],BUFFER);return r?(TaPart*)r->data+index%TA_META_PARTS:NULL;
}
static int ta_size(const TaPart *p){return (int)(((size_t)p->vertices*sizeof(DndDrawVertex)+(size_t)p->indices*2+31u)&~31u);}
static void terrain_detach(Resource *r){
    TaPart *p=ta_part(r->terrain_entry-1);r->terrain_entry=0;
    if(!p||--p->users>0)return;
    int blocks=(ta_size(p)+TA_BLOCK-1)/TA_BLOCK;
    memset(ta_used+p->cache,0,(size_t)blocks);ta_live-=blocks*TA_BLOCK;p->cache=-1;
}
static int ta_buffer(int bytes){int token=create(BUFFER,bytes,32);if(token)ta_bytes+=bytes;return token;}
static int ta_release_storage(int keep){
    while(ta_store_count>keep){
        int token=ta_store[ta_store_count-1];
        if(dnd_aram_release(token)||dnd_aram_dispose(token))return -1;
        ta_store[--ta_store_count]=0;
    }
    return 1;
}
static int ta_transfer_size(int offset,int count){
    int available=TA_ARAM_BLOCK-offset%TA_ARAM_BLOCK;
    return count<available?count:available;
}
static int ta_transfer(int offset,int buffer,int destination,int count,int write){
    return dnd_aram_request_native(ta_store[offset/TA_ARAM_BLOCK],offset%TA_ARAM_BLOCK,
        buffer,destination,count,write,0);
}
static int ta_dma(int offset,int buffer,int destination,int count,int write){
    while(count>0){
        int bytes=ta_transfer_size(offset,count);
        int request=ta_transfer(offset,buffer,destination,bytes,write);
        if(request<1)return -1;
        int rc;do{rc=dnd_aram_request_poll(request);}while(rc==0);
        if(rc!=1)return -1;
        offset+=bytes;destination+=bytes;count-=bytes;
    }
    return 1;
}
static void ta_clear_pending(bool keep_blocks){
    if(!keep_blocks&&ta_pending_blocks)memset(ta_used+ta_pending_block,0,(size_t)ta_pending_blocks);
    int token=ta_pending_view,index=(token&1023)-1;
    ta_request=ta_pending_view=ta_pending_block=ta_pending_blocks=ta_pending_bytes=0;ta_pending_entry=-1;
    if(token>0&&index>=0&&index<SLOTS){
        Resource *r=&slots[index];
        if(r->kind==MESH&&r->generation==(token>>10)&&r->holds>0){
            if(--r->holds==0&&r->pending&&!dnd_device_active())release(r);
        }
    }
}
int animaltown_terrain_cancel_bind(void){
    if(dnd_device_active()||dnd_raw_depth())return -1;
    if(!ta_pending_view)return 1;
    if(ta_request){
        (void)dnd_aram_request_cancel(ta_request);
        if(dnd_aram_request_poll(ta_request)==0)return 0;
    }
    ta_clear_pending(false);return 1;
}
/* Fall back to two smaller owners on fragmented heaps.
 * Cold baking needs zeroed scratch; resume publishes only completed DMA bytes. */
static int ta_cache_buffer(int bytes,bool cold){
    if(cold)return ta_buffer(bytes);
    int token=create(BUFFER,1,32);if(!token)return 0;
    Resource *cache=find(token,BUFFER);void *memory=malloc((size_t)bytes+31u);
    if(!memory){release(cache);return 0;}
    free(cache->allocation);cache->allocation=memory;
    cache->data=(unsigned char*)(((uintptr_t)memory+31u)&~(uintptr_t)31u);
    cache->bytes=bytes;total_bytes+=bytes-1;ta_bytes+=bytes;return token;
}
static int ta_cache_allocate(bool cold){
    if(TA_CACHE>BUDGET-total_bytes)return 0;
    int token=ta_cache_buffer(TA_CACHE,cold);
    if(token){ta_cache=token;ta_capacity=ta_cache_span=TA_CACHE;return 1;}
    int first=ta_cache_buffer(TA_CACHE_CHUNK,cold);
    if(!first)return 0;
    int second=ta_cache_buffer(TA_CACHE_CHUNK,cold);
    if(!second){(void)dnd_draw_release(first);ta_bytes-=TA_CACHE_CHUNK;return 0;}
    ta_cache=first;ta_cache_extra[0]=second;ta_cache_span=TA_CACHE_CHUNK;ta_capacity=TA_CACHE;
    return 1;
}
/* Only a required bind can request growth, after managed memory admission. */
int animaltown_terrain_grow(void){
    if(dnd_device_active()||dnd_raw_depth()||!ta_sealed||!ta_cache||ta_pending_view)return -1;
    if(ta_capacity>=TA_CACHE_LIMIT||TA_CACHE_CHUNK>BUDGET-total_bytes)return -2;
    int token=ta_cache_buffer(TA_CACHE_CHUNK,false);
    if(!token)return -2;
    ta_cache_extra[ta_capacity/TA_CACHE_CHUNK-1]=token;
    ta_capacity+=TA_CACHE_CHUNK;
    return 1;
}
static int ta_cache_idle(void){
    for(int offset=0;offset<ta_capacity;offset+=(offset?TA_CACHE_CHUNK:ta_cache_span)){
        int token=ta_cache_token(offset);Resource *cache=find(token,BUFFER);
        if(!cache||cache->holds)return 0;
        for(int i=0;i<SLOTS;i++)if(slots[i].terrain_parent==token)return 0;
    }
    return 1;
}
static void ta_cache_trim(int keep){
    while(ta_capacity>keep){
        int offset=ta_capacity==ta_cache_span?0:ta_capacity-TA_CACHE_CHUNK;
        (void)dnd_draw_release(ta_cache_token(offset));
        if(offset)ta_cache_extra[offset/TA_CACHE_CHUNK-1]=0;
        else ta_cache=0;
        ta_bytes-=ta_capacity-offset;ta_capacity=offset;
    }
}
/* Return one unused growth chunk. Published aliases, pending DMA and
 * the original half-megabyte cache are never moved or released here. */
int animaltown_terrain_trim(void){
    if(dnd_device_active()||dnd_raw_depth()||!ta_sealed||ta_pending_view||ta_capacity<=TA_CACHE)return 0;
    int offset=ta_capacity-TA_CACHE_CHUNK,token=ta_cache_token(offset);
    Resource *cache=find(token,BUFFER);
    if(!cache||cache->holds)return 0;
    for(int i=offset/TA_BLOCK;i<ta_capacity/TA_BLOCK;i++)if(ta_used[i])return 0;
    for(int i=0;i<SLOTS;i++)if(slots[i].terrain_parent==token)return 0;
    ta_cache_trim(offset);
    return 1;
}
/* Unlike reset, suspension preserves the immutable archive and its metadata.
 * Callers first drain pending binds and remove every published mesh alias. */
int animaltown_terrain_suspend(void){
    if(dnd_device_active()||dnd_raw_depth()||!ta_sealed)return -1;
    int drained=animaltown_terrain_cancel_bind();if(drained!=1)return drained;
    if(!ta_cache)return 1;
    if(!ta_cache_idle()||(tr_mode&&tr_suspend()!=1))return -1;
    ta_cache_trim(0);ta_live=0;memset(ta_used,0,sizeof(ta_used));return 1;
}
int animaltown_terrain_resume(void){
    if(dnd_device_active()||dnd_raw_depth()||!ta_sealed)return -1;
    if(ta_cache)return 1;
    return ta_cache_allocate(false)?1:-2;
}
/* Reset failures otherwise collapse distinct ARAM/MEM1 allocations into -2.
 * Snapshot before rollback; successful resets and frame work stay silent. */
static int ta_reset_failure(const char *reason,int bytes,int result){
    int live=0,available=0;
    for(int i=0;i<SLOTS;i++){if(slots[i].kind)live++;else if(slots[i].generation<0x1fffff)available++;}
    int aram_free=dnd_aram_stat(2),aram_largest=dnd_aram_stat(3),aram_allocations=dnd_aram_stat(4);
#ifdef DND_GAMECUBE_STORAGE
    struct mallinfo memory=mallinfo();
    SYS_Report("ANIMALTOWN TERRAIN RESET FAILED reason %s bytes %d result %d sections %d graphics_bytes %d graphics_budget %d slots %d available_slots %d slot_limit %d active %d raw %d aram_free %d aram_largest %d aram_allocations %d arena_free %u malloc_free %u\n",
        reason,bytes,result,ta_sections,total_bytes,BUDGET,live,available,SLOTS,dnd_device_active(),dnd_raw_depth(),
        aram_free,aram_largest,aram_allocations,(unsigned)SYS_GetArena1Size(),(unsigned)memory.fordblks);
#else
    fprintf(stderr,"ANIMALTOWN TERRAIN RESET FAILED reason %s bytes %d result %d sections %d graphics_bytes %d graphics_budget %d slots %d available_slots %d slot_limit %d active %d raw %d aram_free %d aram_largest %d aram_allocations %d\n",
        reason,bytes,result,ta_sections,total_bytes,BUDGET,live,available,SLOTS,dnd_device_active(),dnd_raw_depth(),
        aram_free,aram_largest,aram_allocations);
#endif
    return -2;
}
int animaltown_terrain_reset(int count){
    if(dnd_device_active()||dnd_raw_depth()||count<0||count>TA_SECTIONS||ta_pending_view)return -1;
    for(int i=0;i<SLOTS;i++)if(slots[i].terrain_parent)return -1;
    if(tr_mode){if(tr_cleanup()!=1)return -1;tr_mode=false;}
    if(ta_stage){(void)dnd_buffer_unhold(ta_stage);ta_stage=0;}
    int reusable=0;
    if(ta_cache){
        if(!ta_cache_idle())return -1;
        if(count){ta_cache_trim(TA_CACHE);reusable=ta_cache;}
        else ta_cache_trim(0);
    }
    for(int i=0;i<ta_meta_count;i++)if(dnd_draw_release(ta_meta[i]))return -1;
    if(ta_release_storage(0)!=1)return -1;
    memset(ta_first,0,sizeof(ta_first));memset(ta_triangles,0,sizeof(ta_triangles));memset(ta_used,0,sizeof(ta_used));
    ta_stage=ta_meta_count=ta_tail=ta_parts=ta_completed=ta_live=ta_peak=0;
    ta_cache=reusable;ta_bytes=reusable?TA_CACHE:0;
    ta_bindings=ta_reads=ta_sync_reads=ta_sync_us=ta_sync_bytes=0;ta_sections=count;ta_sealed=false;
    if(!count)return 1;
    /* Reserve the full bake budget before writing any mesh. Independent blocks
     * fit around cold model snapshots and can return their unused tail at seal. */
    while(ta_store_count<TA_ARAM_BLOCKS){
        int token=dnd_aram_allocate(TA_ARAM_BLOCK);
        if(!token){ta_reset_failure("aram-allocate",TA_ARAM_BLOCK,0);(void)animaltown_terrain_reset(0);return -2;}
        int retained=dnd_aram_retain(token);
        if(retained){
            ta_reset_failure("aram-retain",TA_ARAM_BLOCK,retained);
            (void)dnd_aram_dispose(token);(void)animaltown_terrain_reset(0);return -2;
        }
        ta_store[ta_store_count++]=token;
    }
    if(!ta_cache)(void)ta_cache_allocate(true);
    if(!ta_cache){ta_reset_failure("cache-buffer",TA_CACHE,0);(void)animaltown_terrain_reset(0);return -2;}
    /* The cache is unused until sealing. Borrow its first 64 KiB for DMA
     * staging so a fragmented native heap needs no second contiguous block. */
    int held=dnd_buffer_hold(ta_cache);
    if(held){ta_reset_failure("stage-hold",TA_STAGE,held);(void)animaltown_terrain_reset(0);return -2;}
    ta_stage=ta_cache;
    return 1;
}
int animaltown_terrain_append(int section,int kind,int token,int used){
    Resource *source=find(token,MESH);
    if(dnd_device_active()||dnd_raw_depth()||ta_sealed||section<0||section!=ta_completed||section>=ta_sections||kind<0||kind>=TA_KINDS||!source||source->geometry||source->terrain_parent||source->commands||source->format<1||source->format>2||used<0||ta_parts>=TA_PARTS)return -1;
    int n=source->indices?source->vertices:used?used:source->vertices,m=source->indices;
    if(n<1||n>source->vertices||(!m&&n%3))return -1;
    size_t bytes=(size_t)n*sizeof(DndDrawVertex)+(size_t)m*2;
    if(bytes>TA_STAGE-31)return ta_reset_failure("append-stage-size",(int)bytes,-2);
    int padded=(int)((bytes+31u)&~31u);if(padded>TA_BYTES-ta_tail)return ta_reset_failure("append-aram-space",padded,-2);
    if(ta_parts/TA_META_PARTS>=ta_meta_count){int meta=ta_buffer(TA_META_PARTS*(int)sizeof(TaPart));if(!meta)return ta_reset_failure("append-metadata",TA_META_PARTS*(int)sizeof(TaPart),-2);ta_meta[ta_meta_count++]=meta;}
    Resource *stage=find(ta_stage,BUFFER);if(!stage)return -1;
    memcpy(stage->data,source->data,(size_t)n*sizeof(DndDrawVertex));
    if(m)memcpy(stage->data+(size_t)n*sizeof(DndDrawVertex),source->data+(size_t)source->vertices*sizeof(DndDrawVertex),(size_t)m*2);
    memset(stage->data+bytes,0,(size_t)padded-bytes);
    const DndDrawVertex *v=(const DndDrawVertex*)stage->data;uint32_t color=v[0].color;int uniform=1;
    for(int i=1;i<n;i++)if(v[i].color!=color){uniform=0;break;}
    if(ta_dma(ta_tail,ta_stage,0,padded,1)!=1)return -3;
    TaPart part={ta_tail,n,m,kind,source->format,color,uniform,-1,0};
    TaPart *entry=(TaPart*)find(ta_meta[ta_parts/TA_META_PARTS],BUFFER)->data+ta_parts%TA_META_PARTS;*entry=part;
    ta_parts++;ta_tail+=padded;ta_triangles[section]+=(m?m:n)/3;return ta_parts;
}
/* Cold-load only. Coalesce within a shadow page and an identical native
 * material/format/color class. Payloads retain every vertex attribute; indices
 * are rebased, never expanded. Oversized pages keep their original parts. */
static int ta_same(const TaPart *a,const TaPart *b){
    return a->kind==b->kind&&a->format==b->format&&(a->indices!=0)==(b->indices!=0)&&a->uniform==b->uniform&&(!a->uniform||a->color==b->color);
}
static int ta_coalesce(int section){
    int first=ta_first[section],count=ta_parts-first;if(count<2||count>TA_PAGE_PARTS)return 1;
    int groups[TA_PAGE_PARTS],group_count=0,start=ta_part(first)->offset,bytes=ta_tail-start;
    if(bytes>TA_STAGE)return 1;
    Resource *stage=find(ta_stage,BUFFER),*cache=find(ta_cache,BUFFER);if(!stage||!cache)return -1;
    /* Input, output and descriptors occupy disjoint slices of the idle cache.
     * Every DMA completes before the next slice is read or overwritten. */
    _Static_assert(2*TA_STAGE+TA_PAGE_PARTS*sizeof(TaPart)<=TA_CACHE_CHUNK,"Cold coalescer cache scratch");
    TaPart *merged=(TaPart*)(cache->data+2*TA_STAGE);
    for(int i=0;i<count;i++){
        const TaPart *original=ta_part(first+i);int group=0;
        while(group<group_count&&!ta_same(original,&merged[group]))group++;
        if(group==group_count){merged[group]=*original;merged[group].vertices=merged[group].indices=0;group_count++;}
        groups[i]=group;merged[group].vertices+=original->vertices;merged[group].indices+=original->indices;
        if(merged[group].vertices>65535||merged[group].indices>65535)return 1;
    }
    if(group_count==count)return 1;
    if(ta_dma(start,ta_stage,0,bytes,0)!=1)return -3;
    unsigned char *src=(unsigned char*)stage->data,*dst=(unsigned char*)cache->data+TA_STAGE;int end=0;
    for(int group=0;group<group_count;group++){
        TaPart *p=&merged[group];int size=ta_size(p);if(size>TA_STAGE-end)return -2;
        memset(dst+end,0,(size_t)size);int vertex=0,index=0;
        for(int i=0;i<count;i++)if(groups[i]==group){
            const TaPart *q=ta_part(first+i);const unsigned char *data=src+q->offset-start;
            memcpy(dst+end+(size_t)vertex*sizeof(DndDrawVertex),data,(size_t)q->vertices*sizeof(DndDrawVertex));
            const uint16_t *in=(const uint16_t*)(data+(size_t)q->vertices*sizeof(DndDrawVertex));
            uint16_t *out=(uint16_t*)(dst+end+(size_t)p->vertices*sizeof(DndDrawVertex));
            for(int j=0;j<q->indices;j++)out[index++]=(uint16_t)(in[j]+vertex);
            vertex+=q->vertices;
        }
        p->offset=start+end;end+=size;
    }
    if(end>bytes)return -2; /* Padding can shrink, never grow. */
    if(dnd_buffer_hold(ta_cache))return -1;
    int rc=ta_dma(start,ta_cache,TA_STAGE,end,1);(void)dnd_buffer_unhold(ta_cache);if(rc!=1)return -3;
    for(int i=0;i<group_count;i++)*ta_part(first+i)=merged[i];
    ta_tail=start+end;ta_parts=first+group_count;return 1;
}
int animaltown_terrain_complete(int section){
    if(tr_mode)return tr_complete(section);
    if(dnd_device_active()||dnd_raw_depth()||ta_sealed||section<0||section!=ta_completed||section>=ta_sections)return -1;
    int rc=ta_coalesce(section);if(rc!=1)return rc;
    ta_first[++ta_completed]=ta_parts;
    if(ta_completed==ta_sections){
        int used=(ta_tail+TA_ARAM_BLOCK-1)/TA_ARAM_BLOCK;
        if(ta_release_storage(used)!=1)return -1;
        ta_sealed=true;(void)dnd_buffer_unhold(ta_stage);ta_stage=0;
    }
    return 1;
}
int animaltown_terrain_info(int section,int kind){
    if(tr_mode)return tr_info(section,kind);
    if(!ta_sealed||section<0||section>=ta_sections)return -1;
    return kind==0?ta_first[section]:kind==1?ta_first[section+1]-ta_first[section]:kind==2?ta_triangles[section]:-1;
}
int animaltown_terrain_kind(int entry){TaPart *p=ta_part(entry);return ta_sealed&&p?p->kind:-1;}
int animaltown_terrain_view(void){
    if(dnd_device_active()||dnd_raw_depth())return 0;
    int token=create(MESH,1,32);Resource *r=find(token,MESH);if(!r)return 0;
    free(r->allocation);r->allocation=NULL;r->data=NULL;return token;
}
int animaltown_terrain_unbind(int token){
    Resource *r=find(token,MESH);if(dnd_device_active()||dnd_raw_depth()||!r||r->allocation||r->bytes!=1||r->holds||r->geometry||r->commands)return -1;
    int previous=r->terrain_parent;terrain_detach(r);r->terrain_parent=0;r->data=NULL;r->vertices=r->indices=0;
    if(previous&&dnd_buffer_unhold(previous))return -1;
    dnd_draw_backend_mesh_changed();return 1;
}
static int ta_bind_view(Resource *r,TaPart *p,int index){
    if(p->cache<0)return -1;
    int offset=p->cache*TA_BLOCK,parent=ta_cache_token(offset);
    Resource *cache=find(parent,BUFFER);if(!cache)return -1;
    if(r->terrain_entry==index+1)return 1;
    int previous=r->terrain_parent;
    if(previous!=parent&&dnd_buffer_hold(parent))return -1;
    terrain_detach(r);p->users++;
    r->terrain_entry=index+1;r->terrain_parent=parent;r->data=cache->data+ta_cache_offset(offset);r->vertices=p->vertices;r->indices=p->indices;r->format=p->format;
    r->uniform_color=p->uniform!=0;r->mesh_color=p->color;r->dynamic=0;
    if(previous&&previous!=parent)(void)dnd_buffer_unhold(previous);
    ta_bindings++;dnd_draw_backend_mesh_changed();return 1;
}
/* Existing save-time cache API shares the same private owner/lifetime guards. */
int animaltown_terrain_cache(int enabled){
    if(enabled!=0&&enabled!=1)return -1;
    return enabled?animaltown_terrain_resume():animaltown_terrain_suspend();
}
static int ta_free_block(int blocks){
    int run=0;
    for(int i=0;i<ta_capacity/TA_BLOCK;i++){if(!ta_cache_offset(i*TA_BLOCK))run=0;if(ta_used[i])run=0;else if(++run==blocks)return i+1-blocks;}
    return -1;
}
int animaltown_terrain_bind(int token,int index){
    if(tr_mode)return -1; /* Regional travel never performs a blocking read. */
    Resource *r=find(token,MESH);TaPart *p=ta_part(index);Resource *cache=find(ta_cache,BUFFER);
    if(dnd_device_active()||dnd_raw_depth()||!ta_sealed||ta_pending_view||!r||r->holds||r->geometry||r->commands||r->allocation||r->bytes!=1||!p||!cache)return -1;
    if(r->terrain_entry==index+1)return 1;
    if(p->cache<0){
        int blocks=(ta_size(p)+TA_BLOCK-1)/TA_BLOCK,first=ta_free_block(blocks);if(first<0)return -2;
        uint32_t started=animaltown_profile_clock();
        int rc=ta_dma(p->offset,ta_cache_token(first*TA_BLOCK),ta_cache_offset(first*TA_BLOCK),ta_size(p),0);
        ta_sync_us+=animaltown_profile_clock()-started;if(rc!=1)return -3;
        ta_sync_reads++;ta_sync_bytes+=(uint32_t)ta_size(p);
        memset(ta_used+first,1,(size_t)blocks);p->cache=first;ta_live+=blocks*TA_BLOCK;if(ta_live>ta_peak)ta_peak=ta_live;ta_reads++;
    }
    return ta_bind_view(r,p,index);
}
static int ta_advance_bind(int token,int index,TaPart *p){
    int size=ta_size(p);
    while(ta_pending_bytes<size){
        int offset=p->offset+ta_pending_bytes;
        int bytes=tr_mode?size-ta_pending_bytes:ta_transfer_size(offset,size-ta_pending_bytes);
        if(tr_mode&&bytes>8192)bytes=8192;
        if(!ta_request){
            int dest=ta_pending_block*TA_BLOCK+ta_pending_bytes;
            int request=tr_mode?tr_transfer(index,offset,ta_cache_token(dest),ta_cache_offset(dest),bytes):ta_transfer(offset,ta_cache_token(dest),ta_cache_offset(dest),bytes,0);
            if(request==-EAGAIN)return 0;
            if(request<1){ta_clear_pending(false);return -3;}
            ta_request=request;
        }
        int rc=dnd_aram_request_poll(ta_request);
        if(rc==0)return 0;
        ta_request=0;
        /* A terminal poll releases the DMA holds. Check the owners before
         * requesting a second block or publishing the complete mesh. */
        if(rc!=1||!find(token,MESH)||!find(ta_cache_token(ta_pending_block*TA_BLOCK),BUFFER)){ta_clear_pending(false);return -3;}
        ta_pending_bytes+=bytes;
    }
    int block=ta_pending_block,blocks=ta_pending_blocks;
    ta_clear_pending(true);
    Resource *r=find(token,MESH);
    if(!r){memset(ta_used+block,0,(size_t)blocks);return -1;}
    p->cache=block;ta_live+=blocks*TA_BLOCK;if(ta_live>ta_peak)ta_peak=ta_live;ta_reads++;
    return ta_bind_view(r,p,index);
}
/* Polling publication for resume/prefetch. The view keeps its former mesh
 * until every part of a transfer, including a split at an ARAM boundary, lands. */
int animaltown_terrain_bind_step(int token,int index){
    if(dnd_device_active()||dnd_raw_depth()||!ta_sealed)return -1;
    TaPart *p=ta_part(index);
    if(ta_pending_view){
        if(token!=ta_pending_view||index!=ta_pending_entry)return 0;
        if(!p)return animaltown_terrain_cancel_bind()==0?0:-3;
        return ta_advance_bind(token,index,p);
    }
    Resource *r=find(token,MESH),*cache=find(ta_cache,BUFFER);
    if(!r||r->holds||r->geometry||r->commands||r->allocation||r->bytes!=1||!p||!cache)return -1;
    if(r->terrain_entry==index+1)return 1;
    if(p->cache>=0)return ta_bind_view(r,p,index);
    int blocks=(ta_size(p)+TA_BLOCK-1)/TA_BLOCK,first=ta_free_block(blocks);if(first<0)return -2;
    memset(ta_used+first,1,(size_t)blocks);r->holds++;
    ta_pending_view=token;ta_pending_entry=index;ta_pending_block=first;ta_pending_blocks=blocks;
    return ta_advance_bind(token,index,p);
}
int animaltown_terrain_stat(int kind){
    if(tr_mode&&kind>=16&&kind<=18)return tr_stat(kind);
    if(tr_mode&&kind==5)return tr_bytes_stat();
    if(tr_mode&&kind==15)return tr_stat(kind);
    if(kind==11){int largest=0,run=0;for(int i=0;i<ta_capacity/TA_BLOCK;i++){if(!ta_cache_offset(i*TA_BLOCK))run=0;run=ta_used[i]?0:run+TA_BLOCK;if(run>largest)largest=run;}return ta_cache?largest:0;}
    if(kind==15)return ta_store_count*TA_ARAM_BLOCK;
    return kind==0?ta_bytes:kind==1?ta_parts:kind==2?ta_meta_count:kind==3?ta_completed:kind==4?(int)ta_bindings:kind==5?ta_tail:kind==6?(int)ta_reads:kind==7?ta_peak:kind==8?ta_capacity:kind==9?(ta_pending_view?1:0):kind==10?ta_live:kind==12?(int)ta_sync_reads:kind==13?(int)ta_sync_us:kind==14?(int)ta_sync_bytes:-1;
}
#include "native-terrain-regions.inc"
