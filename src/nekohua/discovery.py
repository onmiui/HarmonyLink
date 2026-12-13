# SPDX-License-Identifier: GPL-3.0-only
"""HarmonyOS Huawei-Share discovery over CoAP/UDP 5684 (Windows).

``advertisement`` / ``decode_advertisement`` are copied from anDrop's
``Sources/huawei_runtime.py`` (GPL-3.0, Copyright (c) 2026 anDrop
contributors) and kept deliberately byte-identical: HarmonyOS phones are
strict about the CoAP option layout and the ``device_discover`` resource.
"""
import hashlib
import ipaddress
import json
import secrets
import select
import socket
import struct
import time
from dataclasses import dataclass, field

from network_routes import private_ipv4

SHARE_CAPABILITY = 256  # OpenHarmony DSoftBus capability bit 8 (share).
DEVICE_KINDS = {12: 'computer', 14: 'phone', 17: 'tablet'}
DISCOVERY_PORT = 5684
MULTICAST = '224.0.0.1'


def unique_json(pairs):
    value = {}
    for key, item in pairs:
        if key in value:
            raise ValueError('duplicate discovery field')
        value[key] = item
    return value


def decode_advertisement(data, host, local):
    """Parse one complete CoAP datagram; never scan arbitrary bytes for JSON."""
    if not private_ipv4(host) or ipaddress.ip_address(host) not in local.network or host == local.address:
        raise ValueError('discovery source is not on selected LAN')
    if not 4 <= len(data) <= 8192 or data[0] >> 6 != 1 or data[0] & 15 > 8:
        raise ValueError('invalid CoAP header')
    message_type, token_size = (data[0] >> 4) & 3, data[0] & 15
    confirmable = message_type == 0
    if message_type not in (0, 1) or data[1] != 2 or 4 + token_size > len(data):
        raise ValueError('unsupported discovery message')
    offset, number, options = 4 + token_size, 0, []

    def extended(nibble):
        nonlocal offset
        if nibble < 13:
            return nibble
        count = 1 if nibble == 13 else 2 if nibble == 14 else 0
        if not count or offset + count > len(data):
            raise ValueError('invalid CoAP option length')
        value = int.from_bytes(data[offset:offset + count], 'big') + (13 if count == 1 else 269)
        offset += count
        return value

    while offset < len(data) and data[offset] != 255:
        initial = data[offset]
        offset += 1
        number += extended(initial >> 4)
        length = extended(initial & 15)
        if offset + length > len(data) or len(options) >= 16:
            raise ValueError('truncated discovery option')
        options.append((number, data[offset:offset + length]))
        offset += length
    # HarmonyOS sends Uri-Host + Uri-Path with no Content-Format. Its Uri-Host
    # must remain bound to this LAN pair; never use it as a connection target.
    uri_hosts = (local.address.encode(), host.encode(), str(local.network.broadcast_address).encode(), b'224.0.0.1')
    valid = (len({n for n, _ in options}) == len(options)
             and dict(options).get(11) == b'device_discover'
             and all(n in (3, 11, 12) for n, _ in options)
             and dict(options).get(3, local.address.encode()) in uri_hosts
             and dict(options).get(12, b'2') == b'2')
    if not valid or offset >= len(data) - 1:
        shape = ','.join(f'{n}:{len(v)}' for n, v in options)
        shape += f';path={dict(options).get(11) == b"device_discover"};host={dict(options).get(3, local.address.encode()) in uri_hosts};format={dict(options).get(12, b"2") == b"2"}'
        raise ValueError('unsupported discovery resource:' + shape)
    payload = data[offset + 1:]
    # Native SoftBus serializes a terminating C NUL inside the CoAP payload.
    # Accept exactly that terminator, never a second record or trailing data.
    if payload.endswith(b'\0'):
        payload = payload[:-1]
    value = json.loads(payload.decode('utf-8'), object_pairs_hook=unique_json)
    if not isinstance(value, dict) or value.get('wlanIp') != host or value.get('bType') != 5:
        raise ValueError('discovery address or business mismatch')
    caps = value.get('capabilityBitmap')
    kind = DEVICE_KINDS.get(value['type'], 'unknown') if type(value.get('type')) is int else 'unknown'
    # An idle HarmonyOS 7 phone answers discovery without the SHARE bit, yet
    # accepts Huawei Share on its advertised port. Other types must advertise it.
    if (not isinstance(caps, list) or not 1 <= len(caps) <= 4 or any(type(v) is not int or not 0 <= v < 2**32 for v in caps)
            or not (caps[0] & SHARE_CAPABILITY or kind in ('phone', 'tablet'))
            or type(value.get('mode')) is not int or value['mode'] not in (0, 1, 2, 10)):
        mode = value.get('mode')
        shape = f'mode={mode}' if type(mode) is int and 0 <= mode <= 255 else 'mode=invalid'
        if isinstance(caps, list) and len(caps) <= 4 and all(type(v) is int and 0 <= v < 2**32 for v in caps):
            shape += ';caps=' + ','.join(str(v) for v in caps)
        raise ValueError('not a Huawei Share discovery record:' + shape)
    service = value.get('serviceData')
    if not isinstance(service, str) or len(service) > 256:
        raise ValueError('invalid discovery service data')
    ports = [item[5:] for item in service.split(',') if item.startswith('port:')]
    if len(ports) != 1 or not ports[0].isascii() or not ports[0].isdigit() or not 1 <= int(ports[0]) <= 65535:
        raise ValueError('invalid or ambiguous discovery port')
    identity = value.get('deviceId')
    name = value.get('devicename', 'Huawei')
    if not isinstance(identity, str) or not 1 <= len(identity) <= 512 or not isinstance(name, str) or not 1 <= len(name) <= 100 or any(ord(c) < 32 for c in name):
        raise ValueError('invalid discovery identity metadata')
    # Ephemeral routing ID only: never feed this into anDrop's trusted-device IDs.
    identifier = 'huawei:' + hashlib.sha256((host + '\0' + identity).encode()).hexdigest()
    # PC + osType:2 is the Apple compatibility advertisement already emitted
    # by anDrop and Petal. Transport is not manufacturer identity. Use this
    # optional, self-reported hint only for display, never for peer trust.
    extension = value.get('extendServiceData')
    os_types = []
    if isinstance(extension, str) and len(extension) <= 256:
        os_types = [item.partition(':')[2] for item in extension.split(',') if item.partition(':')[0] == 'osType']
    brand = 'Apple' if kind == 'computer' and os_types == ['2'] else 'Huawei'
    return {'id': identifier, 'host': host, 'port': int(ports[0]), 'name': name, 'brand': brand,
            'kind': kind, 'last': time.monotonic()}, confirmable, data[2:4]


