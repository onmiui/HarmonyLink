#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-only
"""Source-checkout entry point for :mod:`nekohua.child`.

The frozen build routes ``NekoHua.exe __probe-send`` straight to the same
module, so this file only exists to add ``src/`` to ``sys.path``.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent / 'src'))

from nekohua.child import main  # noqa: E402

if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
