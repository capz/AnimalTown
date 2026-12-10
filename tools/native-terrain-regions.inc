/* Regional archive. Build in private staging, publish after asynchronous ARAM
 * writes, and recycle only regions with no GX aliases or pending transfers. */
#define TR_REGIONS 192
#define TR_PARTS TA_PAGE_PARTS
#define TR_STAGE (2*TA_STAGE)
#define TR_LIMIT (2*1024*1024)
#define TR_CHUNK 8192
#define TR_POOL_BYTES TA_ARAM_BLOCK
#define TR_POOLS (TR_LIMIT/TR_POOL_BYTES)
#define TR_UNIT 1024
typedef struct {int section,store,meta,count,bytes,triangles,offset,blocks;} TrRegion;
static TrRegion tr_regions[TR_REGIONS];
/* A few lazily acquired ARAM owners keep broker lookup and physical memory
 * sampling cheap. Regions independently own 1-KiB ranges within those owners. */
static int tr_pools[TR_POOLS],tr_pool_used[TR_POOLS],tr_reserved;
static unsigned char tr_used[TR_LIMIT/TR_UNIT];
static int tr_map[TA_SECTIONS],tr_input,tr_output,tr_descriptors;
static int tr_section=-1,tr_slot=-1,tr_count,tr_size,tr_groups,tr_group,tr_end;
static int tr_store,tr_meta,tr_request,tr_written,tr_phase,tr_bytes,tr_regions_live,tr_evictions;
static int tr_offset,tr_blocks;
static int tr_bytes_stat(void){return tr_bytes;}
static int tr_stat(int kind){
    if(kind==15)return tr_reserved;
    if(kind==17)return tr_regions_live;
    if(kind==18)return tr_evictions;
    int bytes=0,tokens[]={tr_input,tr_output,tr_descriptors};
    for(int i=0;i<3;i++){Resource *r=find(tokens[i],BUFFER);if(r)bytes+=r->bytes;}return bytes;
}
static TaPart *tr_part(int index){
    if(index<0||index>=TR_REGIONS*TR_PARTS)return NULL;
    TrRegion *region=&tr_regions[index/TR_PARTS];
    Resource *meta=find(region->meta,BUFFER);
    return meta&&index%TR_PARTS<region->count?(TaPart*)meta->data+index%TR_PARTS:NULL;
}
static void tr_free_buffer(int *token){Resource *r=find(*token,BUFFER);if(r){ta_bytes-=r->bytes;(void)dnd_draw_release(*token);}*token=0;}
static int tr_reserve(int bytes){
    int blocks=(bytes+TR_UNIT-1)/TR_UNIT;
    for(int pass=0;pass<2;pass++)for(int pool=0;pool<TR_POOLS;pool++){
        if((pass==0)!=!!tr_pools[pool])continue;
        int run=0,base=pool*(TR_POOL_BYTES/TR_UNIT);
        for(int i=0;i<TR_POOL_BYTES/TR_UNIT;i++){
            run=tr_used[base+i]?0:run+1;if(run<blocks)continue;
            if(!tr_pools[pool]){
                int store=dnd_aram_allocate(TR_POOL_BYTES);if(!store)return -2;
                if(dnd_aram_retain(store)){(void)dnd_aram_dispose(store);return -2;}
                tr_pools[pool]=store;tr_reserved+=TR_POOL_BYTES;
            }
            int first=i+1-blocks;memset(tr_used+base+first,1,(size_t)blocks);tr_pool_used[pool]+=blocks;
            tr_store=tr_pools[pool];tr_offset=first*TR_UNIT;tr_blocks=blocks;return 1;
        }
    }
    return -4;
}
static void tr_free_range(int store,int offset,int blocks){
    if(!store)return;
    for(int pool=0;pool<TR_POOLS;pool++)if(tr_pools[pool]==store){
        memset(tr_used+pool*(TR_POOL_BYTES/TR_UNIT)+offset/TR_UNIT,0,(size_t)blocks);
        tr_pool_used[pool]-=blocks;
        if(!tr_pool_used[pool]){
            (void)dnd_aram_release(store);(void)dnd_aram_dispose(store);
            tr_pools[pool]=0;tr_reserved-=TR_POOL_BYTES;
        }
        return;
    }
}
static int tr_cancel(void){
    if(tr_request){(void)dnd_aram_request_cancel(tr_request);if(dnd_aram_request_poll(tr_request)==0)return 0;tr_request=0;}
    tr_free_range(tr_store,tr_offset,tr_blocks);tr_store=tr_offset=tr_blocks=0;tr_free_buffer(&tr_meta);
    tr_section=tr_slot=-1;tr_count=tr_size=tr_groups=tr_group=tr_end=tr_written=tr_phase=0;
    return 1;
}
static int tr_workspace(void){
    if(tr_input&&tr_output&&tr_descriptors)return 1;
    tr_input=ta_buffer(TR_STAGE);tr_output=ta_buffer(TR_STAGE);
    tr_descriptors=ta_buffer(2*TR_PARTS*(int)sizeof(TaPart));
    if(tr_input&&tr_output&&tr_descriptors)return 1;
    tr_free_buffer(&tr_input);tr_free_buffer(&tr_output);tr_free_buffer(&tr_descriptors);return -2;
}
static int tr_suspend(void){
    if(tr_section>=0||tr_request)return -1;
    tr_free_buffer(&tr_input);tr_free_buffer(&tr_output);tr_free_buffer(&tr_descriptors);return 1;
}
static int tr_cleanup(void){
    if(tr_request)return -1;
    (void)tr_cancel();
    for(int i=0;i<TR_REGIONS;i++){
        TrRegion *r=&tr_regions[i];tr_free_range(r->store,r->offset,r->blocks);tr_free_buffer(&r->meta);
    }
    (void)tr_suspend();memset(tr_regions,0,sizeof(tr_regions));
    for(int i=0;i<TA_SECTIONS;i++)tr_map[i]=-1;
    tr_bytes=tr_regions_live=tr_evictions=0;return 1;
}
int animaltown_terrain_regions(int sections){
    if(animaltown_terrain_reset(0)!=1||sections<1||sections>TA_SECTIONS)return -1;
    tr_mode=true;ta_sections=sections;ta_sealed=true;
    for(int i=0;i<TA_SECTIONS;i++)tr_map[i]=-1;
    if(!ta_cache_allocate(false)){(void)animaltown_terrain_reset(0);return -2;}
    return 1;
}
int animaltown_terrain_begin_region(int section){
    if(!tr_mode||dnd_device_active()||dnd_raw_depth()||section<0||section>=ta_sections||tr_section>=0||tr_map[section]>=0)return -1;
    int slot=0;while(slot<TR_REGIONS&&tr_regions[slot].meta)slot++;
    if(slot==TR_REGIONS)return -4;
    int rc=tr_workspace();if(rc!=1)return rc;
    tr_section=section;tr_slot=slot;return 1;
}
/* No temporary mesh/resource handle or GPU upload: use the same validated SDK
 * vertex conversion as an ordinary mesh, directly into reusable CPU staging. */
