#ifndef MyAppVersion
  #define MyAppVersion "3.0.0"
#endif

[Setup]
AppId={{8E9D5C42-4B7A-4F62-9F22-5A6C1B2D7E31}
AppName=Pillux
AppVersion={#MyAppVersion}
AppPublisher=Pillux
CloseApplications=force
CloseApplicationsFilter=Pillux.exe,DynamicIsland.exe
DefaultDirName={autopf}\Pillux
DefaultGroupName=Pillux
AllowNoIcons=yes
OutputDir=..\dist-installer
OutputBaseFilename=Pillux-Setup-v{#MyAppVersion}
SetupIconFile=..\Assets\icon.ico
UninstallDisplayIcon={app}\Pillux.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "chinesesimp"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupAppTitle=安装 - Pillux
SetupWindowTitle=安装 - %1
ButtonBack=< 上一步(&B)
ButtonNext=下一步(&N) >
ButtonInstall=安装(&I)
ButtonFinish=完成(&F)
ButtonCancel=取消
ButtonBrowse=浏览(&R)...
ButtonYes=是(&Y)
ButtonNo=否(&N)
ButtonOK=确定
WelcomeLabel1=欢迎使用 [name] 安装向导
WelcomeLabel2=即将安装 [name/ver] 到您的电脑。%n%nPillux 是一款原生 Windows 桌面光影胶囊效率工具。若当前已运行旧版本，安装程序将自动为您平滑关闭升级。
ClickNext=点击“下一步”继续，或点击“取消”退出安装。
WizardSelectDir=选择目标位置
SelectDirDesc=您想将 [name] 安装在哪里？
SelectDirLabel3=安装程序将把 [name] 安装到以下文件夹中。
SelectDirBrowseLabel=点击“下一步”继续。如果您想选择其他文件夹，请点击“浏览”。
WizardSelectTasks=选择附加任务
SelectTasksDesc=您想要执行哪些附加任务？
SelectTasksLabel2=选择在安装 [name] 时希望执行的附加任务，然后点击“下一步”。
WizardReady=准备安装
ReadyLabel1=安装程序现已准备就绪，即将开始将 [name] 安装到您的电脑中。
ReadyLabel2a=点击“安装”继续，或点击“上一步”查看或更改设置。
WizardInstalling=正在安装
InstallingLabel=正在安装 [name]，请稍候...
FinishedHeadingLabel=[name] 安装向导已完成
FinishedLabelNoIcons=安装程序已在您的电脑中安装了 [name]。
FinishedLabel=安装程序已在您的电脑中安装了 [name]。您可以通过桌面或开始菜单快捷方式启动它。
ClickFinish=点击“完成”退出安装向导。
ExitSetupTitle=退出安装
ExitSetupMessage=安装尚未完成。如果现在退出，程序将不会被安装。%n%n确定要退出安装吗？

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加选项:"
Name: "autostart"; Description: "开机自动启动 Pillux"; GroupDescription: "附加选项:"

[Files]
Source: "..\publish\Pillux.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Pillux"; Filename: "{app}\Pillux.exe"
Name: "{group}\卸载 Pillux"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Pillux"; Filename: "{app}\Pillux.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Pillux"; ValueData: """{app}\Pillux.exe"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\Pillux.exe"; Description: "立即运行 Pillux"; Flags: nowait postinstall skipifsilent

[Code]
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  // 安装前静默关闭正在运行的旧版进程，无需手动停止也不再弹拦截提示框
  Exec('taskkill.exe', '/F /IM Pillux.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/F /IM DynamicIsland.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := True;
end;
