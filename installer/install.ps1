# HarmonyLink (鸿蒙星河互联) 安装 / 卸载脚本
#   powershell -ExecutionPolicy Bypass -File install.ps1                普通安装
#   powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall     卸载
#   powershell -ExecutionPolicy Bypass -File install.ps1 -DryRun        只打印动作
# 安装目录：%LOCALAPPDATA%\HarmonyLink（无需管理员；防火墙规则与快捷方式同样当前用户级）
param(
    [switch]$Uninstall,
    [switch]$DryRun,
    [string]$Source = ''
)

$ErrorActionPreference = 'Stop'
$AppName = '鸿蒙星河互联'
$AppId = 'HarmonyLink'
$Version = '1.2.2'
$InstallDir = Join-Path $env:LOCALAPPDATA $AppId
$Exe = Join-Path $InstallDir 'HarmonyLink.exe'
$RunKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$UninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$AppId"
$Desktop = [Environment]::GetFolderPath('Desktop')
$StartMenu = [Environment]::GetFolderPath('Programs')

function Step($text) {
    Write-Host ("  " + $text)
    if ($DryRun) { return }
}

function Remove-FirewallRules {
    foreach ($name in @("$AppName (UDP 5684)", "$AppName (TCP)")) {
        if ($DryRun) { Step "删除防火墙规则 $name"; continue }
        & netsh advfirewall firewall delete rule name="$name" | Out-Null
    }
}

function Uninstall-App {
    Write-Host "卸载 $AppName $Version ..."
    Get-Process -Name 'HarmonyLink', 'NekoHua' -ErrorAction SilentlyContinue | ForEach-Object {
        try { $_.Kill() } catch { }
    }
    Remove-FirewallRules
    if (-not $DryRun) {
        Remove-ItemProperty -Path $RunKey -Name $AppId -ErrorAction SilentlyContinue
        Remove-Item -Path $UninstallKey -Recurse -Force -ErrorAction SilentlyContinue
        foreach ($lnk in @((Join-Path $Desktop "$AppName.lnk"), (Join-Path $StartMenu "$AppName.lnk"))) {
            Remove-Item $lnk -Force -ErrorAction SilentlyContinue
        }
    }
    Remove-Item -Path $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "卸载完成。" -ForegroundColor Green
}

function Install-App {
    $src = if ($Source) { $Source } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
    if (-not (Test-Path (Join-Path $src 'HarmonyLink.exe'))) {
        throw "在 $src 里找不到 HarmonyLink.exe，请在已部署的程序目录里运行本脚本。"
    }

    Write-Host "安装 $AppName $Version → $InstallDir"
    Get-Process -Name 'HarmonyLink', 'NekoHua' -ErrorAction SilentlyContinue | ForEach-Object {
        try { $_.Kill() } catch { }
    }

    Step "复制程序文件"
    if (-not $DryRun) {
        New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
        & robocopy $src $InstallDir /MIR /NFL /NDL /NJH /NJS /NP /XF 'install.ps1' '安装.cmd' '发布到D盘.cmd' | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "复制失败 (robocopy exit $LASTEXITCODE)" }
        Copy-Item (Join-Path $src 'install.ps1') $InstallDir -Force -ErrorAction SilentlyContinue
    }

    Step "放行防火墙 5684/UDP"
    if (-not $DryRun) {
        & netsh advfirewall firewall delete rule name="$AppName (UDP 5684)" | Out-Null
        & netsh advfirewall firewall add rule name="$AppName (UDP 5684)" dir=in action=allow protocol=UDP localport=5684 program="$Exe" enable=yes profile=private,domain | Out-Null
    }

    Step "写入开机自启"
    if (-not $DryRun) {
        New-Item -Path $RunKey -Force | Out-Null
        Set-ItemProperty -Path $RunKey -Name $AppId -Value "`"$Exe`" --background"
    }

    Step "创建桌面 / 开始菜单快捷方式"
    if (-not $DryRun) {
        $shell = New-Object -ComObject WScript.Shell
        foreach ($path in @((Join-Path $Desktop "$AppName.lnk"), (Join-Path $StartMenu "$AppName.lnk"))) {
            $lnk = $shell.CreateShortcut($path)
            $lnk.TargetPath = $Exe
            $lnk.WorkingDirectory = $InstallDir
            $lnk.IconLocation = "$Exe,0"
            $lnk.Description = $AppName
            $lnk.Save()
        }
    }

    Step "注册卸载项（设置 → 应用）"
    if (-not $DryRun) {
        New-Item -Path $UninstallKey -Force | Out-Null
        Set-ItemProperty $UninstallKey DisplayName $AppName
        Set-ItemProperty $UninstallKey DisplayVersion $Version
        Set-ItemProperty $UninstallKey Publisher '鸿蒙星河互联'
        Set-ItemProperty $UninstallKey DisplayIcon "$Exe,0"
        Set-ItemProperty $UninstallKey InstallLocation $InstallDir
        Set-ItemProperty $UninstallKey NoModify 1 -Type DWord
        Set-ItemProperty $UninstallKey NoRepair 1 -Type DWord
        Set-ItemProperty $UninstallKey UninstallString "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$InstallDir\install.ps1`" -Uninstall"
    }

    Write-Host "安装完成：$Exe" -ForegroundColor Green
    if (-not $DryRun) { Start-Process $Exe -ArgumentList '--background' | Out-Null }
}

if ($Uninstall) { Uninstall-App } else { Install-App }
