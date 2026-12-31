"""Detach only owned DNMD read I/O in generated native copies, never model state."""
from pathlib import Path
import sys
from sdk_static_buildings import patch_static_buildings

root=Path(sys.argv[1])
storage_path=root/'source/storage.c';model_path=root/'source/model.c';async_path=root/'source/async_runtime.c'
storage=storage_path.read_text();model=model_path.read_text();async_source=async_path.read_text()
marker='animaltown_model_read_native'
assert marker not in storage and marker not in model, 'Model I/O patch already applied'

def function(source,signature):
    assert source.count(signature)==1, 'Pinned native function changed: '+signature
    start=source.index(signature);end=source.index('\n}',start)+2
    return source[start:end]

native_begin=function(async_source,'int dnd_async_native_begin(void) {')
assert native_begin=='''int dnd_async_native_begin(void) {
    if (!running) return -1;
    if (owner != 1 || critical_depth[owner] != 0) {
        dnd_exception_throw(DND_EXCEPTION_INVALID_OPERATION, "Native background work requires the service executor outside class initialization.");
        return -1;
    }
    dnd_context_suspend(&contexts[1]);
    unlock(&gate);
    return 1;
}''', 'Pinned service-executor native gate changed'
context_bridge='''/* Queried with the execution gate held. Keep private scheduler state here,
 * rather than exporting it or throwing for ordinary synchronous callers. */
int animaltown_model_io_can_detach(void) {
  return running && owner == 1 && critical_depth[owner] == 0;
}
'''
assert 'animaltown_model_io_can_detach' not in async_source

read=function(storage,'int dnd_fs_read_native(int token, void *data, int count) {')
assert read=='''int dnd_fs_read_native(int token, void *data, int count) {
  storage_barrier();
  FileHandle *h = handle(token);
  if (!h) return -1;
  if (!data || count < 0 || !(h->access & 1)) { fail(EINVAL, "Invalid native read."); return -1; }
  ssize_t n;
  do { n = aligned_read(h->fd, data, (size_t)count); } while (n < 0 && errno == EINTR);
  if (n < 0) { fail(errno, "Read failed."); return -1; }
  return (int)n;
}''', 'Pinned native read boundary changed'
barrier=function(storage,'static void storage_barrier(void) {\n')
assert barrier=='''static void storage_barrier(void) {
    while(atomic_load_explicit(&asset_io_busy,memory_order_acquire)) {
        if(dnd_async_wait_external)dnd_async_wait_external();
    }
}''', 'Pinned storage exclusion changed'
assert storage.count('static atomic_uint asset_io_busy;')==1
for signature in ('void dnd_fs_close(int token) {','void dnd_storage_unmount(int d) {',
                  'void dnd_storage_shutdown(void) {','int64_t dnd_fs_seek(int token, int64_t offset, int origin) {'):
    body=function(storage,signature)
    assert body.splitlines()[1].strip()=='storage_barrier();', 'File lifetime no longer uses storage exclusion: '+signature
aligned=function(storage,'static ssize_t aligned_read(int fd, void *data, size_t count) {')
assert aligned=='''static ssize_t aligned_read(int fd, void *data, size_t count) {
  _Alignas(32) unsigned char buffer[4096];
  if (count > sizeof(buffer))
    count = sizeof(buffer);
  ssize_t rc = read(fd, buffer, count);
  if (rc > 0)
    memcpy(data, buffer, (size_t)rc);
  return rc;
}''', 'Detached read must touch only its fd, stack and owned native destination'

step=function(model,'int dnd_model_step(int token) {')
legacy_step='''int dnd_model_step(int token) {
  DndModel *m = dnd_model_find(token, false);
  if (!m || m->ready || !m->file)
    return -1;
  unsigned n = m->length - m->position;
  if (n > 4096)
    n = 4096;
  int got = dnd_fs_read_native(m->file, m->package + m->position, (int)n);
  if (got <= 0)
    return -1;
  m->position += (unsigned)got;
  if (m->position < m->length)
    return 0;
  int file = m->file;
  m->file = 0;
  dnd_fs_close(file);
  if (!validate(m, m->package, false))
    return -1;
  m->hash = dnd_model_hash(m->package, m->length);
  m->ready = true;
  return 1;
}'''
compaction_step=legacy_step.replace(
    '  m->ready = true;',
    '  model_compact_package(m,&m->package);\n  m->ready = true;')
