# NekoHua

Windows ⇄ HarmonyOS（鸿蒙）文件互传，只做这一件事。

界面是原生 WinUI 3，协议层是 [anDrop](https://github.com/TakeruF/androp)（macOS 版「华为分享」）的 Windows 移植：
不需要手机装 App、不需要数据线、不需要账号，只要 PC 和手机在同一个 Wi-Fi 里，走华为「分享」的私有协议直连。

> 状态：协议已在本机回环（发送端 → 接收端，3 MiB，SHA-256 一致）和离线自检（12/12）跑通；
> 真机联调需要先让出 UDP 5684（见下）。nekodrop 在同一台鸿蒙设备上用「华为分享」实测可用，本项目的协议层与它同源。

## 用法

1. 运行 `NekoHua.exe`。
2. 让手机和电脑连同一个 Wi-Fi，手机下拉控制中心打开「华为分享」。
3. **手机 → PC**：手机选中文件 → 分享 → 华为分享 → 选列表里的这台电脑 → PC 上点「接收」。
4. **PC → 手机**：等手机出现在「附近设备」里，点它右边的「发送」，或直接把文件拖进窗口；手机上确认接收。
5. 收到的文件在「下载」文件夹（页脚可一键打开）。

首次运行建议点右上「配置防火墙」，放行程序本体、UDP 5684 和 TCP 38790-38819（专用网络）。没有管理员权限时，也可以在 Windows 弹窗里勾选「专用网络」放行。

## 端口 5684

华为分享的发现报文固定走 UDP 5684，而且被占用时是**独占**的。如果「华为电脑管家」或其他华为分享工具（包括 nekodrop）正在运行，NekoHua 会提示「端口 5684 被占用」：

- 退出 华为电脑管家（托盘里也要退），或其他占用 5684 的程序；
- 点窗口右上「重新连接」。

## 构建

需要 **.NET 8 SDK**，不需要 Visual Studio（项目关掉了 PRI/Appx 打包管线，只用 `dotnet` CLI）。

```powershell
# 1) 可选：把 Python 3.12 embeddable 解压到 nekohua\.python-embed（随包分发用）
#    https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip
# 2) 构建并组装输出目录
powershell -ExecutionPolicy Bypass -File app\NekoHua\build.ps1
```

输出：`app\NekoHua\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\NekoHua.exe`，
旁边自动带上 `worker\`（Python 协议服务）、`vendor\py\`（cryptography/cffi 解包）和 `python\`（运行时）。
整目录拷走即可运行，不用装 Python。

调试时也可以设置 `NEKOHUA_PYTHON` 指向任意 Python 3.10+ 来代替自带运行时。

## 架构

```
app/NekoHua/
  Program.cs / App.cs     WinUI 3 入口（代码建界面，不用 XAML 文件）
  MainWindow.cs           窗口、设备列表、传输列表、拖拽、确认框、防火墙
  Rows.cs                 设备行 / 传输行
  WorkerClient.cs         起 Python 子进程，JSON 行协议双向通信
  Directory.Build.targets 绕开只存在于 Visual Studio 的 Appx/PRI 打包任务
worker/
  worker.py               stdin/stdout JSON 行协议；发现、接收、发送的调度
  win_compat.py           anDrop 脚本的 Windows 垫片（nc→socket、os.read、route、权限位…）
  huawei-*.py             anDrop 的协议探测器（发现、鉴权、传输）
vendor/py/                cryptography / cffi / pycparser（Windows wheel 解包）
vendor/androp/            anDrop 源码副本（GPL-3.0）
```

前端只管界面和文件选择；所有协议动作都在 Python 侧，事件以 `{"event": ...}` 行推给前端：

| 事件 | 含义 |
| --- | --- |
| `ready` | 服务就绪，带本机地址 / 设备名 |
| `peer` / `peer_gone` | 发现 / 失去手机 |
| `asked` | 手机想发文件过来，等 PC 确认 |
| `incoming` | 接收进度 |
| `stored` | 落盘完成，带目录和文件名 |
| `send` | 发送状态（queued / transferring / done / failed / cancelled） |
| `lost` | 传输中断及原因 |

## 已知限制

- 只在同一广播域有效：跨网段、AP 隔离、访客网络都不行。
- 协议要求 UDP 5684 独占；和华为电脑管家不能同时开。
- 单次传输受上游限制（单文件约 4 GiB / 总量 4 GiB 级别），速度取决于 Wi-Fi。
- 界面为了在无 PRI 资源的打包方式下稳定运行，没有用 XamlControlsResources，控件是最朴素的系统样式。

## 许可

**GPL-3.0-only**。`worker/huawei-*.py`、`win_compat.py` 派生自 [TakeruF/androp](https://github.com/TakeruF/androp)（GPL-3.0），
`vendor/androp/` 是其源码副本；改动见 `PATCHES.md`。分发二进制时须一并提供对应源码。
