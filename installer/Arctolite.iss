; Optional classic installer (Inno Setup 6, run on Windows: iscc installer\Arctolite.iss).
; Arctolite.exe also installs itself per-user on first run, so this is only needed for managed deployment.
; It installs into the same folder Arctolite Launch (up to 2.5) used; the first start of Arctolite.exe then moves
; pins, links and file types from the old ArctoliteLaunch.exe over and removes it.
#define AppVersion "3.22.2"
[Setup]
AppId={{6B0C2C3E-4A8B-4C55-9E1F-1A3D2B6C7F10}
AppName=Arctolite
AppVersion={#AppVersion}
AppPublisher=Arctolite
DefaultDirName={localappdata}\Programs\ArctoliteLaunch
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible arm64
ArchitecturesInstallIn64BitMode=x64compatible arm64
OutputBaseFilename=Arctolite-Setup-{#AppVersion}
SetupIconFile=..\assets\Arctolite.ico
UninstallDisplayIcon={app}\Arctolite.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"
Name: "startup"; Description: "Start Arctolite when I sign in"

[Files]
Source: "..\dist\arctolite-win-x64\Arctolite.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: not IsArm64
Source: "..\dist\arctolite-win-arm64\Arctolite.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: IsArm64

[InstallDelete]
; The shortcuts Arctolite Launch (up to 2.5) had; the new ones are called "Arctolite".
Type: files; Name: "{userprograms}\Arctolite Launch.lnk"
Type: files; Name: "{userdesktop}\Arctolite Launch.lnk"

[Icons]
Name: "{userprograms}\Arctolite"; Filename: "{app}\Arctolite.exe"
Name: "{userdesktop}\Arctolite"; Filename: "{app}\Arctolite.exe"; Tasks: desktopicon

[Registry]
; The value keeps the id "ArctoliteLaunch" (the same entry earlier versions used).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "ArctoliteLaunch"; ValueData: """{app}\Arctolite.exe"" --startup"; Tasks: startup; Flags: uninsdeletevalue

[Run]
; runasoriginaluser: even if setup itself was run elevated, Arctolite opens with normal rights, so nothing it downloads
; (llama.cpp, models) is written by an elevated process.
Filename: "{app}\Arctolite.exe"; Parameters: "--show"; Description: "Open Arctolite"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\Arctolite.exe"; Parameters: "--exit"; Flags: runhidden; RunOnceId: "StopArctolite"