assert step in (legacy_step, compaction_step), 'Pinned DNMD owner/publication sequence changed'
if step==compaction_step:
    # SDK 398 adds this call before publication, outside the detached read.
    # AnimalTown's model policy must have disabled the extra package allocation.
    allocate=function(model,'static unsigned char *model_compact_allocate(DndModel *m) {')
    assert allocate=='''static unsigned char *model_compact_allocate(DndModel *m) {
#if defined(DND_MODEL_PACKAGE_COMPACTION) && DND_MODEL_PACKAGE_COMPACTION
  unsigned length=model_compact_length(m);
  /* Admission counts both copies against the model's native budget. That
   * budget cannot see caller-owned buffers or other live resources, so only
   * opt-in builds may create the second package. Tiny textures never repay it. */
  (void)length;
  return NULL;
#else
  (void)m;
  return NULL;
#endif
}''', 'Pinned model compaction allocation must remain disabled'

helper='''extern int animaltown_model_io_can_detach(void);
/* Only the hidden, pending DNMD load owns this native package pointer.
 * Cancellation disposes it after this call returns. Other storage operations
 * wait on the existing exclusion before closing/seeking/unmounting its fd. */
int animaltown_model_read_native(int token, void *data, int count) {
  if (!animaltown_model_io_can_detach())
    return dnd_fs_read_native(token, data, count);
  storage_barrier();
  FileHandle *h = handle(token);
  if (!h) return -1;
  if (!data || count < 0 || !(h->access & 1)) {
    fail(EINVAL, "Invalid native read.");return -1;
  }
  int fd = h->fd;
  atomic_store_explicit(&asset_io_busy, 1, memory_order_release);
  int context = dnd_async_native_begin();
  if (context < 0) {
    atomic_store_explicit(&asset_io_busy, 0, memory_order_release);return -1;
  }
  /* No managed exceptions, handles or model/texture globals while detached. */
  ssize_t n;
  do { n = aligned_read(fd, data, (size_t)count); } while (n < 0 && errno == EINTR);
  int error = n < 0 ? errno : 0;
  dnd_async_native_end(context);
  /* Retain exclusion until reacquisition; close/unmount can now proceed. */
  atomic_store_explicit(&asset_io_busy, 0, memory_order_release);
  if (n < 0) {fail(error, "Read failed.");return -1;}
  return (int)n;
}
'''
# Keep the sole 4096-byte bounce buffer in the section loader's read frame.
# The same guarded file/barrier protocol then works with either executor.
page='''int animaltown_model_read_page(int token, void *page, int count) {
  storage_barrier();
  FileHandle *h = handle(token);
  if (!h) return -1;
  if (!page || ((uintptr_t)page & 31u) || count < 1 || count > 4096 || !(h->access & 1)) {
    fail(EINVAL, "Invalid native page read.");return -1;
  }
  int fd = h->fd, context = 0;
  if (animaltown_model_io_can_detach()) {
    atomic_store_explicit(&asset_io_busy, 1, memory_order_release);
    context = dnd_async_native_begin();
    if (context < 0) {
      atomic_store_explicit(&asset_io_busy, 0, memory_order_release);return -1;
    }
  }
  ssize_t n;
  do { n = read(fd, page, (size_t)count); } while (n < 0 && errno == EINTR);
  int error = n < 0 ? errno : 0;
  if (context) {
    dnd_async_native_end(context);
    atomic_store_explicit(&asset_io_busy, 0, memory_order_release);
  }
  if (n < 0) {fail(error, "Read failed.");return -1;}
  return (int)n;
}
'''
includes=root/'include';assert includes.is_dir()
(includes/'native-model-io.inc').write_text(helper)
(includes/'native-static-page.inc').write_text(page)
# The concurrency fixture executes this exact production exclusion loop too.
(includes/'native-model-io-barrier-fixture.inc').write_text(barrier+'\n')
async_source=async_source.replace(native_begin,context_bridge+'\n'+native_begin,1)
# Exercise the exact private-state predicate from the patched implementation.
(includes/'native-model-io-context-fixture.inc').write_text(function(async_source,'int animaltown_model_io_can_detach(void) {')+'\n')
async_path.write_text(async_source)
storage_path.write_text(storage.replace(read,read+'''
#include "native-model-io.inc"
#if defined(ANIMALTOWN_STATIC_RETAIN_CANDIDATE) && ANIMALTOWN_STATIC_RETAIN_CANDIDATE
#include "native-static-page.inc"
#endif''',1))
model=model.replace(step,step.replace('dnd_fs_read_native(',marker+'(',1),1)
model_path.write_text('extern int animaltown_model_read_native(int,void*,int);\n'+patch_static_buildings(root,model))
print('DNMD I/O: owned bounded read releases service gate; storage lifetime, errors and model publication remain serialized')
