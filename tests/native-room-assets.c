#include "dnd_model_internal.h"
#include "dnd_storage.h"
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

bool dnd_device_active(void) { return false; }
static const char *path;
static FILE *file;
static unsigned reads;
int dnd_fs_open(DndString *name, int mode, int access, int share) {
    (void)name;
    assert(!file && mode==3 && access==1 && share==1);
    file=fopen(path,"rb");
    return file!=NULL;
}
int64_t dnd_fs_length_native(int handle) {
    assert(handle==1 && !fseek(file,0,SEEK_END));
    long length=ftell(file);
    assert(length>0 && !fseek(file,0,SEEK_SET));
    return length;
}
int dnd_fs_read_native(int handle, void *target, int count) {
    assert(handle==1 && count>0 && count<=4096);
    reads++;
    return (int)fread(target,1,(size_t)count,file);
}
void dnd_fs_close(int handle) {
    assert(handle==1 && !fclose(file));
    file=NULL;
}

// Keep a whole floor or the complete furniture catalog live at once.
int main(int argc, char **argv) {
    assert(argc == 5 || argc == 10);
    int models[9], instances[9];
    unsigned total = 0;
    for (int i = 0; i < argc - 1; i++) {
        path=argv[i+1];
        reads=0;
        models[i]=dnd_model_begin(NULL,128*1024);
        assert(models[i]);
        int result;
        do { result=dnd_model_step(models[i]); } while(result==0);
        assert(result==1 && !file && reads);
        DndModel *m = dnd_model_find(models[i], false);
        assert(m && m->ready && m->meshes == 1 && m->materials == 1);
        assert(m->mesh->stride==16 && m->mesh->small_indices);
        assert(((uintptr_t)m->mesh->data & 31)==0);
        assert(m->mesh->data>=m->package && m->mesh->index<m->package+m->length);
        assert(m->material[0].two && m->material[0].mode == 2);
        assert(m->textures == (argc == 5 ? 1u : 0u));
        if (m->textures) {
            assert(m->texture[0].width == 64 && m->texture[0].height == 64);
            assert(m->texture[0].levels == 2 && m->texture[0].format == 14);
            assert(m->texture[0].data == dnd_model_find(models[0], false)->texture[0].data);
        }
        instances[i] = dnd_model_instance(models[i], 16*1024);
        assert(instances[i]);
        total += m->bytes + dnd_instance_find(instances[i])->bytes;
    }
    printf("%s cohort bytes %u\n", argv[1], total);
    assert(total < 180*1024);
    for (int i = 0; i < argc-1; i++) {
        assert(dnd_model_instance_dispose(instances[i]) == 0);
        assert(dnd_model_dispose(models[i]) == 0);
    }
}
