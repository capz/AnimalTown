"""Install the AnimalTown receive loop in the SDK's temporary libogc2 copy."""
import hashlib
from pathlib import Path
import shutil
import sys


def patch_driver(tree):
    driver = tree / 'lwip/arch/gc/netif/gcif.c'
    text = driver.read_text()
    if hashlib.sha256(text.encode()).hexdigest() != '8bdbbde33db59d41e0baf76c8ee679dc7506986e1c989475bcc8b86d52eb5759':
        raise ValueError('Review changed libogc2 BBA receive driver')
    text = text.replace('#define BBA_INIT_RHBP\t0x10', '').replace('static struct bba_descr cur_descr;', '')
    start = text.index('static err_t bba_start_rx(')
    finish = text.index('if(priv->flag&BBA_IR_RBFI)', start)
    # Retain the driver's buffer-full interrupt rearm after each batch.
    text = text[:start] + """static err_t bba_start_rx(struct netif *dev,u32 budget)
{
    struct bba_priv *priv = dev->state;
    bba_receive_frames(dev, budget);
    """ + text[finish:]
    receive = Path(__file__).with_name('native-bba-rx.inc').read_text()
    driver.write_text(text.replace('static void __bba_recv_init()', receive + 'static void __bba_recv_init()'))


def replace(text, old, new):
    if text.count(old) != 1:
        raise ValueError(f'Pinned BBA build changed at {old!r}')
    return text.replace(old, new)


def install(root):
    makefile = root / 'Makefile'
    builder = root / 'scripts/build_bba_overlay.py'
    # Keep the stock 2 * 1460 TCP window. Both console profiles reuse the
    # already verified EXI checkout, including during parallel make.
    make = replace(makefile.read_text(), 'DND_BBA_TCP_WINDOW_BYTES ?= 0',
                   'DND_BBA_TCP_WINDOW_BYTES := 2920')
    make = replace(make, 'scripts/build_bba_overlay.py --window',
                   'scripts/build_bba_overlay.py --source "$(or $(DND_EXI_SOURCE_DIR),build/exi-upstream)" --window')
    make = replace(make, '\t@bash scripts/build_exi_overlay.sh',
                   '\t@bash scripts/build_exi_overlay.sh\ndnd-bba: $(EXI_OVERLAY)')

    # The SDK caches libbba by builder hash. Include both inputs in that key.
    receive = Path(__file__).with_name('native-bba-rx.inc')
    digest = hashlib.sha256(Path(__file__).read_bytes() + receive.read_bytes()).hexdigest()
    script = replace(builder.read_text(), '    return destination',
                     f'    from animaltown_bba import patch_driver  # {digest}\n'
                     '    patch_driver(destination)\n    return destination')
    shutil.copyfile(__file__, builder.with_name('animaltown_bba.py'))
    shutil.copyfile(receive, builder.with_name(receive.name))
    builder.write_text(script)
    makefile.write_text(make)


if __name__ == '__main__':
    install(Path(sys.argv[1]))
