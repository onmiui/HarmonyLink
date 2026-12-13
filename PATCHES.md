# 对 vendor/androp 的改动

`vendor/androp/` 是 [TakeruF/androp](https://github.com/TakeruF/androp) 的源码副本（GPL-3.0-only）。
NekoHua 只对 Python 协议脚本做了**最小、可审查**的改动；Windows 适配主要靠 `compat/wincompat.py` 在运行时打补丁，而不是改上游代码。

## 直接改过的文件

### `vendor/androp/scripts/huawei-transfer-probe.py`

只加了一段诊断输出：在 `except (OSError, ValueError)` 分支里，若环境变量 `NEKOHUA_DEBUG=1`，把
`traceback.format_exc()` 写进结果 JSON 的 `traceback` 字段。默认（不设环境变量）行为与上游完全一致，不影响协议。

### `vendor/androp/scripts/huawei-receive-channels.py`

`unsupported post-offer command` 的异常消息里附带了收到的 TLV 标签与字段值，便于定位未实现的命令。仅是错误信息更详细。

## 运行时生成的文件

### `vendor/androp/scripts/_nekohua_selftest_transfer_probe.py`

`src/nekohua/probe.py::_selftest_copy()` 在 `NEKOHUA_SELFTEST_SENDER=1` 时生成，用于**本机回环自检**（PC 发 → PC 收）。
上游的 sender 假定对端是真机，而真机由手机侧主动发 `META_INFO`；两台 Mac/PC 实现对接会互相等死。副本做三处文本替换（每处锚点数都会校验，上游改动导致失配时直接报错而不是静默跳过）：

1. 放开「目标不能是本机地址」的断言；
2. 对 `META_INFO` 的回复改用 `META_ACK` + `META_DEVICE_INFO_ACK`，避免两台机器互相回设备信息；
3. 在逻辑连接建立后主动发一次 `META_INFO`（真机行为）。

该文件是生成物，可随时删除；正常（非自检）运行不会生成、也不会使用它。之所以放在 `scripts/` 目录，是因为上游用
`Path(__file__).with_name(...)` 加载同目录的 auth/batch/channels 脚本。

### `vendor/androp/scripts/__pycache__/`

importlib 加载时产生的字节码缓存，可删除。

## 运行时 monkeypatch（不改文件）

`src/nekohua/probe.py` 在加载 batch 模块后替换 `identity()`：Windows 的 `lstat()` 用创建时间填充 `st_ctime`，而对裸描述符
`fstat()` 得到的是最后写入时间，上游「源文件在快照前被改动」的检查会误判。替换后仍校验设备号、inode、大小与 mtime。

`compat/wincompat.py::install()` 在加载协议代码前替换：`os.read`、`os.set_blocking`、`os.fsync`、`subprocess.Popen`
（`nc`）、`subprocess.run`（`route`/`lsof`）、`tempfile.mkdtemp`、`pathlib.Path.mkdir`/`touch`。细节见 README 的适配表。

## 重新同步上游

1. 用新版上游覆盖 `vendor/androp/`；
2. `python nekohua.py selftest`（12 项，含 `probe_modules_load`，会校验自检副本的三处锚点）；
3. `python tests/e2e_self.py`（3 MiB 回环，校验 SHA-256）。

锚点失配时 `_selftest_copy()` 会抛 `RuntimeError: selftest patch anchor ... matched N times, expected M`，按提示更新即可。
