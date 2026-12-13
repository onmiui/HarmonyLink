"""Loader for the vendored anDrop protocol probes (dash-named .py files)."""
import importlib.util
import os
from pathlib import Path
import sys

from . import paths

#: Set to ``1`` in the environment to load the loopback-test copy of the sender.
SELFTEST_ENV = 'NEKOHUA_SELFTEST_SENDER'


def protocol(name, source=None):
    """Load ``vendor/androp/scripts/<name>.py`` as ``androp_<name>``."""
    key = 'androp_' + name.replace('-', '_')
    module = sys.modules.get(key)
    if module is not None:
        return module
    path = Path(source) if source is not None else paths.SCRIPTS / (name + '.py')
    spec = importlib.util.spec_from_file_location(key, path)
    if spec is None or spec.loader is None:
        raise ImportError(f'cannot load protocol {name} from {path}')
    module = importlib.util.module_from_spec(spec)
    sys.modules[key] = module
    spec.loader.exec_module(module)
    return module


def _windows_identity(info):
    return (info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns)


def _patch_batch(module):
    """Make anDrop's lstat-vs-fstat identity gate work on Windows.

    Windows' CRT reports ``st_ctime`` from ``lstat()`` as the creation time but
    from ``fstat()`` on a raw descriptor as the last-write time, so the upstream
    check ("source changed before snapshot") rejects every file. Size, inode and
    mtime still detect a source that changes while it is hashed.
    """
    if sys.platform == 'win32' and not getattr(module, '_nekohua_identity', False):
        module.identity = _windows_identity
        module._nekohua_identity = True
    return module


def _selftest_copy():
    """Copy the transfer probe with the two Mac-to-Mac test deviations applied.

    The vendored sender is meant to talk to a real phone, and a real phone opens
    the session by sending ``META_INFO``. Two Mac implementations paired on
    loopback therefore both wait for the other one; the copy (1) relaxes the
    "not your own machine" guard, (2) sends the device info first, and (3) tags
    the reply to the peer's device info as ``META_ACK`` instead of echoing a
    second device info frame. The en0/route guard stays in place.
    """
    original = (paths.SCRIPTS / 'huawei-transfer-probe.py').read_text('utf-8')
    text = original
    patches = [
        ('source is None or source.address == args.peer_ip or ', 'source is None or ', 1),
        ('                send(channel_frame(keys[0], header, reply, sequence))',
         '                send(channel_frame(keys[0], (META_ACK, header[1], header[2], header[3], header[4])\n'
         '                     if header[0] == META_INFO else header,\n'
         '                     META_ACK_TEXT if header[0] == META_INFO else reply, sequence))', 1),
        ('                    result["logical_lan_sent"] = True\n',
         '                    result["logical_lan_sent"] = True\n'
         '                    send(channel_frame(keys[0], (META_INFO, 5, 0, 0, 0),\n'
         '                                       json.dumps({"DEVICE_NAME": args.display_name,\n'
         '                                                   "DEVICE_TYPE_ID": 12,\n'
         '                                                   "META_NODE_ID": node_id,\n'
         '                                                   "FLAG": 100},\n'
         '                                                  separators=(",", ":")).encode(), sequence))\n'
         '                    sequence += 1\n'
         '                    result["selftest_meta_info_sent"] = True\n', 2),
    ]
    for old, new, count in patches:
        if text.count(old) != count:
            raise RuntimeError(f'selftest patch anchor {old!r} matched {text.count(old)} times, expected {count}')
        text = text.replace(old, new)
    # The probe resolves its siblings with ``Path(__file__).with_name``, so the
    # loopback copy has to live next to the vendored originals.
    target = paths.SCRIPTS / '_nekohua_selftest_transfer_probe.py'
    target.write_text(text, 'utf-8')
    return target


def transfer_probe(selftest=None):
    if selftest is None:
        selftest = os.environ.get(SELFTEST_ENV) == '1'
    if selftest:
        module = protocol('huawei-transfer-probe', source=_selftest_copy())
    else:
        module = protocol('huawei-transfer-probe')
    if hasattr(module, 'batch_files'):
        _patch_batch(module.batch_files)
    return module


def receive_probe():
    return protocol('huawei-receive-probe')


def receive_channels():
    return protocol('huawei-receive-channels')


def file_batch():
    return _patch_batch(protocol('huawei-file-batch'))
