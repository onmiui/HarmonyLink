@echo off
rem HarmonyLink (鸿蒙星河互联) 安装器入口：双击即可。
rem Keep this file ASCII-only: cmd.exe reads it in the OEM code page.

setlocal
powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath powershell -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','\"%~dp0install.ps1\"' -Verb RunAs"
