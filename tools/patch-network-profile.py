"""Bind bounded, game-owned metrics to the pinned SDK network entry points.

Only the generated managed translation unit aliases SDK calls. SDK internals
retain their normal calls, arguments, error paths and execution-gate ownership.
"""
from pathlib import Path
import re
import shutil
import sys


OPERATIONS = {
    'dnd_net_start': ('int', 'int', 'int', 'int'),
    'dnd_net_status': (),
    'dnd_net_open': ('int',),
    'dnd_net_bind': ('int', 'int', 'int'),
    'dnd_net_listen': ('int', 'int'),
    'dnd_net_accept': ('int', 'DndArray*'),
    'dnd_net_connect': ('int', 'int', 'int'),
    'dnd_net_connected': ('int',),
    'dnd_net_read': ('int', 'DndArray*', 'int', 'int', 'DndArray*'),
    'dnd_net_write': ('int', 'DndArray*', 'int', 'int', 'int', 'int'),
    'dnd_net_endpoint': ('int', 'DndArray*', 'int'),
    'dnd_net_option': ('int', 'int', 'int'),
    'dnd_net_close': ('int',),
    'dnd_net_stop': (),
    'dnd_net_tls_configure': ('DndArray*', 'DndArray*', 'int64_t'),
    'dnd_net_tls_configure_local_clock': ('DndArray*', 'DndArray*', 'int64_t'),
    'dnd_net_tls_reset': (),
    'dnd_net_tls_random': ('int', 'DndArray*', 'int', 'int'),
    'dnd_net_tls_start': ('int', 'DndString*'),
    'dnd_net_tls_handshake': ('int',),
}
EXCLUDED = {'dnd_net_time', 'dnd_net_error', 'dnd_net_tls_error',
            'dnd_net_failure', 'dnd_net_failure_code'}
MARKER = 'ANIMALTOWN_NETWORK_PROFILE_BINDINGS'


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def argument_types(arguments):
    if arguments.strip() == 'void':
        return ()
    result = []
    for argument in arguments.split(','):
        # SDK public declarations name their arguments. Remove that one name,
        # keeping the complete scalar/pointer type for the ABI assertion.
        argument = re.sub(r'\b[A-Za-z_]\w*\s*$', '', argument.strip()).strip()
        result.append(re.sub(r'\s+', '', argument))
    return tuple(result)


def patch(root):
    root = Path(root)
    generated_path = root / 'source/generated_program.c'
    generated = generated_path.read_text()
    require(MARKER not in generated, 'Network profile bindings were applied twice')
    network = (root / 'source/network.c').read_text()
    tls_path = root / 'source/tls.c'
    tls = tls_path.read_text()
    declarations = ((root / 'include/dnd_network.h').read_text() + '\n' +
                    (root / 'include/dnd_tls.h').read_text())
    prototypes = {name: argument_types(arguments) for name, arguments in
                  re.findall(r'\bint\s+(dnd_net_\w+)\(([^)]*)\);', declarations)}
    require(set(prototypes) == set(OPERATIONS) | (EXCLUDED - {'dnd_net_failure'}),
            'Pinned SDK network entry set changed')
    for name, types in OPERATIONS.items():
        require(prototypes.get(name) == types, 'Pinned SDK network ABI changed: ' + name)
    calls = set(re.findall(r'\b(dnd_net_\w+)\s*\(', generated))
    require(calls <= set(OPERATIONS) | EXCLUDED,
            'Generated program has an unreviewed network entry: ' + ', '.join(sorted(calls - set(OPERATIONS) - EXCLUDED)))
    require('Managed service/application accesses are serialized by the execution gate.' in network,
            'Pinned SDK network serialization contract changed')
    require('dnd_async_native_begin' not in network + tls,
            'Pinned SDK TLS/network bridge releases its execution gate')
    require(network.count('static NetSlot slots[NET_SLOTS];') == 1,
            'Pinned SDK network bridge ownership changed')
    require(tls.count('unsigned char *pem=malloc((size_t)ca->length+1);') == 1 and
            tls.count('free(pem);') == 1,
            'Pinned SDK PEM allocation ownership changed')

    # The SDK invokes this phony target for every build. Its cache identity
    # includes the complete configuration bytes, so a previous archive cannot
    # silently retain the uninstrumented allocator macros.
    make = (root / 'Makefile').read_text()
    require('-ldndtls' in make or not (calls & set(OPERATIONS)),
            'Generated network entries require the SDK online feature')
    if '-ldndtls' in make:
        require('.PHONY: dnd-tls' in make and
                '--config include/dnd_tls_config.h' in make,
                'Pinned SDK TLS build dependency changed')
        builder = (root / 'scripts/build_tls.py').read_text()
        require('hashlib.sha256(config.read_bytes()).hexdigest()' in builder and
                "stamp.read_text()==identity:return" in builder,
                'Pinned SDK TLS cache does not include configuration identity')

    config_path = root / 'include/dnd_tls_config.h'
    config = config_path.read_text()
    require(config.rstrip().endswith('#endif') and
            'MBEDTLS_PLATFORM_CALLOC_MACRO' not in config and
            'MBEDTLS_PLATFORM_FREE_MACRO' not in config,
            'Pinned SDK TLS platform allocator configuration changed')
    config = config.rstrip()[:-len('#endif')] + '''/* Game-owned requested-byte accounting; preserves the native allocator. */
#include <stddef.h>
void *animaltown_tls_profile_calloc(size_t count,size_t bytes);
void animaltown_tls_profile_free(void *pointer);
#ifndef MBEDTLS_PLATFORM_C
#define MBEDTLS_PLATFORM_C
#endif
#ifndef MBEDTLS_PLATFORM_MEMORY
#define MBEDTLS_PLATFORM_MEMORY
#endif
#define MBEDTLS_PLATFORM_CALLOC_MACRO animaltown_tls_profile_calloc
#define MBEDTLS_PLATFORM_FREE_MACRO animaltown_tls_profile_free
#endif
'''
    tls = '#include "native-network-profile.h"\n' + tls
    tls = tls.replace('unsigned char *pem=malloc((size_t)ca->length+1);',
                      'unsigned char *pem=animaltown_tls_profile_malloc((size_t)ca->length+1);')
    tls = tls.replace('free(pem);', 'animaltown_tls_profile_free(pem);')
    aliases = '\n'.join('#define ' + name + ' animaltown_profile_' + name[4:]
                        for name in OPERATIONS)
    generated = ('#include "native-network-profile.h"\n#define ' + MARKER + ' 1\n' +
                 aliases + '\n' + generated)
    here = Path(__file__).resolve().parent
    shutil.copyfile(here / 'native-network-profile.h', root / 'include/native-network-profile.h')
    shutil.copyfile(here / 'native-network-profile.c', root / 'source/animaltown_network_profile.c')
    generated_path.write_text(generated)
    config_path.write_text(config)
    tls_path.write_text(tls)
    print('Network metrics: 14 socket/DHCP and 6 TLS SDK entries; bounded requested-byte ledger; no libogc ownership claim')


if __name__ == '__main__':
    patch(Path(sys.argv[1]))
