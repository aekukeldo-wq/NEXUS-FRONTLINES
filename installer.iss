#define AppName "NEXUS: FRONTLINES"
#ifndef AppVersion
  #define AppVersion "0.3.0"
#endif
#define ShortcutName "NEXUS FRONTLINES"

[Setup]
AppId={{A4F07D9A-0C4C-4D93-A1C7-5E74B88D9D51}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=NEXUS FRONTLINES
DefaultDirName={autopf}\NEXUS FRONTLINES
DefaultGroupName={#ShortcutName}
OutputDir=dist
OutputBaseFilename=NEXUS-FRONTLINES-{#AppVersion}-setup-x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=lowest
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
Uninstallable=yes
UninstallDisplayIcon={app}\NEXUS FRONTLINES.exe
SetupLogging=yes

[Files]
Source: "publish\NEXUS FRONTLINES.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#ShortcutName}"; Filename: "{app}\NEXUS FRONTLINES.exe"
Name: "{autodesktop}\{#ShortcutName}"; Filename: "{app}\NEXUS FRONTLINES.exe"

[Run]
Filename: "{app}\NEXUS FRONTLINES.exe"; Description: "Запустить NEXUS: FRONTLINES"; Flags: postinstall nowait skipifsilent