"""Bind only the explicit staging factory to the protected managed span."""
import re


def bind_save_staging(text):
    factory = r'intptr_t dnd_value_AnimalTown_Domain_AnimalTown_SaveStaging_Allocate_[a-z0-9]+\([^)]*\) \{.*?\n\}'
    functions = list(re.finditer(factory, text, re.S))
    if len(functions) != 1:
        raise ValueError('Expected one reachable SaveStaging.Allocate')
    match = functions[0]
    body, count = re.subn(r'dnd_managed_array_new_typed\(dnd_value_heap, \(uint32_t\)(\w+), 1u, &DND_TYPE_BYTE, false\)',
                          r'animaltown_save_array(dnd_value_heap, (uint32_t)\1)', match[0])
    if count != 1:
        raise ValueError('Save staging byte-array ABI changed')
    return ('#include "dnd_managed.h"\nextern DndArray *animaltown_save_array(DndManagedHeap*,uint32_t);\n'
            + text[:match.start()] + body + text[match.end():])


def patch_legacy_pages(root):
    # Reuse the pinned SDK parser for the DNDSAVE1 header and mount checks.
    bridge = root / 'include/dnd_card_blocks_bridge.inc'
    text = bridge.read_text()
    anchor = '  extern int dnd_gc_card_blocks_io('
    if text.count(anchor) != 1:
        raise ValueError('Pinned card storage bridge changed')
    bridge.write_text('static bool save_header(int,const char*,uint32_t*,uint32_t*);\n' +
                      text.replace(anchor, """  if(operation==5){
    extern int animaltown_card_read_at(int,const char*,void*,int,int);
    uint32_t length,offset;
    if(data->length!=8192||data->elements_are_references||block<0||identity<=block||
       !save_header(d,n,&length,&offset)||length!=(uint32_t)identity||
       offset>(uint32_t)INT_MAX-length)return -EINVAL;
    int count=identity-block;
    return animaltown_card_read_at(d,n,data->data,count<8192?count:8192,(int)offset+block);
  }
""" + anchor))


def patch_card_creation(root):
    # Allocate the real scratch page before CARD_Create can mutate the
    # directory. On existing records the open handle still needs closing.
    blocks = root / 'include/dnd_card_blocks.inc'
    text = blocks.read_text()
    old = """    rc=CARD_Create(slot,name,(page+2)*8192,&file);
  }
  if(rc<0)return card_errno(rc);
  int physical=file.len;
  unsigned char *block=memalign(32,8192);if(!block){CARD_Close(&file);return -ENOMEM;}"""
    if text.count(old) != 1:
        raise ValueError('Pinned card creation scratch allocation changed')
    blocks.write_text(text.replace(old, """  }else if(rc<0)return card_errno(rc);
  unsigned char *block=memalign(32,8192);
  if(!block){if(!creating)CARD_Close(&file);return -ENOMEM;}
  if(creating){
    rc=CARD_Create(slot,name,(page+2)*8192,&file);
    if(rc<0){free(block);return card_errno(rc);}
  }
  int physical=file.len;"""))


if __name__ == '__main__':
    from pathlib import Path
    import sys
    root = Path(sys.argv[1])
    patch_card_creation(root)
    patch_legacy_pages(root)
