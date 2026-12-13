# SPDX-License-Identifier: GPL-3.0-only
"""Huawei Share receiver for Windows.

Mirrors anDrop's ``HuaweiRuntime.receive`` (GPL-3.0): discovery over
UDP/5684, one TCP listener for the phone's control connection, the
``inspect_offer`` handshake from ``huawei-receive-probe`` and the DFile
channels from ``huawei-receive-channels``.
"""
import hashlib
import os
import secrets
import select
import shutil
import tempfile
import threading
import time
import uuid
from pathlib import Path

from . import bootstrap, paths

bootstrap.setup()

from network_routes import interfaces, pin_en0  # noqa: E402
from huawei_tcp import TCPListener  # noqa: E402

from . import probe  # noqa: E402
from .discovery import Discovery  # noqa: E402

STAGING_PREFIX = '.nekohua-staging-'
MIN_FREE = 32 * 1024 * 1024


def allow_self_test():
    """Whether a connection from our own address may be accepted (tests)."""
    return os.environ.get('NEKOHUA_ALLOW_SELF') == '1'


def load_identity(path):
    """Load or create this PC's RSA-2048 share identity (PKCS#8 PEM)."""
    from cryptography.hazmat.primitives.asymmetric import rsa
    from cryptography.hazmat.primitives.serialization import (Encoding, NoEncryption, PrivateFormat,
                                                              load_pem_private_key)
    path = Path(path)
    try:
        return load_pem_private_key(path.read_bytes(), password=None)
    except FileNotFoundError:
        pass
    except (ValueError, TypeError):
        try:  # Keep an unreadable file for inspection, start fresh.
            path.replace(path.with_name(f'{path.name}.broken-{secrets.token_hex(4)}'))
        except OSError:
            pass
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    data = key.private_bytes(Encoding.PEM, PrivateFormat.PKCS8, NoEncryption())
    path.parent.mkdir(parents=True, exist_ok=True)
    partial = path.with_name(f'.{path.name}.{secrets.token_hex(8)}')
    try:
        with open(partial, 'xb') as output:
            output.write(data)
            output.flush()
            os.fsync(output.fileno())
        os.replace(partial, path)
    finally:
        partial.unlink(missing_ok=True)
    return key


def identity_bits(private):
    """Identity string, meta node id and 8-byte device hash for the handshake."""
    from cryptography.hazmat.primitives.serialization import Encoding, PublicFormat
    auth = probe.transfer_probe().auth
    public = private.public_key().public_bytes(Encoding.DER, PublicFormat.SubjectPublicKeyInfo)
    return {'identity': auth.protocol_v2_identity(public),
            'node_id': auth.meta_node_id(public),
            'device_hash': auth.key_hash(public)[:8].hex().upper().encode(),
            'public_der': public}


def remove_stale_staging(destination, age=600):
    now = time.time()
    try:
        entries = list(Path(destination).iterdir())
    except OSError:
        return
    for entry in entries:
        if not entry.name.startswith(STAGING_PREFIX) or not entry.is_dir():
            continue
        try:
            if now - entry.stat().st_mtime > age:
                shutil.rmtree(entry, ignore_errors=True)
        except OSError:
            continue


def _exclusive_target(directory, name):
    target = directory / name
    if not target.exists():
        return target
    stem, suffix = target.stem, target.suffix
    for index in range(1, 10000):
        candidate = directory / f'{stem} ({index}){suffix}'
        if not candidate.exists():
            return candidate
    raise FileExistsError(name)


def publish_files(staging, destination):
    """Move finished files out of the private staging dir; never overwrite."""
    saved = []
    staging, destination = Path(staging), Path(destination)
    for source in sorted(staging.iterdir()):
        if not source.is_file():
            continue
        digest = hashlib.sha256()
        with open(source, 'rb') as handle:
            for chunk in iter(lambda: handle.read(1 << 20), b''):
                digest.update(chunk)
        for _ in range(32):
            target = _exclusive_target(destination, source.name)
            try:
                os.rename(source, target)
                break
            except FileExistsError:
                continue
        else:
            raise OSError(f'cannot publish {source.name}')
        saved.append({'path': str(target), 'bytes': target.stat().st_size,
                      'sha256': digest.hexdigest()})
    return saved


class Processes:
    """Minimal stand-in for anDrop's ``Processes`` helper."""

    def __init__(self):
        self.items = []
        self.stopped = threading.Event()

    def append(self, child):
        self.items.append(child)
        return child

    def stop(self):
        self.stopped.set()

    def close(self):
        for child in list(self.items):
            try:
                child.terminate()
            except (OSError, ValueError, AttributeError):
                pass
        self.items.clear()
        self.stopped.set()