def advertisement(local, port, identity, name, discovering=False):
    value = {'deviceId': json.dumps({'UDID': identity}, separators=(',', ':')), 'devicename': name[:60],
             'type': 12, 'hicomversion': '', 'mode': 1 if discovering else 10, 'deviceHash': '',
             'serviceData': f'port:{port},', 'extendServiceData': 'osType:2,nbVer:9,rssi:-58,abl:8',
             'wlanIp': local, 'capabilityBitmap': [256], 'bType': 5, 'seqNo': secrets.randbelow(65536)}
    if discovering:
        value['coapUri'] = f'coap://{local}:5684/device_discover'
    return b'\x42\x02' + secrets.token_bytes(4) + b'\xbd\x02device_discover\x11\x32\xff' + json.dumps(value, separators=(',', ':')).encode()


@dataclass
class Peer:
    id: str
    host: str
    port: int
    name: str
    brand: str
    kind: str
    last: float = field(default_factory=time.monotonic)

    def public(self):
        return {'id': self.id, 'host': self.host, 'port': self.port, 'name': self.name,
                'brand': self.brand, 'kind': self.kind, 'last': self.last}


class Discovery:
    """UDP responder/advertiser on 5684 for one LAN interface."""

    def __init__(self, local, identity, name, port_provider, *, quiet=False):
        self.local = local
        self.identity = identity
        self.name = name
        self.port_provider = port_provider
        self.quiet = quiet
        self.peers = {}
        self.responses = {}
        self.rejected = 0
        self._last_send = 0.0
        self._socket = None
        self.port = 0
        self.warning = ''

    # -- lifecycle ---------------------------------------------------------
    def open(self):
        sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        try:
            sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            sock.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
            try:
                sock.bind(('', DISCOVERY_PORT))
                self.port = DISCOVERY_PORT
            except OSError as error:
                # Another program (anDrop, Petal, a leftover instance) may own
                # 5684. Broadcasting still works from an ephemeral port and most
                # phones answer the source address they were discovered from.
                if error.errno not in (13, 48, 98, 10013, 10048):
                    raise
                sock.bind(('', 0))
                self.port = sock.getsockname()[1]
                self.warning = (f'UDP {DISCOVERY_PORT} 被其他程序占用，已改用端口 {self.port} 广播；'
                                '若手机发现不到本机，请关闭占用该端口的程序')
            try:
                sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, 1)
                sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_IF,
                                socket.inet_aton(self.local.address))
            except OSError:
                pass
            mreq = struct.pack('4s4s', socket.inet_aton(MULTICAST), socket.inet_aton(self.local.address))
            try:
                sock.setsockopt(socket.IPPROTO_IP, socket.IP_ADD_MEMBERSHIP, mreq)
            except OSError:
                pass
            sock.setblocking(False)
        except BaseException:
            sock.close()
            raise
        self._socket = sock
        return self

    def close(self):
        if self._socket is not None:
            try:
                self._socket.close()
            finally:
                self._socket = None

    @property
    def socket(self):
        return self._socket

    def fileno(self):
        return self._socket.fileno() if self._socket is not None else -1

    # -- discovery ---------------------------------------------------------
    def packet(self, discovering=False):
        return advertisement(self.local.address, self.port_provider(), self.identity, self.name, discovering)

    def send(self, host, data):
        if self._socket is None:
            return
        try:
            self._socket.sendto(data, (host, DISCOVERY_PORT))
        except OSError:
            pass

    def announce(self, now=None):
        now = time.monotonic() if now is None else now
        if self._socket is None or now - self._last_send < 1.0:
            return
        self._last_send = now
        data = self.packet()
        targets = {f'{self.local.network.broadcast_address}', '255.255.255.255', MULTICAST}
        for target in targets:
            try:
                self._socket.sendto(data, (target, DISCOVERY_PORT))
            except OSError:
                continue

    def drain(self):
        """Read every pending datagram; returns peers discovered in this batch."""
        if self._socket is None:
            return []
        fresh = []
        while True:
            try:
                ready = select.select([self._socket], [], [], 0)[0]
            except OSError:
                return fresh
            if not ready:
                return fresh
            try:
                data, (host, _) = self._socket.recvfrom(65536)
            except OSError:
                return fresh
            try:
                peer, confirmable, message_id = decode_advertisement(data, host, self.local)
            except (ValueError, TypeError, KeyError, RecursionError):
                if len(data) > 4:
                    self.rejected += 1
                continue
            known = self.peers.get(peer['id'])
            peer['last'] = time.monotonic()
            self.peers[peer['id']] = peer
            if known is None or known['port'] != peer['port']:
                fresh.append(peer)
            if len(self.peers) > 64:
                oldest = min(self.peers, key=lambda key: self.peers[key]['last'])
                self.peers.pop(oldest, None)
            if confirmable:
                self.send(host, b'\x60\x00' + message_id)
            if time.monotonic() - self.responses.get(host, 0) >= 2:
                self.responses[host] = time.monotonic()
                if len(self.responses) > 64:
                    self.responses.pop(min(self.responses, key=self.responses.get))
                # Always answer as a receiver (PUBLISH_MODE_PROACTIVE): phones do not
                # list a mode-1 discoverer.
                self.send(host, self.packet(discovering=False))
        return fresh

    def visible(self, ttl=10.0):
        now = time.monotonic()
        return [p for p in self.peers.values() if now - p['last'] < ttl]

    def by_host(self, host):
        return [p for p in self.peers.values() if p['host'] == host]

    def lookup(self, peer_id):
        return self.peers.get(peer_id)
