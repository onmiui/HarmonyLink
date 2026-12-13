# HarmonyLink · 鸿蒙星河互联

Windows 上的「华为分享」桌面端：与 HarmonyOS 手机/平板之间双向互传文件，托盘常驻、拖拽/选文件即发。

> 基于 [anDrop](https://github.com/TakeruF/androp) 的华为分享协议实现（GPL-3.0），外壳为 WinUI 3 + 自写 Python worker。

## 下载

- 安装包（Windows 10/11 x64）：[HarmonyLink-1.2.2-setup.exe](https://github.com/onmiui/HarmonyLink/releases/download/v1.2.2/HarmonyLink-1.2.2-setup.exe)
- 全部版本：[Releases](https://github.com/onmiui/HarmonyLink/releases)

安装包未做代码签名，首次运行 Windows SmartScreen 会提示「未知发布者」，点「仍要运行」即可。

## 功能

- **电脑 → 手机**：面板里点设备 → 选文件（或先选文件再点设备），支持多文件与多设备
- **手机 → 电脑**：手机「华为分享」里会出现本机；收到请求时弹接收卡（接收/拒绝），完成后弹「打开文件夹」卡片
- **托盘面板**：左键/右键托盘图标开合，点击面板外收起；最近传输列表可逐条删除或清空
- **设置**：本机显示名称、接收目录（默认 `E:\华为分享` → `D:\华为分享` → `C:\华为分享`）、开机自启
- 安装时自动放行防火墙 `5684/UDP`，卸载时清理

## 使用

1. 安装并以管理员身份启动（首次启动会请求 UAC，用于写防火墙规则与开机自启）
2. 手机下拉控制中心 → 打开「华为分享」，选择「所有人」可见
3. 电脑端托盘图标 → 面板里出现手机 → 点设备选择文件即可发送
4. 接收：手机点「分享到电脑」→ 选择本机 → 电脑端接收卡点「接收」

## 构建

前置：.NET 8 SDK、Windows App SDK（NuGet 自动还原）、PowerShell 7（或 5.1）。

```powershell
# 应用（输出到 app\HarmonyLink\out）
powershell -ExecutionPolicy Bypass -File app\HarmonyLink\build.ps1

# 安装包（需 Inno Setup 6/7 的 ISCC.exe）
ISCC.exe installer\HarmonyLink.iss
```

产物：`app\HarmonyLink\out\HarmonyLink.exe`、`installer\dist\HarmonyLink-<version>-setup.exe`。

运行依赖随包携带：`python\`（嵌入式 CPython 3.12）、`vendor\py\`（cryptography 等）、`worker\`（协议实现）。

## 目录

```
app/HarmonyLink/     WinUI 3 外壳（MainWindow、托盘、接收/完成卡、设置、worker 通信）
worker/              华为分享协议 worker（Python；androp 的 Sources 与 scripts）
src/nekohua/         纯 Python 协议库与协议级回归测试（离线自检 12/12）
docs/                开发笔记与协议资料
installer/           Inno Setup 脚本与产物
tests/               集成测试脚本
```

## 已知问题

- 未签名，SmartScreen 会提示未知发布者
- 手机端若把「华为分享」设为「仅联系人」，电脑会看到设备但发送会被拒绝
- 电脑与手机需在同一局域网；UDP 广播被防火墙拦截时无法发现设备

## 许可

本项目沿用上游 anDrop 的 **GPL-3.0** 许可。协议实现对 anDrop 的 `worker/` 与 `src/` 有大量复用与改写，二次分发请同样遵守 GPL-3.0。
