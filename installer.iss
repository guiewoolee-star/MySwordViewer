#define MyAppName "MySword Viewer"
#define MyAppVersion "3.0"
#define MyAppExeName "MySwordViewer.exe"

[Setup]
AppId={{8F4C2A7E-1B3D-4F5A-9C6E-2A7D8B1E4F3C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
DefaultDirName={localappdata}\Programs\MySwordViewer
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=C:\Users\Guiewoo\Downloads\MySwordViewer\installer
OutputBaseFilename=MySwordViewer-Setup-3.0
SetupIconFile=
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
CloseApplications=yes
DisableProgramGroupPage=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Create a &desktop shortcut"

[Files]
Source: "publish-single\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion; Excludes: "installer\*, *.WebView2\*"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Classes\MySwordViewer.File"; ValueType: string; ValueData: "MySword Module"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\MySwordViewer.File"; ValueType: string; ValueName: "ApplicationCompany"; ValueData: "MySwordViewer"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\MySwordViewer.File\DefaultIcon"; ValueType: string; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\MySwordViewer.File\shell\open\command"; ValueType: string; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\.mybible"; ValueType: string; ValueData: "MySwordViewer.File"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.bbl.mybible"; ValueType: string; ValueData: "MySwordViewer.File"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.cmt.mybible"; ValueType: string; ValueData: "MySwordViewer.File"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.dct.mybible"; ValueType: string; ValueData: "MySwordViewer.File"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.bok.mybible"; ValueType: string; ValueData: "MySwordViewer.File"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.jor.mybible"; ValueType: string; ValueData: "MySwordViewer.File"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.map.mybible"; ValueType: string; ValueData: "MySwordViewer.File"; Flags: uninsdeletevalue
