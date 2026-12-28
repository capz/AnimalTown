"""Backport the DNMD format reader to the pinned SDK until its next update.

Keep the model sampler, native size checks and both GX stages in sync with
DolphinDotNet. Patch the staged console and host-test copies only.
"""
from pathlib import Path


def patch_model_texture_format(root):
    for name,pairs in {
        'include/dnd_model_internal.h': [('  int wrap_s, wrap_t, linear, cache;', '''  int wrap_s, wrap_t;
  unsigned short linear, format;
  int cache;''')],
        'source/model.c': [
            ('    t->linear = (int)number(&r[3]);', '''    /* DNMD sampler word: legacy 0/1 = RGBA8, 0x0e00/01 = GX CMPR. */
    unsigned sampler = number(&r[3]);
    if ((sampler & ~1u) != 0 && (sampler & ~1u) != 0x0e00u)
      return false;
    t->linear = sampler & 1u;
    t->format = sampler > 1 ? 14 : 6;'''),
            ('t->wrap_t > 2 || t->linear < 0 || t->linear > 1)', 't->wrap_t > 2)'),
            ('      size += w * h * 4;', '''      size += t->format == 14 ? ((w + 7) / 8) * ((h + 7) / 8) * 32
                              : w * h * 4;''')],
        'source/model_graphics.c': [('GX_TF_RGBA8, (u8)tx->wrap_s','(u8)tx->format, (u8)tx->wrap_s'), ('GX_TF_RGBA8,(u8)tx->wrap_s','(u8)tx->format,(u8)tx->wrap_s')]
    }.items():
        path=Path(root)/name
        if not path.exists():continue
        text=path.read_text()
        for old,new in pairs:
            if text.count(old)!=1:raise ValueError('DNMD texture hook changed: '+old)
            text=text.replace(old,new)
        path.write_text(text)
