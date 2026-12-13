"""sys.path / shim bootstrap.

Order matters: ``compat`` must win over ``vendor/androp/Sources`` because both
provide ``network_routes`` and ``huawei_tcp``; the compat copies are the
Windows implementations.
"""
import sys

from . import paths

_ready = False


def setup():
    """Make the vendored anDrop protocol code importable and install shims."""
    global _ready
    if _ready:
        return
    wanted = [paths.SOURCES, paths.PYDEPS, paths.SCRIPTS, paths.COMPAT]
    for entry in wanted:  # reversed insertion: COMPAT ends up first
        text = str(entry)
        if text in sys.path:
            sys.path.remove(text)
        sys.path.insert(0, text)
    import wincompat  # noqa: F401  (imports only after compat is on the path)
    wincompat.install()
    _ready = True
