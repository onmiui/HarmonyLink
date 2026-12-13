# SPDX-License-Identifier: GPL-3.0-only
"""Command line entry points for NekoHua."""
import argparse
import sys
import threading
import time
from pathlib import Path

from . import bootstrap, paths

bootstrap.setup()

from . import __version__  # noqa: E402
from .receiver import Receiver, Session  # noqa: E402
from .sender import SendError, Sender  # noqa: E402

NAME = 'NekoHua'


def human(size):
    value = float(size)
    for unit in ('B', 'KiB', 'MiB', 'GiB', 'TiB'):
        if value < 1024 or unit == 'TiB':
            return f'{value:.0f} {unit}' if unit == 'B' else f'{value:.1f} {unit}'
        value /= 1024
    return f'{size} B'


def make_logger(quiet=False):
    lock = threading.Lock()

    def log(message):
        line = f'[{time.strftime("%H:%M:%S")}] {message}'
        with lock:
            if not quiet:
                print(line, flush=True)
            try:
                with open(paths.log_path(), 'a', encoding='utf-8') as handle:
                    handle.write(line + '\n')
            except OSError:
                pass
    return log


def device_name(requested=None):
    if requested:
        return requested
    import socket
    host = socket.gethostname() or 'NekoHua'
    return host[:60]


def find_peer(receiver, target, seconds=8.0):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        peers = receiver.peers_now()
        for peer in peers:
            if target in (peer['id'], peer['host']) or target.lower() in peer['name'].lower():
                return peer
        time.sleep(0.25)
    return None


# --------------------------------------------------------------------------- #
# commands
# --------------------------------------------------------------------------- #
def cmd_peers(args):
    log = make_logger(args.quiet)
    log(f'NekoHua {__version__} · 本机发现模式')
    receiver = Receiver(device_name(args.name), args.save or paths.default_download_dir(),
                        interface_ip=args.interface, on_log=log)
    receiver.start()
    seen = {}
    deadline = time.monotonic() + args.seconds
    try:
        while time.monotonic() < deadline:
            if receiver.error:
                print(f'无法开始发现：{receiver.error}')
                return 1
            for peer in receiver.peers_now():
                if peer['id'] not in seen:
                    seen[peer['id']] = time.monotonic()
                    print(f"  {peer['name']:<24} {peer['host']}:{peer['port']}  {peer['kind']}")
            time.sleep(0.5)
    except KeyboardInterrupt:
        pass
    finally:
        receiver.stop()
    if not seen:
        print('没有发现设备。请在手机上打开“华为分享”，并确保与本机在同一 Wi-Fi。')
        return 2
    return 0


def cmd_recv(args):
    log = make_logger(args.quiet)
    destination = Path(args.save or paths.default_download_dir()).expanduser()
    destination.mkdir(parents=True, exist_ok=True)
    state = {'session': None}

    def approve(count, total):
        name = state['session'].peer.get('name', 'Huawei') if state['session'] else 'Huawei'
        if args.yes:
            log(f'接受来自 {name} 的 {count} 个文件（{human(total)}）')
            return True
        try:
            answer = input(f'接受来自 {name} 的 {count} 个文件（{human(total)}）? [Y/n] ').strip().lower()
        except EOFError:
            return False
        return answer in ('', 'y', 'yes', '是')

    def on_session(session):
        state['session'] = session
        snapshot = session.snapshot()
        if session.state == 'completed':
            log(f'接收完成：{len(snapshot["files"])} 个文件 -> {destination}')
        elif session.state in ('declined', 'cancelled', 'failed'):
            log(f'接收结束：{session.state} {session.detail}'.strip())

    def on_progress(session):
        snapshot = session.snapshot()
        if snapshot['state'] == 'receiving':
            total = snapshot['total'] or 1
            log(f'接收中 {human(snapshot["bytes"])}/{human(total)} '
                f'({snapshot["bytes"] * 100 // total}%)')

    receiver = Receiver(device_name(args.name), destination, interface_ip=args.interface,
                        approve=approve, on_log=log, on_session=on_session,
                        on_progress=on_progress)
    receiver.start()
    last_report = 0.0
    try:
        while True:
            if receiver.error:
                print(f'接收服务未启动：{receiver.error}')
                return 1
            now = time.monotonic()
            if now - last_report > 5:
                last_report = now
                peers = receiver.peers_now()
                session = receiver.session
                line = f'本机 {receiver.local.address if receiver.local else "?"}:{receiver.port} · '
                line += f'可见设备 {len(peers)} 台'
                if session is not None:
                    line += f' · 正在接收 {session.peer.get("name")}（{human(session.bytes_received)}）'
                log(line)
            time.sleep(0.5)
    except KeyboardInterrupt:
        log('停止接收')
    finally:
        receiver.stop()
    return 0


