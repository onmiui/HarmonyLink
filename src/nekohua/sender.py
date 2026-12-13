# SPDX-License-Identifier: GPL-3.0-only
"""Huawei Share sender for Windows (drives anDrop's transfer probe)."""
import json
import os
import stat
import subprocess
import sys
import tempfile
import time
import uuid
from pathlib import Path

from . import bootstrap, paths

bootstrap.setup()

from . import probe  # noqa: E402


class SendError(RuntimeError):
    """User-facing transfer failure."""


def validate(files):
    """Cheap pre-flight; the probe re-validates and hashes the sources."""
    batch_files = probe.transfer_probe().batch_files
    entries, names, total = [], set(), 0
    for raw in files:
        item = Path(raw)
        try:
            info = item.lstat()
        except OSError as error:
            raise SendError(f'无法读取 {item.name}：{error.strerror or error}') from None
        if not stat.S_ISREG(info.st_mode):
            raise SendError(f'{item.name} 不是普通文件（暂不支持文件夹和符号链接）')
        if info.st_size > batch_files.MAX_SEND_FILE:
            raise SendError(f'{item.name} 超过单个文件上限 {batch_files.MAX_SEND_FILE / 2**30:.1f} GiB')
        if item.name in names:
            raise SendError('存在同名文件，请分开传输')
        names.add(item.name)
        total += info.st_size
        entries.append({'path': str(item), 'name': item.name, 'size': info.st_size})
    if not entries:
        raise SendError('没有选择文件')
    if total > batch_files.MAX_SEND_TOTAL:
        raise SendError(f'单次传输上限约 {batch_files.MAX_SEND_TOTAL / 2**30:.0f} GiB')
    return entries, total


class Sender:
    def __init__(self, name, identity_path=None, on_log=None):
        self.name = name[:60] or 'NekoHua'
        self.identity_path = Path(identity_path) if identity_path else paths.identity_path()
        self.on_log = on_log or (lambda message: None)
        self.proc = None

    def send(self, peer, files, on_progress=None, cancel=None, timeout=600):
        """Blocking send; returns a result dict or raises :class:`SendError`."""
        entries, total = validate(files)
        if not peer or not peer.get('host') or not peer.get('port'):
            raise SendError('设备不可用，请重新选择')
        folder = paths.scratch_dir(paths.app_dir() / 'spool', 'send-')
        output, log_file = folder / 'state.json', folder / 'probe.log'
        if getattr(sys, 'frozen', False):
            # One executable: the child is this exe with an internal subcommand.
            command = [sys.executable, '__probe-send']
        else:
            command = [sys.executable, str(paths.ROOT / 'send_runner.py')]
        if os.environ.get('NEKOHUA_SEND_CMD'):
            # Test hook: run the packaged sender against a source-mode receiver.
            command = [os.environ['NEKOHUA_SEND_CMD'], '__probe-send']
        command += ['--peer-ip', peer['host'], '--port', str(int(peer['port'])),
                   '--network-lan', '--seconds', '60',
                   '--display-name', self.name, '--output', str(output),
                   '--identity-key', str(self.identity_path)]
        for entry in entries:
            command += ['--send-file', entry['path']]
        state = {}
        started = time.monotonic()
        try:
            with open(log_file, 'wb') as log:
                self.proc = subprocess.Popen(command, stdin=subprocess.DEVNULL,
                                             stdout=log, stderr=subprocess.STDOUT,
                                             creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
                while self.proc.poll() is None:
                    if cancel is not None and cancel.is_set():
                        self.proc.terminate()
                        raise SendError('已取消发送')
                    if time.monotonic() - started > timeout:
                        self.proc.terminate()
                        raise SendError('发送超时')
                    if output.exists():
                        try:
                            state = json.loads(output.read_text('utf-8'))
                        except (OSError, ValueError):
                            pass
                        if state.get('receiver_accepted') and on_progress is not None:
                            on_progress(state.get('data_bytes_queued', 0), total)
                    time.sleep(0.2)
            if output.exists():
                try:
                    state = json.loads(output.read_text('utf-8'))
                except (OSError, ValueError):
                    state = {}
            if not state:
                raise SendError(self._log_tail(log_file) or '发送进程没有返回状态')
            status = state.get('status')
            if status == 'receiver_declined_or_cancelled':
                if state.get('receiver_accepted'):
                    raise SendError('对方已取消传输')
                raise SendError('对方拒绝接收。首次传输时请把手机“华为分享”设为“所有人可见”，'
                                '之后可改为“仅分享过的设备可见”。')
            if not state.get('dfile_transfer_done_received'):
                if state.get('error_type') in ('BrokenPipeError', 'ConnectionResetError', 'ConnectionAbortedError'):
                    raise SendError('连接被对方断开（手机锁屏或切换网络会中断传输）')
                raise SendError(self._log_tail(log_file) or '传输未完成')
            return {'count': len(entries), 'total': total,
                    'elapsed': round(time.monotonic() - started, 1), 'state': state}
        finally:
            if self.proc is not None and self.proc.poll() is None:
                self.proc.terminate()
            self.proc = None
            for item in folder.glob('*'):
                try:
                    item.unlink()
                except OSError:
                    pass
            try:
                folder.rmdir()
            except OSError:
                pass

    def cancel(self):
        if self.proc is not None and self.proc.poll() is None:
            self.proc.terminate()

    @staticmethod
    def _log_tail(path, limit=800):
        try:
            text = Path(path).read_text('utf-8', 'replace').strip()
        except OSError:
            return ''
        return text[-limit:] if text else ''