int animaltown_terrain_append_region(int section,int kind,DndArray *source,int n,DndArray *indices,int m,int format){
    if(!tr_mode||dnd_device_active()||dnd_raw_depth()||section!=tr_section||tr_phase||kind<0||kind>=TA_KINDS||
       tr_count>=TR_PARTS||!source||n<1||n>65535||!array_range(source,0,n)||m<0||m>3*65535||(m?m:n)%3||
       (m&&(!indices||indices->element_size!=2||!array_range(indices,0,m))))return -1;
    int bytes=n*(int)sizeof(DndDrawVertex)+m*2,padded=(bytes+31)&~31;
    if(padded>TR_STAGE-tr_size)return -2;
    Resource *input=find(tr_input,BUFFER),*descriptors=find(tr_descriptors,BUFFER);if(!input||!descriptors)return -1;
    DndDrawVertex *v=(DndDrawVertex*)(input->data+tr_size);
    if(!vertices(source,0,n,format,v))return -1;
    if(m){uint16_t *out=(uint16_t*)(v+n);memcpy(out,indices->data,(size_t)m*2);for(int i=0;i<m;i++)if(out[i]>=n)return -1;}
    memset(input->data+tr_size+bytes,0,(size_t)(padded-bytes));
    uint32_t color=v[0].color;int uniform=1;for(int i=1;i<n;i++)if(v[i].color!=color){uniform=0;break;}
    TaPart part={tr_size,n,m,kind,format,color,uniform,-1,0};
    ((TaPart*)descriptors->data)[tr_count++]=part;tr_size+=padded;return 1;
}
static int tr_complete(int section){
    if(section!=tr_section||dnd_device_active()||dnd_raw_depth())return -1;
    Resource *descriptors=find(tr_descriptors,BUFFER),*input=find(tr_input,BUFFER),*output=find(tr_output,BUFFER);
    if(!descriptors||!input||!output)return -1;
    TaPart *original=(TaPart*)descriptors->data,*merged=original+TR_PARTS;
    if(!tr_phase){
        /* Classification is metadata only; payload copies/rebasing yield after
         * each group instead of synchronously reading/repacking ARAM. */
        for(int i=0;i<tr_count;i++){
            int g=0;while(g<tr_groups&&!ta_same(&original[i],&merged[g]))g++;
            if(g==tr_groups){merged[g]=original[i];merged[g].vertices=merged[g].indices=0;tr_groups++;}
            if(merged[g].vertices>65535-original[i].vertices||merged[g].indices>65535-original[i].indices)return -2;
            merged[g].vertices+=original[i].vertices;merged[g].indices+=original[i].indices;
        }
        tr_phase=1;return 2;
    }
    if(tr_group<tr_groups){
        TaPart *p=&merged[tr_group];int size=ta_size(p);if(size>TR_STAGE-tr_end)return -2;
        unsigned char *dst=output->data+tr_end;memset(dst,0,(size_t)size);int vertex=0,index=0;
        for(int i=0;i<tr_count;i++)if(ta_same(&original[i],p)){
            TaPart *q=&original[i];unsigned char *src=input->data+q->offset;
            memcpy(dst+(size_t)vertex*sizeof(DndDrawVertex),src,(size_t)q->vertices*sizeof(DndDrawVertex));
            uint16_t *out=(uint16_t*)(dst+(size_t)p->vertices*sizeof(DndDrawVertex));
            const uint16_t *in=(const uint16_t*)(src+(size_t)q->vertices*sizeof(DndDrawVertex));
            for(int j=0;j<q->indices;j++)out[index++]=(uint16_t)(in[j]+vertex);
            vertex+=q->vertices;
        }
        p->offset=tr_end;tr_end+=size;tr_group++;return 2;
    }
    if(tr_phase==1){
        if(tr_end>TR_LIMIT-tr_bytes)return -4;
        if(tr_end){
            int rc=tr_reserve(tr_end);if(rc!=1)return rc;
        }
        int meta_bytes=tr_groups?(int)(tr_groups*sizeof(TaPart)):32;
        tr_meta=ta_buffer(meta_bytes);if(!tr_meta){tr_free_range(tr_store,tr_offset,tr_blocks);tr_store=tr_offset=tr_blocks=0;return -2;}
        tr_phase=2;return 2;
    }
    if(tr_written<tr_end){
        int bytes=tr_end-tr_written;if(bytes>TR_CHUNK)bytes=TR_CHUNK;
        if(!tr_request){
            int request=dnd_aram_request_native(tr_store,tr_offset+tr_written,tr_output,tr_written,bytes,1,0);
            if(request==-EAGAIN)return 0;
            if(request<1)return -3;
            tr_request=request;
        }
        int rc=dnd_aram_request_poll(tr_request);if(rc==0)return 0;tr_request=0;if(rc!=1)return -3;
        tr_written+=bytes;return 2;
    }
    Resource *meta=find(tr_meta,BUFFER);if(!meta)return -1;
    if(tr_groups)memcpy(meta->data,merged,(size_t)tr_groups*sizeof(TaPart));
    int triangles=0;for(int i=0;i<tr_groups;i++)triangles+=(merged[i].indices?merged[i].indices:merged[i].vertices)/3;
    TrRegion region={section,tr_store,tr_meta,tr_groups,tr_end,triangles,tr_offset,tr_blocks};
    tr_regions[tr_slot]=region;tr_map[section]=tr_slot;tr_bytes+=tr_end;tr_regions_live++;
    ta_parts+=tr_groups;ta_completed=tr_regions_live;
    tr_store=tr_meta=tr_offset=tr_blocks=0;(void)tr_cancel();return 1;
}
int animaltown_terrain_drop_region(int section){
    if(!tr_mode||dnd_device_active()||dnd_raw_depth()||section<0||section>=ta_sections)return -1;
    int slot=tr_map[section];if(slot<0)return 1;
    TrRegion *region=&tr_regions[slot];int first=slot*TR_PARTS;
    if(ta_pending_view&&ta_pending_entry>=first&&ta_pending_entry<first+region->count)return 0;
    for(int i=0;i<region->count;i++){TaPart *p=tr_part(first+i);if(!p||p->users||p->cache>=0)return 0;}
    ta_parts-=region->count;tr_bytes-=region->bytes;
    tr_free_range(region->store,region->offset,region->blocks);tr_free_buffer(&region->meta);memset(region,0,sizeof(*region));
    tr_map[section]=-1;tr_regions_live--;ta_completed=tr_regions_live;tr_evictions++;return 1;
}
static int tr_info(int section,int kind){
    if(section<0||section>=ta_sections)return -1;
    int slot=tr_map[section];if(slot<0)return kind==3?0:-1;
    TrRegion *r=&tr_regions[slot];return kind==0?slot*TR_PARTS:kind==1?r->count:kind==2?r->triangles:kind==3?1:-1;
}
static int tr_transfer(int entry,int offset,int buffer,int destination,int bytes){
    TrRegion *r=&tr_regions[entry/TR_PARTS];
    return dnd_aram_request_native(r->store,r->offset+offset,buffer,destination,bytes,0,0);
}
int animaltown_terrain_cancel_region(void){if(dnd_device_active()||dnd_raw_depth())return -1;return tr_cancel();}
