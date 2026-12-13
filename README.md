# HarmonyLink 鸿蒙星河互联

Windows 与鸿蒙手机之间的文件互传小工具，基于华为「华为分享」协议实现，无需数据线、无需登录账号。

- 电脑与手机在同一局域网即可互传
- 手机端使用系统自带的「华为分享」，电脑端不需要装华为电脑管家
- 托盘常驻：左键开合面板，右键菜单（打开 / 设置 / 退出）
- 接收时右下角弹出接收卡片，完成后可一键打开文件夹

## 安装

从 [Releases](https://github.com/onmiui/HarmonyLink/releases) 下载最新的 `HarmonyLink-x.y.z-setup.exe`，双击安装。安装过程中会请求一次管理员权限（用于添加防火墙规则），之后程序以普通权限常驻托盘。

> 安装包未做数字签名，SmartScreen 可能提示「Windows 已保护你的电脑」，点「更多信息 → 仍要运行」即可。

## 使用

1. 手机打开「华为分享」，电脑名（默认取当前 Windows 用户名）会出现在手机的附近设备里。
2. 手机 → 电脑：在手机上选择「HarmonyLink」，电脑右下角弹出接收卡片，选择接收/拒绝。
3. 电脑 → 手机：点面板下方「添加文件」或「粘贴」，再点上方设备图标发送；也可以直接右键资源管理器里的文件 →「发送到 → 鸿蒙星河互联」，程序会被唤起并带上这些文件。
4. 托盘图标：左键开合面板，右键弹出菜单；面板失焦会自动收起。

## 设置

- **本机显示名称**：改完点空白处立即生效（手机「华为分享」里看到的名字）。
- **接收文件保存位置**：默认 `E:\华为分享`，E 盘不可用则依次尝试 `D:\华为分享`、`C:\华为分享`，都不可用时回退到 `%USERPROFILE%\华为分享`。
- **开机自启**：开关立即写入注册表 `HKCU\...\Run`。

## 工作原理

程序内置一个 Python 协议栈（来自 [anDrop](https://github.com/TakeruF/androp) 的 Huawei Share 实现），负责：

- UDP 5684 上的 CoAP 设备发现与广播（`device_discover`，可接收模式）
- 基于 `0xBABEFACE` 帧头和 AES-GCM 的加密握手、身份校验
- DFile 协议的字节通道（`IShareReceiverBytesSession`）与文件通道（`IShareReceiverFileSession`）
- 接收端 TCP 监听端口由系统分配后通过广播告知手机

界面层是 WinUI 3（.NET 8），通过标准输入输出与 Python 工作进程通信。

## 从源码构建

需要 .NET 8 SDK 与 [Inno Setup 7](https://jrsoftware.org/isinfo.php)：

```
cd app\HarmonyLink
build.ps1                     # 输出到 app\HarmonyLink\out
installer\build.ps1           # 用 Inno Setup 打包到 installer\dist
```

Python 运行时（embeddable 版 + cryptography）在 `app\HarmonyLink\out\python` 与 `out\vendor\py`，随安装包一起分发。

## 已知限制

- 只支持「华为分享」（不支持鸿蒙 5 / 星闪等新协议）
- 接收端需要手机侧开启「华为分享」，且首次连接可能需要在手机上确认
- 安装包未签名；防火墙规则由安装程序添加，卸载时删除

## 许可

MIT