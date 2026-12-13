"""End-to-end loopback check: NekoHua Sender -> NekoHua Receiver on the real LAN IP.

This exercises the actual anDrop protocol (handshake, offer, approval, DFile
transfer) without a phone. Set NEKOHUA_ALLOW_SELF=1 so the receiver accepts a
connection from its own address.
"""
import hashlib
import os
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'src'))

from nekohua import bootstrap, paths  # noqa: E402

bootstrap.setup()

from nekohua.receiver import Receiver  # noqa: E402
from nekohua.sender import Sender  # noqa: E402


def digest(data):
    return hashlib.sha256(data).hexdigest()


def main():
    # The receiver accepts our own address, and the probe copy injects the
    # META_INFO frame a real phone sends first (a PC sender never does).
    os.environ.setdefault('NEKOHUA_ALLOW_SELF', '1')
    os.environ.setdefault('NEKOHUA_SELFTEST_SENDER', '1')
    work = paths.ROOT / 'build' / 'e2e'
    source_dir = work / 'in'
    out = work / 'out'
    source_dir.mkdir(parents=True, exist_ok=True)
    out.mkdir(parents=True, exist_ok=True)
    payload = os.urandom(3 * 1024 * 1024)
    name = 'e2e-payload.bin'
    source = source_dir / name
    source.write_bytes(payload)
    for stale in out.iterdir():
        if stale.is_file():
            stale.unlink()

    states = []

    def log(message):
        print(f'[recv] {message}', flush=True)

    receiver = Receiver('NekoHua-E2E', out, approve=lambda count, total: True, on_log=log,
                        on_session=lambda session: states.append(session.snapshot()))
    receiver.start()
    for _ in range(200):
        if receiver.port or receiver.error:
            break
        time.sleep(0.05)
    if not receiver.port:
        print('receiver did not start:', receiver.error)
        return 1
    print(f'[test] receiver on {receiver.local.address}:{receiver.port}', flush=True)

    peer = {'id': 'self', 'host': receiver.local.address, 'port': receiver.port,
            'name': 'NekoHua-E2E', 'brand': 'Huawei', 'kind': 'computer',
            'last': time.monotonic()}
    sender = Sender('NekoHua-E2E', on_log=lambda message: print(f'[send] {message}', flush=True))
    started = time.time()
    try:
        result = sender.send(peer, [source],
                             on_progress=lambda done, total: print(f'\r[test] {done}/{total}', end='', flush=True))
    except Exception as error:  # noqa: BLE001
        print(f'\n[test] send failed: {type(error).__name__}: {error}')
        return 1
    finally:
        receiver.stop()
    elapsed = time.time() - started
    print(f'\n[test] send finished in {elapsed:.1f}s: {result}', flush=True)
    print('[test] final session states:', [item['state'] for item in states], flush=True)

    received = out / name
    if not received.exists():
        print('[test] FAIL: file missing', sorted(item.name for item in out.iterdir()))
        return 1
    ok = digest(received.read_bytes()) == digest(payload)
    print(f"[test] {'PASS' if ok else 'FAIL'}: {received.name} {received.stat().st_size} bytes")
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main())
