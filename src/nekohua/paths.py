"""Filesystem locations for NekoHua."""
import os
import sys
from pathlib import Path

if getattr(sys, 'frozen', False):  # PyInstaller onefile: assets live in _MEIPASS
    ROOT = Path(getattr(sys, '_MEIPASS', Path(sys.executable).resolve().parent))
else:
    ROOT = Path(__file__).resolve().parents[2]
COMPAT = ROOT / 'compat'
VENDOR = ROOT / 'vendor'
SCRIPTS = VENDOR / 'androp' / 'scripts'
SOURCES = VENDOR / 'androp' / 'Sources'
PYDEPS = VENDOR / 'py'
TESTS = ROOT / 'tests'


def app_dir():
    override = os.environ.get('NEKOHUA_HOME')
    if override:
        path = Path(override).expanduser()
    else:
        base = os.environ.get('LOCALAPPDATA') or os.environ.get('APPDATA') or str(Path.home())
        path = Path(base) / 'NekoHua'
    try:
        path.mkdir(parents=True, exist_ok=True)
    except OSError:
        import tempfile
        path = Path(tempfile.gettempdir()) / 'NekoHua'
        path.mkdir(parents=True, exist_ok=True)
    return path


def identity_path():
    return app_dir() / 'identity.pem'


def settings_path():
    return app_dir() / 'settings.json'


def default_download_dir():
    override = os.environ.get('NEKOHUA_DOWNLOAD_DIR')
    candidates = [Path(override).expanduser()] if override else [Path.home() / 'Downloads' / 'NekoHua']
    candidates.append(app_dir() / 'Downloads')
    for path in candidates:
        try:
            path.mkdir(parents=True, exist_ok=True)
            return path
        except OSError:
            continue
    raise OSError(13, 'no writable download folder', str(candidates[0]))


def log_path():
    return app_dir() / 'nekohua.log'


def scratch_dir(parent, prefix):
    """Create a uniquely named scratch directory under ``parent``.

    Deliberately avoids ``tempfile.mkdtemp``: its 0o700 mode turns into an ACL
    that some restricted tokens (sandboxed sessions) cannot write into.
    """
    import secrets
    parent = Path(parent)
    parent.mkdir(parents=True, exist_ok=True)
    for _ in range(10):
        path = parent / f'{prefix}{secrets.token_hex(6)}'
        try:
            path.mkdir()
        except FileExistsError:
            continue
        return path
    raise OSError(17, 'could not create a scratch directory', str(parent))
