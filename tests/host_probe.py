"""Drive worker.py the way the WinUI host will: JSON lines in, events out.

Usage: host_probe.py <lan-ip> [seconds]
"""
import io
import json
import os
import queue
import subprocess
import sys
import threading

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
WORKER = os.path.join(ROOT, 'worker', 'worker.py')
PYDEPS = os.path.join(ROOT, 'vendor', 'py')


def lan_address():
    import socket
    best = None
    for info in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET):
        ip = info[4][0]
        if ip.startswith('127.'):
            continue
        if ip.startswith(('192.168.', '10.')) or ip.startswith('172.'):
            return ip
        best = best or ip
    return best or '127.0.0.1'


def main():
    address = sys.argv[1] if len(sys.argv) > 1 else lan_address()
    seconds = float(sys.argv[2]) if len(sys.argv) > 2 else 15
    env = dict(os.environ, NEKOHUA_PYDEPS=PYDEPS, PYTHONIOENCODING='utf-8')
    proc = subprocess.Popen(
        [sys.executable, WORKER, '--address', address, '--prefix', '24',
         '--name', 'NekoHua test', '--folder', os.path.join(ROOT, 'build', 'inbox')],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
        env=env, text=True, encoding='utf-8', errors='replace', bufsize=1)
    lines = queue.Queue()

    def pump(stream, tag):
        for line in stream:
            lines.put((tag, line.rstrip('\n')))

    threading.Thread(target=pump, args=(proc.stdout, 'out'), daemon=True).start()
    threading.Thread(target=pump, args=(proc.stderr, 'err'), daemon=True).start()
    proc.stdin.write(json.dumps({'do': 'look', 'on': True}) + '\n')
    proc.stdin.flush()
    import time
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        try:
            tag, line = lines.get(timeout=0.5)
        except queue.Empty:
            continue
        print(f'[{tag}] {line}', flush=True)
        if tag == 'out':
            try:
                event = json.loads(line)
            except ValueError:
                continue
            if event.get('event') in ('peer', 'asked'):
                print('  <- device event', flush=True)
    proc.stdin.write(json.dumps({'do': 'quit'}) + '\n')
    proc.stdin.flush()
    try:
        proc.wait(timeout=5)
    except subprocess.TimeoutExpired:
        proc.kill()
    print(f'exit={proc.returncode}', flush=True)


if __name__ == '__main__':
    main()
