"""Instrument a disposable patched AnimalTown native bundle before make."""
import argparse
from pathlib import Path
import re


def replace(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f'Unexpected SDK or AOT output at {old!r}')
    return text.replace(old, new)


def instrument(code):
    # Limit the override to the winter branch of DebugWeather.Update.
    weather = re.search(r'intptr_t dnd_value_\w+_DebugWeather_Update_\w+\([^;]+?\) \{.*?\n\}', code, re.S)
    body = weather.group()
    tail = body.rindex('uint8_t value=')
    body = body[:tail] + 'uint8_t value=1;' + body[body.index(';', tail)+1:]
    code = replace(code, weather.group(), body)
    renderer = re.search(r'intptr_t dnd_value_\w+_RainRenderer_Draw_\w+\([^;]+?\) \{.*?\n\}', code, re.S)
    draw = re.search(r'  \(void\)dnd_value_\w+_RainRenderer_set_SnowDrawn_\w+\(\w+, (\w+)\);', renderer.group())
    code = replace(code, draw.group(), draw.group() + f'\n  winter_draw({draw[1]});')
    move = re.search(r'  (\w+) = dnd_value_\w+_PlayerMovement_Move_\w+\((.*?)\);', code)
    state, room, x, y, _, run, *_ = move[2].split(', ')
    # Read the same two position fields used by the game's movedByInput test.
    following = code[move.end():move.end()+3400]
    offsets = re.findall(r'float value;memcpy\(&value,\(\(uint8_t\*\)\w+\+sizeof\(DndObject\)\+0\+(\d+)\)', following)
    if len(offsets) < 2 or int(offsets[1]) != int(offsets[0])+4:
        raise ValueError('Player position layout changed')
    code = replace(code, move.group(), f"""
  float winter_before[2], winter_after[2];
  int winter_run = {run};
  if (!{room}) winter_input(&{x}, &{y}, &winter_run);
  {run} = winter_run;
  memcpy(winter_before, (uint8_t*){state}+sizeof(DndObject)+{offsets[0]}, sizeof winter_before);
{move.group()}
  memcpy(winter_after, (uint8_t*){state}+sizeof(DndObject)+{offsets[0]}, sizeof winter_after);
  winter_moved(memcmp(winter_before, winter_after, sizeof winter_before) != 0);""")
    return '''#pragma GCC optimize ("Os")
extern void winter_input(double *, double *, int *);
extern void winter_moved(int);
extern void winter_draw(int);
''' + code


def prepare(root, count, aa=False):
    gx = root/'source/graphics_gx.c'
    display = root/'include/dnd_display_gx.inc'
    program = root/'source/generated_program.c'
    marker = root/'winter-original'
    if not marker.exists():
        generated = instrument(program.read_text())
        marker.mkdir()
        for file in (gx, display):
            (marker/file.name).write_bytes(file.read_bytes())
        program.write_text(generated)
    c = (marker/gx.name).read_text()
    h = (marker/display.name).read_text()
    h = replace(h, 'if(aa<0)aa=display_aa_mode;', 'aa=2;' if aa else 'aa=0;')
    probe = Path(__file__).with_name('probe.inc').read_text()
    include = '#include "dnd_display_gx.inc"'
    c = replace(c, include, include+'\n'+probe)
    c = replace(c, 'if(copy){GX_CopyDisp', 'if(copy){if(winter_tick) winter_clears++; GX_CopyDisp')
    c = replace(c, 'dnd_performance_clear_completed();fb^=1;', 'winter_present();dnd_performance_clear_completed();fb^=1;')
    if aa:
        copy = 'GX_CopyDisp((unsigned char*)xfb[fb]+(aa_part?640*240*2:0),GX_TRUE);'
        c = replace(c, copy, 'winter_part(aa_part);' + copy)
    if count == 1:
        c = replace(c, '*second=allocate_display_framebuffer(mode)', '*second=first')
        c = replace(c, 'free(first);free(second);', 'free(first);')
        h = replace(h, 'void *b=reuse?MEM_K1_TO_K0(xfb[1]):allocate_display_framebuffer(&storage);', 'void *b=a;')
        h = replace(h, 'free(a);free(b);', 'free(a);')
        h = replace(h, 'void *old_a=xfb[0],*old_b=xfb[1];', 'void *old_a=xfb[0];')
        h = replace(h, 'free(MEM_K1_TO_K0(old_b));', '')
    if count == 1 and not aa:
        # Wait once per frame, after rendering and before copying into live scanout.
        c = replace(c, 'GX_SetColorUpdate(GX_TRUE);GX_CopyDisp(xfb[fb],GX_TRUE);',
                    'GX_SetColorUpdate(GX_TRUE);GX_DrawDone();VIDEO_WaitVSync();GX_CopyDisp(xfb[fb],GX_TRUE);')
        c = replace(c, 'vi_at=gettime();VIDEO_WaitVSync();', 'vi_at=gettime();')
    gx.write_text(c)
    display.write_text(h)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bundle', type=Path)
    parser.add_argument('buffers', type=int, choices=[1, 2])
    parser.add_argument('--aa', action='store_true', help='Use full-resolution two-pass AA')
    args = parser.parse_args()
    prepare(args.bundle, args.buffers, args.aa)
