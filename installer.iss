#define AppName "NEXUS: FRONTLINES"
#define AppVersion "0.3.0"
[Setup]
AppId={{A4F07D9A-0C4C-4D93-A1C7-5E74B88D9D51}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={autopf}\NEXUS FRONTLINES
DefaultGroupName={#AppName}
OutputDir=dist
OutputBaseFilename=NEXUS-FRONTLINES-{#AppVersion}-setup-x64
ArchitecturesInstallIn64BitMode=x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\NEXUS: FRONTLINES"; Filename: "{app}\NEXUS FRONTLINES.exe"
Name: "{autodesktop}\NEXUS: FRONTLINES"; Filename: "{app}\NEXUS FRONTLINES.exe"
[Run]
Filename: "{app}\NEXUS FRONTLINES.exe"; Description: "Запустить NEXUS: FRONTLINES"; Flags: postinstall nowait skipifsilent