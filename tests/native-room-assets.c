#include "dnd_model_internal.h"
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

bool dnd_device_active(void) { return false; }
int dnd_fs_close(int handle) { (void)handle; return 0; }

// Keep a whole floor or the complete furniture catalog live at once.
int main(int argc, char **argv) {
    assert(argc == 5 || argc == 10);
    int models[9], instances[9];
    unsigned total = 0;
    for (int i = 0; i < argc - 1; i++) {
        FILE *file = fopen(argv[i+1], "rb");
        assert(file && !fseek(file, 0, SEEK_END));
        long length = ftell(file);
        assert(length > 0 && length < 512*1024 && !fseek(file, 0, SEEK_SET));
        unsigned char *bytes = malloc(length);
        assert(bytes && fread(bytes, 1, length, file) == (size_t)length);
        fclose(file);
        models[i] = dnd_model_begin_data(bytes, length, 512*1024);
        free(bytes);
        assert(models[i]);
        DndModel *m = dnd_model_find(models[i], false);
        assert(m && m->ready && m->meshes == 1 && m->materials == 1);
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
    assert(total < 768*1024);
    for (int i = 0; i < argc-1; i++) {
        assert(dnd_model_instance_dispose(instances[i]) == 0);
        assert(dnd_model_dispose(models[i]) == 0);
    }
}
