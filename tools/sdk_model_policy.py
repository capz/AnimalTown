"""Preserve AnimalTown's measured model admission and package layout."""
from pathlib import Path
import sys
from sdk_cmpr import patch_model_texture_format


def keep_original_model_package(text):
    # The SDK's optional compaction allocates a second package while the
    # caller's buffer and the parsed model are live. AnimalTown budgets the
    # existing peak and its retained-building path reads original DNMD offsets.
    allocation = (
        "  return m->length-length>=4096?"
        "dnd_model_alloc_uninitialized(length,&m->bytes,m->budget):NULL;"
    )
    if text.count(allocation) != 1:
        raise ValueError("Pinned SDK optional model-compaction hook changed")
    return text.replace(allocation, "  (void)length;\n  return NULL;")


if __name__ == "__main__":
    patch_model_texture_format(sys.argv[1])
    source = Path(sys.argv[1]) / "source" / "model.c"
    source.write_text(keep_original_model_package(source.read_text()))
