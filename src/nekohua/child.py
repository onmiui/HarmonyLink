# SPDX-License-Identifier: GPL-3.0-only
"""Child process that runs anDrop's Huawei Share send probe on Windows.

Loaded either by ``send_runner.py`` (source checkout) or by
``NekoHua.exe __probe-send`` (frozen build).  The probe is loaded by file path
(its module name contains a dash) after the compat shims are installed, so
``/usr/bin/nc``, ``/sbin/route`` and ``os.read(socket)`` all work.
Arguments are passed through verbatim.
"""
import json
import sys
from pathlib import Path

from . import bootstrap

bootstrap.setup()

import network_routes  # noqa: E402
import wincompat  # noqa: E402
from . import probe  # noqa: E402


def option(argv, name, default=None):
    for index, item in enumerate(argv):
        if item == name and index + 1 < len(argv):
            return argv[index + 1]
        if item.startswith(name + '='):
            return item.split('=', 1)[1]
    return default


def main(argv):
    peer = option(argv, '--peer-ip')
    if peer:
        try:
            network_routes.pin_en0(peer)
        except Exception:  # noqa: BLE001 - probe reports interface errors itself
            pass
    module = probe.transfer_probe()
    # Windows-safe identity loader (upstream uses O_NOFOLLOW/getuid).
    module.auth.load_identity_key = wincompat.identity_load
    sys.argv = ['huawei-transfer-probe.py', *argv]
    try:
        module.main()
    except SystemExit as error:
        code = error.code if isinstance(error.code, int) else 1
        print(json.dumps({'ok': False, 'detail': f'probe exited with {code}'}))
        return code or 1
    except Exception as error:  # noqa: BLE001 - parent reports it
        print(json.dumps({'ok': False, 'detail': f'{type(error).__name__}: {error}'}))
        return 1
    state = {}
    output = option(argv, '--output')
    if output and Path(output).exists():
        try:
            state = json.loads(Path(output).read_text('utf-8'))
        except (OSError, ValueError):
            state = {}
    print(json.dumps({'ok': True, 'state': state}))
    return 0
