# Build NekoHua (WinUI 3 shell + Python protocol worker).
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File app\NekoHua\build.ps1
#   powershell ... -File app\NekoHua\build.ps1 -Configuration Release
#
# Needs the .NET 8 SDK (pass -Dotnet <path to dotnet.exe> if it is not on PATH).
# Visual Studio is not required: the project skips the PRI/Appx packaging tasks.
#
# Keep this file ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.

param(
    [string]$Configuration = 'Debug',
    [string]$Dotnet = '',
    [string]$OutputDir = ''
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = Split-Path -Parent (Split-Path -Parent $here)
$project = Join-Path $here 'HarmonyLink.csproj'

if (-not $Dotnet) {
    $Dotnet = if ($env:DOTNET_ROOT) { Join-Path $env:DOTNET_ROOT 'dotnet.exe' } else { 'dotnet' }
}

# Use a repo-local NuGet cache when present (restricted sandboxes cannot write %APPDATA%).
if (-not $env:NUGET_PACKAGES) {
    $localFeed = Join-Path $repo '.tools\nuget'
    if (Test-Path $localFeed) { $env:NUGET_PACKAGES = $localFeed }
}

Write-Host "dotnet : $Dotnet"
Write-Host "project: $project"

# Output goes to app\NekoHua\out\ rather than bin\: the sandbox can leave a foreign
# process holding bin\...\NekoHua.dll, and MSBuild cannot overwrite a file that is in use.
if (-not $OutputDir) { $OutputDir = Join-Path $here 'out' }
$out = $OutputDir

& $Dotnet build $project -c $Configuration -p:Platform=x64 -p:OutputPath="$out\"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (exit $LASTEXITCODE)" }

# The protocol worker, its crypto dependencies and the Python runtime live next to the exe.
foreach ($pair in @(
        @{ Source = (Join-Path $repo 'worker'); Target = (Join-Path $out 'worker') },
        @{ Source = (Join-Path $repo 'vendor\py'); Target = (Join-Path $out 'vendor\py') })) {
    if (-not (Test-Path $pair.Source)) { continue }
    if (Test-Path $pair.Target) {
        # Files received into the output folder carry a Deny-Delete ACE in this sandbox;
        # a failed wipe must not break the build, merging is good enough.
        try { Remove-Item $pair.Target -Recurse -Force -ErrorAction Stop }
        catch { Write-Warning "keeping $($pair.Target) (cannot delete: $($_.Exception.Message))" }
    }
    New-Item -ItemType Directory -Force -Path $pair.Target | Out-Null
    Copy-Item (Join-Path $pair.Source '*') $pair.Target -Recurse -Force
}

$embed = Join-Path $repo '.python-embed'
$python = Join-Path $out 'python'
if ((Test-Path $embed) -and -not (Test-Path (Join-Path $python 'python.exe'))) {
    Copy-Item $embed $python -Recurse -Force
}

Write-Host ""
$exe = Get-ChildItem $out -Filter *.exe | Where-Object { $_.Name -notin @("RestartAgent.exe", "createdump.exe") } | Select-Object -First 1
Write-Host ("built: " + $exe.FullName)
if (-not (Test-Path (Join-Path $out 'worker\worker.py'))) {
    Write-Warning "worker\ was not staged: close any running NekoHua/python process (they lock the output folder) and rerun."
}
if (-not (Test-Path (Join-Path $python 'python.exe'))) {
    Write-Warning "no python\ in the output: unzip python-3.12-embed-amd64.zip into $repo\.python-embed and rerun, or set NEKOHUA_PYTHON."
}