class Session:
    def __init__(self, peer, directory, folder):
        self.id = uuid.uuid4().hex
        self.peer = peer
        self.directory = Path(directory)
        self.folder = Path(folder)
        self.started = time.monotonic()
        self.bytes_received = 0
        self.total_bytes = 0
        self.count = 0
        self.state = 'connecting'
        self.saved = []
        self.detail = ''

    def snapshot(self):
        return {'id': self.id, 'peer': self.peer.get('name', 'Huawei'),
                'host': self.peer.get('host', ''), 'state': self.state,
                'bytes': self.bytes_received, 'total': self.total_bytes,
                'count': self.count, 'files': list(self.saved),
                'detail': self.detail,
                'elapsed': round(time.monotonic() - self.started, 1)}


class Receiver:
    """Advertise this PC and accept Huawei Share transfers in one thread."""

    def __init__(self, name, destination, *, identity_path=None, interface_ip=None,
                 approve=None, on_peer=None, on_session=None, on_progress=None, on_log=None):
        self.name = name[:60] or 'NekoHua'
        self.destination = Path(destination)
        self.identity_path = Path(identity_path) if identity_path else paths.identity_path()
        self.interface_ip = interface_ip
        self.approve = approve or (lambda count, total: True)
        self.on_peer = on_peer or (lambda peer: None)
        self.on_session = on_session or (lambda session: None)
        self.on_progress = on_progress or (lambda session: None)
        self.on_log = on_log or (lambda message: None)
        self.peers = {}
        self.local = None
        self.session = None
        self.error = ''
        self.port = 0
        self._stop = threading.Event()
        self._thread = None
        self._listener = None
        self._discovery = None
        self._bits = None
        self._private = None
        self._children = None

    # -- lifecycle ---------------------------------------------------------
    def start(self, wait=False):
        if self._thread is not None and self._thread.is_alive():
            return self
        self._stop.clear()
        self._thread = threading.Thread(target=self._main, name='nekohua-receiver', daemon=True)
        self._thread.start()
        if wait:
            self._thread.join()
        return self

    def stop(self):
        self._stop.set()
        if self._children is not None:
            self._children.stop()
        if self._thread is not None:
            self._thread.join(timeout=5)

    def is_alive(self):
        return self._thread is not None and self._thread.is_alive()

    def peers_now(self):
        if self._discovery is None:
            return []
        return sorted(self._discovery.visible(), key=lambda item: (item['name'].lower(), item['host']))

    def peer(self, peer_id):
        return self.peers.get(peer_id)

    def cancel(self):
        if self._children is not None:
            self._children.stop()

    # -- internals ---------------------------------------------------------
    def _choose_local(self):
        addresses = interfaces()
        if self.interface_ip:
            match = next((item for item in addresses if item.address == self.interface_ip), None)
            if match is None:
                raise OSError(f'{self.interface_ip} is not an active private IPv4 LAN address')
            pin_en0(match.address)
            return match
        if not addresses:
            raise OSError('no active private IPv4 LAN interface (connect Wi-Fi/Ethernet)')
        pin_en0(addresses[0].address)
        return addresses[0]

    def _private_key(self):
        if self._private is None:
            self._private = load_identity(self.identity_path)
        return self._private

    def _main(self):
        try:
            self._private = load_identity(self.identity_path)
            self._bits = identity_bits(self._private)
            self.local = self._choose_local()
            self._loop()
        except Exception as error:  # noqa: BLE001 - surfaced to the UI/log
            self.error = f'{type(error).__name__}: {error}'
            self.on_log(f'receiver stopped: {self.error}')
        finally:
            if self._listener is not None:
                try:
                    self._listener.terminate()
                except (OSError, ValueError):
                    pass
                self._listener = None
            if self._discovery is not None:
                self._discovery.close()
                self._discovery = None

    def _open_listener(self):
        listener = TCPListener(self.local.address)
        self._listener = listener
        self.port = listener.port
        return listener

    def _loop(self):
        self._open_listener()
        self._discovery = Discovery(self.local, self._bits['identity'], self.name,
                                    lambda: self.port).open()
        if self._discovery.warning:
            self.on_log(self._discovery.warning)
        self.on_log(f'ready on {self.local.address}:{self.port} ({self.local.description})')
        while not self._stop.is_set():
            listener = self._listener
            if listener is None:
                self._open_listener()
                continue
            try:
                ready = select.select([listener.stdout, self._discovery.socket], [], [], 0.25)[0]
            except (OSError, ValueError):
                break
            if self._discovery.socket in ready:
                for peer in self._discovery.drain():
                    self._publish(peer)
            self._discovery.announce()
            self._expire()
            if listener.stdout in ready:
                # One transfer per listener, like upstream: hand the connection
                # over, then advertise a fresh port afterwards.
                self._listener = None
                self._serve(listener)
                if self._stop.is_set():
                    break
                self._open_listener()
        if self._listener is not None:
            try:
                self._listener.terminate()
            except (OSError, ValueError):
                pass
            self._listener = None

    def _publish(self, peer):
        known = self.peers.get(peer['id'])
        self.peers[peer['id']] = peer
        self.on_log(f'found {peer["name"]} ({peer["host"]}:{peer["port"]})')
        if known is None or known['port'] != peer['port']:
            self.on_peer(peer)

    def _expire(self):
        now = time.monotonic()
        for key, peer in list(self.peers.items()):
            if now - peer['last'] <= 10:
                continue
            if self._discovery is not None and self._discovery.lookup(key) is not None:
                continue
            self.peers.pop(key, None)
            self.on_log(f'lost {peer["name"]} ({peer["host"]})')

    def _serve(self, listener):
        children = self._children = Processes()
        try:
            try:
                host = listener.peer_address()
            except OSError:
                return
            candidates = [item for item in self.peers.values() if item['host'] == host]
            if not candidates:
                if allow_self_test() and self.local is not None and host == self.local.address:
                    candidates = [{'id': 'self', 'host': host, 'name': self.name, 'port': self.port,
                                   'brand': 'Huawei', 'kind': 'computer', 'last': time.monotonic()}]
                    self.on_log('self-test connection accepted')
                else:
                    self.on_log(f'rejected connection from undiscovered host {host}')
                    return
            peer = max(candidates, key=lambda item: item['last'])
            self.destination.mkdir(parents=True, exist_ok=True)
            if shutil.disk_usage(self.destination).free < MIN_FREE:
                raise OSError(28, 'not enough free disk space in the save folder')
            remove_stale_staging(self.destination)
            folder = paths.scratch_dir(self.destination, STAGING_PREFIX)
            session = Session(peer, self.destination, folder)
            self.session = session
            self.on_session(session)
            try:
                self._worker(session, listener, children)
            finally:
                shutil.rmtree(folder, ignore_errors=True)
                self.session = None
            if session.state not in ('completed', 'declined', 'cancelled'):
                session.state = 'failed'
            self.on_session(session)
        except Exception as error:  # noqa: BLE001 - a bad session must not kill discovery
            self.on_log(f'transfer failed: {type(error).__name__}: {error}')
            if os.environ.get('NEKOHUA_DEBUG'):
                import traceback
                self.on_log(traceback.format_exc())
            if self.session is not None:
                self.session.detail = f'{type(error).__name__}: {error}'
                self.session.state = 'failed'
                session = self.session
                self.session = None
                self.on_session(session)
        finally:
            children.close()
            try:
                listener.terminate()
            except (OSError, ValueError):
                pass

    def _worker(self, session, listener, children):
        receiver = probe.receive_probe()
        channels = probe.receive_channels()
        t = receiver.transfer
        result = {}
        destination = session.directory

        def save():
            session.bytes_received = result.get('received_progress_bytes', session.bytes_received)
            self.on_progress(session)

        def approve():
            if children.stopped.is_set():
                return False
            session.count = result.get('accepted_file_count', 0)
            session.total_bytes = result.get('accepted_total_bytes', 0)
            session.state = 'waiting-approval'
            self.on_session(session)
            try:
                accepted = self.approve(session.count, session.total_bytes)
            finally:
                session.state = 'receiving'
                self.on_session(session)
            return bool(accepted)

        def receive_files(device_hash, key):
            count = result.get('accepted_file_count', 0)
            total = result.get('accepted_total_bytes', 0)
            batch = t.batch_files.IncomingBatch(count, total)
            channels.receive(t, listener, device_hash, key, self.local.address, session.peer['host'],
                             children, Path(session.folder) / 'staging', result, save, batch,
                             publish_files=lambda staging, _: publish_files(staging, destination),
                             display_name=self.name, node_id=self._bits['node_id'],
                             listener_factory=TCPListener)

        session.state = 'handshake'
        self.on_session(session)
        raw = t.auth.read_frame(listener, 4)
        receiver.inspect_offer(listener, raw, result, save, private=self._private,
                               receive=receive_files, accept_bounded_files=True, approve=approve)
        session.count = result.get('accepted_file_count', session.count)
        session.total_bytes = result.get('accepted_total_bytes', session.total_bytes)
        session.bytes_received = result.get('received_progress_bytes', session.bytes_received)
        if result.get('dfile_done_ack_verified'):
            session.saved = list(result.get('saved_files', []))
            session.state = 'completed'
            self.on_log(f'received {len(session.saved)} file(s) from {session.peer["name"]}')
        elif result.get('inspection_offer_rejected'):
            session.state = 'declined'
            self.on_log(f'declined transfer from {session.peer["name"]}')
        elif children.stopped.is_set():
            session.state = 'cancelled'
        else:
            raise ValueError('Huawei transfer completion was not acknowledged')
