"""Restore file timestamps from photo/video metadata.

Huawei's DFile protocol carries only name + size, so received files land with "now" as their
timestamp. For photos and videos we can do better: read the embedded creation time and put it
back on the file so Explorer sorts them by shooting time.
"""
from __future__ import annotations

import datetime as _dt
import os
import struct
from pathlib import Path

_PHOTO_SUFFIXES = {'.jpg', '.jpeg', '.jpe', '.tif', '.tiff', '.heic', '.heif', '.dng', '.png'}
_VIDEO_SUFFIXES = {'.mp4', '.mov', '.m4v', '.3gp'}


def apply(path: str | Path) -> bool:
    """Best-effort: set mtime/atime from metadata. Returns True when a timestamp was applied."""
    p = Path(path)
    suffix = p.suffix.lower()
    try:
        if suffix in _PHOTO_SUFFIXES:
            when = _photo_time(p)
        elif suffix in _VIDEO_SUFFIXES:
            when = _video_time(p)
        else:
            return False
        if when is None:
            return False
        stamp = when.timestamp()
        os.utime(p, (stamp, stamp))
        return True
    except Exception:
        return False


def _photo_time(path: Path) -> _dt.datetime | None:
    data = path.read_bytes()
    blob = None
    if data[:2] == b'\xff\xd8':                      # JPEG: APP1 "Exif\0\0"
        i = 2
        while i + 4 <= len(data):
            if data[i] != 0xFF:
                break
            marker, size = data[i + 1], struct.unpack('>H', data[i + 2:i + 4])[0]
            if marker == 0xE1 and data[i + 4:i + 10] == b'Exif\x00\x00':
                blob = data[i + 10:i + 2 + size]
                break
            if marker in (0xDA, 0xD9):
                break
            i += 2 + size
    elif data[:4] in (b'II*\x00', b'MM\x00*'):       # plain TIFF / DNG
        blob = data
    else:                                            # HEIC/HEIF keep Exif as an item payload
        at = data.find(b'Exif\x00\x00')
        if at > 0:
            blob = data[at + 6:]
    if not blob:
        return None
    tag = _find_tag(blob, 0x9003) or _find_tag(blob, 0x0132)   # DateTimeOriginal, DateTime
    return _parse_exif_time(tag) if tag else None


def _find_tag(blob: bytes, wanted: int) -> str | None:
    if len(blob) < 8:
        return None
    endian = '<' if blob[:2] == b'II' else '>'
    try:
        ifd0 = struct.unpack(endian + 'I', blob[4:8])[0]
        for offset in _ifd_offsets(blob, ifd0, endian):
            value = _scan_ifd(blob, offset, endian, wanted)
            if value:
                return value
    except Exception:
        return None
    return None


def _ifd_offsets(blob: bytes, ifd0: int, endian: str):
    yield ifd0
    exif = _scan_ifd_pointer(blob, ifd0, endian, 0x8769)     # ExifIFD pointer
    if exif:
        yield exif


def _scan_ifd_pointer(blob: bytes, offset: int, endian: str, wanted: int) -> int | None:
    try:
        count = struct.unpack(endian + 'H', blob[offset:offset + 2])[0]
        for i in range(count):
            e = offset + 2 + i * 12
            tag, typ, cnt = struct.unpack(endian + 'HHI', blob[e:e + 8])
            if tag == wanted and typ == 4 and cnt == 1:
                return struct.unpack(endian + 'I', blob[e + 8:e + 12])[0]
    except Exception:
        return None
    return None


def _scan_ifd(blob: bytes, offset: int, endian: str, wanted: int) -> str | None:
    try:
        count = struct.unpack(endian + 'H', blob[offset:offset + 2])[0]
        for i in range(count):
            e = offset + 2 + i * 12
            tag, typ, cnt = struct.unpack(endian + 'HHI', blob[e:e + 8])
            if tag != wanted:
                continue
            size = struct.unpack(endian + 'I', blob[e + 4 + 4:e + 12])[0] if typ == 2 else cnt
            raw = blob[e + 8:e + 12] if size <= 4 else blob[struct.unpack(endian + 'I', blob[e + 8:e + 12])[0]:][:size]
            return raw.split(b'\x00')[0].decode('ascii', 'ignore')
    except Exception:
        return None
    return None


def _parse_exif_time(text: str) -> _dt.datetime | None:
    for fmt in ('%Y:%m:%d %H:%M:%S', '%Y-%m-%d %H:%M:%S', '%Y:%m:%d %H:%M'):
        try:
            return _dt.datetime.strptime(text.strip(), fmt)
        except ValueError:
            continue
    return None


def _video_time(path: Path) -> _dt.datetime | None:
    """Read creation_time from the MP4/MOV 'mvhd' box (seconds since 1904-01-01 UTC)."""
    with path.open('rb') as fh:
        head = fh.read(4096)
        at = head.find(b'mvhd')
        if at < 0:
            return None
        fh.seek(at + 4)
        raw = fh.read(24)
    if len(raw) < 8:
        return None
    try:
        version = raw[0]
        seconds = struct.unpack('>I', raw[4:8])[0] if version == 0 else struct.unpack('>Q', raw[4:12])[0]
        if seconds == 0:
            return None
        return _dt.datetime(1904, 1, 1, tzinfo=_dt.timezone.utc) + _dt.timedelta(seconds=seconds)
    except Exception:
        return None
