; 鸿蒙星河互联 (HarmonyLink) — Inno Setup 脚本
; 需要 Inno Setup 6：ISCC.exe HarmonyLink.iss
; 源目录：..\app\HarmonyLink\out（构建产物），输出 installer\dist
#define MyAppName "鸿蒙星河互联"
#define MyAppVersion "1.2.7"
#define MyAppExe "HarmonyLink.exe"
#define MyAppId "HarmonyLink"
#define BuildDir "..\app\HarmonyLink\out"
#define OutDir "dist"

[Setup]

UsePreviousAppDir=no
CloseApplications=force
RestartApplications=no
AppId={{8E2C1F52-4F0B-4C2E-9E43-3E2D8A5C1B77}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=鸿蒙星河互联
DefaultDirName={code:GetDefaultDir}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir={#OutDir}
OutputBaseFilename=HarmonyLink-{#MyAppVersion}-setup
Compression=lzma2/ultra64
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExe}
SetupIconFile=..\app\HarmonyLink\harmonylink.ico
WizardStyle=modern

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "autostart"; Description: "开机自动启动"; GroupDescription: "附加任务："; Flags: checkedonce
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："

[Files]
Source: "{#BuildDir}\*"; DestDir: "{app}"; Excludes: "__pycache__, *.pyc"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]

Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Run]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#MyAppName} (UDP 5684)"""; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""{#MyAppName} (UDP 5684)"" dir=in action=allow protocol=UDP localport=5684 program=""{app}\{#MyAppExe}"" enable=yes profile=private,domain"; Flags: runhidden
Filename: "{app}\{#MyAppExe}"; Parameters: "--background"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\Classes\*\shell\HarmonyLink"; ValueType: string; ValueName: ""; ValueData: "发送到鸿蒙星河互联"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\HarmonyLink"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\HarmonyLink.exe,0"
Root: HKCU; Subkey: "Software\Classes\*\shell\HarmonyLink\command"; ValueType: string; ValueName: ""; ValueData: """{app}\HarmonyLink.exe"" ""%1"""

[UninstallRun]
Filename: "{cmd}"; Parameters: "/c taskkill /IM HarmonyLink.exe /F >nul 2>&1"; Flags: runhidden; RunOnceId: KillApp
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#MyAppName} (UDP 5684)"""; Flags: runhidden; RunOnceId: "RemoveFirewall"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
Type: filesandordirs; Name: "{localappdata}\NekoHua"
Type: filesandordirs; Name: "{app}"





[Code]
function GetDefaultDir(Param: String): String;
begin
  if DirExists('D:\') then
    Result := 'D:\Program Files\HarmonyLink'
  else
    Result := 'C:\Program Files\HarmonyLink';
end;




