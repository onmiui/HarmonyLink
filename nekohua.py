#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-only
"""NekoHua launcher: Windows <-> HarmonyOS file transfer over Huawei Share."""
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / 'src'))

from nekohua.cli import main  # noqa: E402

if __name__ == '__main__':
    argv = sys.argv[1:]
    if not argv:
        argv = ['gui']
    sys.exit(main(argv))
