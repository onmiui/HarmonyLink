# SPDX-License-Identifier: GPL-3.0-only
"""Offline self-checks. No phone, no network traffic, no user input."""
import ipaddress
import os
import select
import shutil
import socket
import time
import traceback

from . import bootstrap, paths  # noqa: F401

bootstrap.setup()

import network_routes  # noqa: E402
import wincompat  # noqa: E402

from network_routes import interfaces  # noqa: E402
from huawei_tcp import TCPListener  # noqa: E402

from . import discovery, probe, receiver, sender  # noqa: E402

BUILD = paths.ROOT / 'build' / 'selftest'


class Scratch:
    """Workspace-local scratch directory; tempfile dirs are unreliable under sandbox."""

    def __init__(self):
        BUILD.mkdir(parents=True, exist_ok=True)
        self.path = BUILD / f'run-{time.time_ns()}'
        self.path.mkdir(parents=True, exist_ok=True)

    def __enter__(self):
        return str(self.path)

    def __exit__(self, *exc):
        shutil.rmtree(self.path, ignore_errors=True)
        return False


def scratch():
    return Scratch()


def fingerprint(key):
    from cryptography.hazmat.primitives import serialization
    return key.public_key().public_bytes(serialization.Encoding.DER,
                                         serialization.PublicFormat.SubjectPublicKeyInfo)


TESTS = []


def test(function):
    TESTS.append(function)
    return function


def lan(address='192.168.8.9'):
    return network_routes.LANAddress('en0', address, ipaddress.IPv4Network('192.168.8.0/24'),
                                     '255.255.255.0', address.rsplit('.', 1)[0] + '.255')


# --------------------------------------------------------------------------- #
@test
def advertisement_roundtrip():
    local = lan()
    # A phone advertises its own address; the receiving host is a different one.
    packet = discovery.advertisement('192.168.8.5', 45678, 'ABCDEF123456', 'NekoHua-Test')
    peer, confirmable, message_id = discovery.decode_advertisement(packet, '192.168.8.5', local)
    assert confirmable is True
    assert message_id == packet[2:4]
    assert peer['port'] == 45678
    assert peer['name'] == 'NekoHua-Test'
    assert peer['kind'] == 'computer'
    assert peer['id'].startswith('huawei:')


@test
def rejects_foreign_datagram():
    local = lan()
    packet = discovery.advertisement(local.address, 45678, 'ABCDEF123456', 'NekoHua')
    for host in ('10.1.2.3', '127.0.0.1', local.address):
        try:
            discovery.decode_advertisement(packet, host, local)
        except ValueError:
            continue
        raise AssertionError(f'{host} should be rejected')
    try:
        discovery.decode_advertisement(packet[:12], '192.168.8.5', local)
    except ValueError:
        pass
    else:
        raise AssertionError('truncated datagram should be rejected')


@test
def socket_shim_os_read():
    server = socket.socket()
    server.bind(('127.0.0.1', 0))
    server.listen(1)
    try:
        process = wincompat.connect_process('127.0.0.1', server.getsockname()[1], timeout=2)
        conn, _ = server.accept()
        try:
            conn.sendall(b'hello-nekohua')
            ready, _, _ = select.select([process.stdout], [], [], 2)
            assert ready, 'select() did not report the shim socket as readable'
            data = os.read(process.stdout.fileno(), 5)
            assert data == b'hello', data
            process.stdin.write(b'pong')
            process.stdin.flush()
            assert conn.recv(4) == b'pong'
        finally:
            conn.close()
            process.terminate()
    finally:
        server.close()


@test
def tcp_listener_lifecycle():
    listener = TCPListener('127.0.0.1')
    client = None
    try:
        client = socket.create_connection(('127.0.0.1', listener.port), 2)
        ready, _, _ = select.select([listener.stdout], [], [], 2)
        assert ready, 'listener never became readable'
        assert listener.peer_address() == '127.0.0.1'
        client.sendall(b'abc')
        ready, _, _ = select.select([listener.stdout], [], [], 2)
        assert ready
        assert os.read(listener.fileno(), 3) == b'abc'
        listener.write(b'xyz')
        listener.stdin.flush()
        assert client.recv(3) == b'xyz'
    finally:
        if client is not None:
            client.close()
        listener.terminate()


