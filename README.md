# 鸿蒙星河互联 (HarmonyLink)

Windows ↔ 鸿蒙 (HarmonyOS) 文件互传。Windows 端实现华为「华为分享」协议，与手机原生华为分享互通：手机照常「分享 → 华为分享」即可发到电脑，电脑也能直接发给手机。

- Windows 端：WinUI 3（C#，代码构建 UI，无 XAML 文件）
- 协议端：Python worker（复用 [anDrop](https://github.com/TakeruF/androp) 的 Huawei Share 实现）
- 交互：托盘常驻；左键托盘弹出面板，右键弹出菜单

## 功能

- 发现同网段的华为/鸿蒙手机（广播 mode=10 的“可接收”广告）
- 电脑 → 手机：点设备 → 选文件 → 发送；状态：等待确认 / 发送中 / 已完成 / 失败
- 手机 → 电脑：手机分享后弹出接收卡（接收 / 拒绝），完成后弹「打开文件夹」卡
- 待发送队列：先选文件再点设备发送；支持 Ctrl+V 粘贴文件
- 设置：本机显示名称、接收文件保存位置、开机自启（均即时生效）
- 默认保存目录：`E:\华为分享` → `D:\华为分享` → `C:\华为分享`（按可写性顺延），回退到用户目录
- 安装包自动放行防火墙端口，卸载时清理

## 目录结构

```
app/HarmonyLink/   WinUI 3 外壳（C#）：托盘、面板、设置、接收/完成卡片
worker/            Python worker：Huawei Share 协议（anDrop 派生）
installer/         Inno Setup 脚本；产物在 dist/
docs/              设计草图与说明
```

## 构建

需要 .NET 8 SDK（无需 Visual Studio）：

```powershell
powershell -ExecutionPolicy Bypass -File app\HarmonyLink\build.ps1
```

产物在 `app\HarmonyLink\out\`，`python\`、`worker\`、`vendor\py\` 需随 exe 分发。

安装包（需 Inno Setup 6+）：

```powershell
ISCC.exe installer\HarmonyLink.iss
```

## 使用

1. 管理员身份运行安装包（写防火墙规则、开机自启需要）；
2. 首次启动允许 Windows 防火墙提示；
3. 手机打开「华为分享」，电脑名会出现在手机的分享列表；
4. 手机 → 电脑：手机选文件 → 分享 → 华为分享 → 选电脑；
5. 电脑 → 手机：托盘面板点设备，选文件发送。

## 说明

- 协议实现参考并复用 anDrop（GPL-3.0）的 Huawei Share 部分，本仓库遵循 GPL-3.0。
- 未签名安装包会触发 SmartScreen「未知发布者」，点「仍要运行」即可。