def cmd_send(args):
    log = make_logger(args.quiet)
    files = [Path(item) for item in args.files]
    for item in files:
        if not item.exists():
            print(f'文件不存在：{item}')
            return 2
    log(f'NekoHua {__version__} · 发送 {len(files)} 个文件')
    receiver = Receiver(device_name(args.name), paths.default_download_dir(),
                        interface_ip=args.interface, on_log=log)
    receiver.start()
    sender = Sender(device_name(args.name))
    try:
        time.sleep(0.5)
        if receiver.error:
            print(f'发现服务未启动：{receiver.error}')
            return 1
        print(f'正在查找设备 {args.to} ...')
        peer = find_peer(receiver, args.to, args.discover)
        if peer is None:
            print('没有找到目标设备。请确认手机已打开“华为分享”，或先用 `nekohua.py peers` 查看。')
            return 2
        log(f"目标：{peer['name']} ({peer['host']}:{peer['port']})")
        last = [0.0]

        def progress(done, total):
            now = time.monotonic()
            if now - last[0] > 0.5 or done >= total:
                last[0] = now
                print(f'\r发送中 {human(done)}/{human(total)} ({done * 100 // max(total, 1)}%)', end='', flush=True)

        result = sender.send(peer, files, on_progress=progress)
        print()
        log(f'发送完成：{result["count"]} 个文件，{human(result["total"])}，用时 {result["elapsed"]}s')
        return 0
    except SendError as error:
        print()
        log(f'发送失败：{error}')
        return 1
    except KeyboardInterrupt:
        sender.cancel()
        log('已取消')
        return 130
    finally:
        receiver.stop()


def cmd_gui(args):
    from .gui import run
    return run(args)


def cmd_selftest(args):
    from . import selftest
    return selftest.main(verbose=not args.quiet)


# --------------------------------------------------------------------------- #
def build_parser():
    parser = argparse.ArgumentParser(prog='nekohua.py', description='Windows ↔ 鸿蒙互联 互传（华为分享协议）')
    parser.add_argument('--version', action='version', version=__version__)
    parser.add_argument('--name', help='本机显示名称（默认计算机名）')
    parser.add_argument('--interface', help='指定本机网卡地址，如 192.168.8.8')
    parser.add_argument('-q', '--quiet', action='store_true', help='不打印日志')
    sub = parser.add_subparsers(dest='command', required=True)

    peers = sub.add_parser('peers', help='发现附近的华为设备')
    peers.add_argument('--seconds', type=float, default=15)
    peers.add_argument('--save', help='保存目录（仅用于初始化）')
    peers.set_defaults(func=cmd_peers)

    recv = sub.add_parser('recv', help='接收手机传来的文件')
    recv.add_argument('--save', help='保存目录（默认 Downloads\\NekoHua）')
    recv.add_argument('-y', '--yes', action='store_true', help='自动接受所有传输')
    recv.set_defaults(func=cmd_recv)

    send = sub.add_parser('send', help='把文件发送到手机')
    send.add_argument('--to', required=True, help='设备名称/地址，例如 192.168.8.20 或 Mate')
    send.add_argument('--discover', type=float, default=10, help='发现等待秒数')
    send.add_argument('files', nargs='+')
    send.set_defaults(func=cmd_send)

    gui = sub.add_parser('gui', help='打开图形界面')
    gui.set_defaults(func=cmd_gui)

    test = sub.add_parser('selftest', help='运行内置自检（不接触真机）')
    test.set_defaults(func=cmd_selftest)
    return parser


def main(argv=None):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding='utf-8', errors='replace')
        except (AttributeError, ValueError):
            pass
    args = build_parser().parse_args(argv)
    return args.func(args) or 0
