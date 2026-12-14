; PadForge installer (Inno Setup 6).
; Build with:  powershell -ExecutionPolicy Bypass -File build.ps1
; The app is published self-contained (no .NET runtime needed on the target PC).

#define AppName "PadForge"
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define AppPublisher "PadForge contributors"
#define AppExe "PadForge.exe"
#define ViGEmSetup "ViGEmBus_1.22.0_x64_x86_arm64.exe"

[Setup]
AppId={{B6C1E7A4-5F3D-4E8B-9C2A-7D1F0E6A4B21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion} TEST-VERSION
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/Vanta-Software/PadForge
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\artifacts
OutputBaseFilename=PadForge-{#AppVersion}-setup-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Administrator rights: needed to install in Program Files and to install the ViGEmBus driver.
PrivilegesRequired=admin
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\src\PadForge.App\Assets\padforge.ico
CloseApplications=yes
; The only per-user entry is the "start with Windows" value, removed at uninstall (see [Registry]).
UsedUserAreasWarning=no

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "vigembus"; Description: "Installer le pilote de manette virtuelle ViGEmBus 1.22.0 (gratuit, signé, BSD-3-Clause) – requis pour clavier/souris → manette"; Check: not ViGEmBusInstalled

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "redist\{#ViGEmSetup}"; DestDir: "{app}\redist"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Registry]
; "Start with Windows" is written by PadForge itself, when the user turns it on.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "PadForge"; Flags: dontcreatekey uninsdeletevalue

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Autotest PadForge"; Filename: "{app}\PadForge.SelfTest.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; Official, Authenticode-signed ViGEmBus installer, run with its own wizard (the user accepts its licence).
Filename: "{app}\redist\{#ViGEmSetup}"; StatusMsg: "Installation du pilote ViGEmBus…"; Tasks: vigembus; Flags: waituntilterminated
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser
// Automatic update (silent install started by PadForge): restart the app once the files are replaced.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: WizardSilent

[Code]
function ViGEmBusInstalled(): Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\ViGEmBus');
end;

// Note: uninstalling PadForge leaves the ViGEmBus and HidHide drivers installed on purpose (other tools may
// use them). Remove them from "Settings > Apps" ("ViGEm Bus Driver", "HidHide") if no longer needed.
// HidHide is never installed by this setup: the user starts its installer from PadForge ("Jeux" panel).
