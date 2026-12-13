"""Debug harness: loopback receiver + direct send_runner child, keeps all logs."""
import json
import os
import subprocess
import sys
import threading
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'src'))

from nekohua import bootstrap, paths  # noqa: E402

bootstrap.setup()

from nekohua.receiver import Receiver  # noqa: E402
from nekohua.sender import validate  # noqa: E402
from nekohua import probe  # noqa: E402

_control_frames = []
_transfer = probe.transfer_probe()
_real_read_frame = _transfer.auth.read_frame


def _logged_read_frame(process, seconds=0):
    raw = _real_read_frame(process, seconds)
    if len(_control_frames) < 40:
        header = _transfer.auth.HEADER.unpack_from(raw)
        _control_frames.append((header[1], header[3], len(raw)))
    return raw


_transfer.auth.read_frame = _logged_read_frame


def main():
    work = paths.ROOT / 'build' / 'dbg'
    source_dir = work / 'in'
    out = work / 'out'
    source_dir.mkdir(parents=True, exist_ok=True)
    out.mkdir(parents=True, exist_ok=True)
    source = source_dir / 'dbg.bin'
    if not source.exists():
        source.write_bytes(os.urandom(256 * 1024))
    for stale in out.glob('*'):
        if stale.is_file():
            stale.unlink()

    lines = []
    lock = threading.Lock()

    def log(message):
        with lock:
            lines.append(message)
            print(f'[recv] {message}', flush=True)

    receiver = Receiver('NekoHua-DBG', out, approve=lambda count, total: True, on_log=log)
    receiver.start()
    for _ in range(200):
        if receiver.port or receiver.error:
            break
        time.sleep(0.05)
    if not receiver.port:
        print('receiver failed:', receiver.error)
        return 1
    print(f'[dbg] receiver on {receiver.local.address}:{receiver.port}', flush=True)

    entries, total = validate([source])
    spool = paths.scratch_dir(paths.app_dir() / 'spool', 'dbg-')
    output = spool / 'state.json'
    command = [sys.executable, str(paths.ROOT / 'send_runner.py'),
               '--peer-ip', receiver.local.address, '--port', str(receiver.port),
               '--network-lan', '--seconds', '60',
               '--display-name', 'NekoHua-DBG', '--output', str(output),
               '--identity-key', str(paths.identity_path())]
    for entry in entries:
        command += ['--send-file', entry['path']]
    log_path = work / 'child.log'
    env = dict(os.environ, NEKOHUA_SELFTEST_SENDER='1')
    with open(log_path, 'wb') as log_file:
        proc = subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=log_file,
                                stderr=subprocess.STDOUT, env=env)
        try:
            proc.wait(timeout=120)
        except subprocess.TimeoutExpired:
            proc.terminate()
            print('[dbg] child timed out', flush=True)
    receiver.stop()
    payload = json.loads(output.read_text()) if output.exists() else {}
    print(f'[dbg] child exit {proc.returncode}; state={payload}')
    if payload.get('traceback'):
        print('[dbg] sender traceback:')
        print(payload['traceback'])
    print('[dbg] child log:')
    print(log_path.read_text('utf-8', 'replace')[-4000:])
    print('[dbg] receiver log:')
    for line in lines[-40:]:
        print('  ', line)
    return 0


if __name__ == '__main__':
    sys.exit(main())
