#ifndef MyAppVersion
  #define MyAppVersion "0.4.0"
#endif

[Setup]
AppId={{8E9D5C42-4B7A-4F62-9F22-5A6C1B2D7E31}
AppName=Windows 灵动岛 (Dynamic Island)
AppVersion={#MyAppVersion}
AppPublisher=DynamicIsland
AppMutex=Global\WindowsDynamicIsland_SingleInstance_Mutex
CloseApplications=force
CloseApplicationsFilter=DynamicIsland.exe
DefaultDirName={autopf}\WindowsDynamicIsland
DefaultGroupName=Windows 灵动岛
AllowNoIcons=yes
OutputDir=..\dist-installer
OutputBaseFilename=DynamicIsland-Setup-v{#MyAppVersion}
SetupIconFile=..\Assets\icon.ico
UninstallDisplayIcon={app}\DynamicIsland.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式 (Create a desktop shortcut)"; GroupDescription: "附加选项:"
Name: "autostart"; Description: "开机自动启动 Windows 灵动岛 (Launch on Windows startup)"; GroupDescription: "附加选项:"

[Files]
Source: "..\publish\DynamicIsland.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Windows 灵动岛"; Filename: "{app}\DynamicIsland.exe"
Name: "{group}\卸载 Windows 灵动岛"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Windows 灵动岛"; Filename: "{app}\DynamicIsland.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WindowsDynamicIsland"; ValueData: """{app}\DynamicIsland.exe"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\DynamicIsland.exe"; Description: "立即运行 Windows 灵动岛"; Flags: nowait postinstall skipifsilent
