#define MyAppName "MicroCRM Bridge"
#define MyAppVersion "1.0.0-rc4"
#define MyAppPublisher "MicroCRM Bridge"
#define MyAppExeName "MicroCRM.Bridge.exe"

[Setup]
AppId={{A4D7B5A2-1C6E-4C6C-9C18-0D45D80B7A10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\MicroCRM Bridge
DefaultGroupName=MicroCRM Bridge
OutputDir=..\artifacts\installer
OutputBaseFilename=MicroCRM-Bridge-Setup-{#MyAppVersion}
ArchitecturesInstallIn64BitMode=x64
ArchitecturesAllowed=x64
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#MyAppExeName}
CloseApplications=yes
RestartApplications=no
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "..\publish\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\MicroCRM Bridge"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\MicroCRM Bridge"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные значки:"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Запустить MicroCRM Bridge"; Flags: postinstall nowait skipifsilent
