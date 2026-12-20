#define MyAppName "OnyxBeam"
#define MyAppExeName "OnyxBeam.exe"

[Setup]
AppId={{C4320B3C-7AF9-4A5F-AF8D-1C6B4BD1A9EF}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=OnyxBeam
DefaultDirName={localappdata}\Programs\OnyxBeam
DefaultGroupName=OnyxBeam
UninstallDisplayName=OnyxBeam {#MyAppVersion}
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupIconFile=..\src\OnyxBeam.WinUI\Assets\OnyxBeam.ico
OutputBaseFilename=OnyxBeam-v{#MyAppVersion}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"

[Files]
Source: "..\dist\OnyxBeam-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\OnyxBeam"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\OnyxBeam"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch OnyxBeam"; Flags: postinstall nowait skipifsilent