@test
def identity_is_stable():
    with scratch() as tmp:
        path = receiver.Path(tmp) / 'identity-key.pem'
        first = receiver.load_identity(path)
        assert path.exists() and path.stat().st_size > 100
        second = receiver.load_identity(path)
        assert fingerprint(first) == fingerprint(second)
        assert fingerprint(first) == fingerprint(second)
        bits = receiver.identity_bits(first)
        assert len(bits['identity']) == 12 and int(bits['identity'], 16) >= 0
        assert len(bits['node_id']) == 64
        assert bits['device_hash']


@test
def wincompat_identity_load():
    with scratch() as tmp:
        path = receiver.Path(tmp) / 'key.pem'
        first = wincompat.identity_load(path)
        second = wincompat.identity_load(path)
        assert fingerprint(first) == fingerprint(second)
        path.write_bytes(b'broken')
        third = wincompat.identity_load(path)
        assert fingerprint(third) != fingerprint(first)
        assert fingerprint(wincompat.identity_load(path)) == fingerprint(third)
        assert any(item.name.startswith('key.pem.broken-') for item in receiver.Path(tmp).iterdir())


@test
def adapters_are_ranked():
    found = interfaces(refresh=True)
    assert found, 'no LAN adapter detected'
    assert found[0].interface == 'en0'
    local = found[0]
    network_routes.pin_en0(local.address)
    try:
        pinned = interfaces(refresh=True)
        assert pinned[0].address == local.address
    finally:
        network_routes.pin_en0('')


@test
def publish_renames_collisions():
    with scratch() as tmp:
        staging = receiver.Path(tmp) / 'staging'
        destination = receiver.Path(tmp) / 'out'
        staging.mkdir()
        destination.mkdir()
        (staging / 'a.txt').write_bytes(b'new')
        (destination / 'a.txt').write_bytes(b'old')
        result = receiver.publish_files(staging, destination)
        assert result[0]['bytes'] == 3
        assert (destination / 'a (1).txt').read_bytes() == b'new'
        assert (destination / 'a.txt').read_bytes() == b'old'
        assert not (staging / 'a.txt').exists()


@test
def batch_limits_and_incoming():
    batch_files = probe.file_batch()
    with scratch() as tmp:
        path = receiver.Path(tmp) / 'sample.bin'
        path.write_bytes(os.urandom(4096))
        batch = batch_files.Batch.from_paths([path])
        assert batch.count == 1 and batch.size == 4096
        incoming = batch_files.IncomingBatch(1, 4096)
        assert incoming.count == 1 and incoming.size == 4096
        try:
            batch_files.IncomingBatch(0, 0)
        except ValueError:
            pass
        else:
            raise AssertionError('empty batch should be rejected')


@test
def probe_modules_load():
    transfer = probe.transfer_probe()
    for symbol in ('offer', 'encrypted_frame', 'decode_channel', 'dfile_packet', 'batch_files', 'auth'):
        assert hasattr(transfer, symbol), symbol
    receive = probe.receive_probe()
    assert hasattr(receive, 'inspect_offer')
    channels = probe.receive_channels()
    assert hasattr(channels, 'receive')
    assert transfer.auth.HEADER.size == 24


@test
def sender_validation():
    with scratch() as tmp:
        path = receiver.Path(tmp) / 'one.txt'
        path.write_bytes(b'x' * 1024)
        entries, total = sender.validate([path])
        assert entries and total == 1024
        missing = receiver.Path(tmp) / 'missing.txt'
        try:
            sender.validate([missing])
        except sender.SendError:
            pass
        else:
            raise AssertionError('missing file should fail validation')


@test
def gui_imports():
    from . import gui  # noqa: F401
    assert callable(gui.run)


# --------------------------------------------------------------------------- #
def main(verbose=True):
    failures = 0
    started = time.time()
    for function in TESTS:
        name = function.__name__
        try:
            function()
        except Exception:  # noqa: BLE001
            failures += 1
            print(f'FAIL  {name}')
            traceback.print_exc(limit=4)
        else:
            if verbose:
                print(f'ok    {name}')
    elapsed = time.time() - started
    total = len(TESTS)
    print(f'\n{total - failures}/{total} passed in {elapsed:.2f}s')
    return 1 if failures else 0

