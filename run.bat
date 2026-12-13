@echo off
rem NekoHua launcher: Windows <-> HarmonyOS file transfer over Huawei Share.
rem Requires Python 3.10+ (64-bit). Dependencies ship in vendor\py.
setlocal
cd /d "%~dp0"
set "PYTHONPATH=%~dp0vendor\py"

set "PY="
where py >nul 2>nul && set "PY=py -3"
if not defined PY (
  where python >nul 2>nul && set "PY=python"
)
if not defined PY (
  echo [NekoHua] Python 3.10+ was not found on PATH.
  echo           Install it from https://www.python.org/downloads/windows/
  pause
  exit /b 1
)

%PY% "%~dp0nekohua.py" %*
if errorlevel 1 pause
