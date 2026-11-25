#ifndef AppVersion
#define AppVersion "1.0.0"
#endif
[Setup]
AppId={{F107EC30-0D63-49BC-BD1F-42698C097172}
AppName=F1ower
AppVersion={#AppVersion}
AppPublisher=F1ower
DefaultDirName={localappdata}\Programs\F1ower
DefaultGroupName=F1ower
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts
OutputBaseFilename=F1ower-Setup-{#AppVersion}
SetupIconFile=..\assets\F1ower.ico
UninstallDisplayIcon={app}\F1ower.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
[Languages]
Name: "chinesesimp"; MessagesFile: "compiler:Default.isl"
[LangOptions]
LanguageName=简体中文
LanguageID=$0804
DialogFontName=Microsoft YaHei UI
DialogFontSize=9
[Messages]
SetupAppTitle=安装
SetupWindowTitle=安装 - %1
ButtonBack=< 上一步(&B)
ButtonNext=下一步(&N) >
ButtonInstall=安装(&I)
ButtonCancel=取消
ButtonFinish=完成(&F)
ButtonBrowse=浏览(&B)...
ButtonWizardBrowse=浏览(&B)...
ClickNext=点击“下一步”继续，或点击“取消”退出。
WelcomeLabel1=欢迎使用 [name] 安装向导
WelcomeLabel2=即将在电脑上安装 [name/ver]。%n%n建议先关闭正在运行的 F1ower。
WizardSelectDir=选择安装位置
SelectDirDesc=您想将 [name] 安装到哪里？
SelectDirLabel3=将把 [name] 安装到以下文件夹。
SelectDirBrowseLabel=点击“下一步”继续；如需其他位置，请点击“浏览”。
WizardSelectTasks=选择附加任务
SelectTasksDesc=需要执行哪些附加任务？
SelectTasksLabel2=请选择要添加的快捷方式，然后点击“下一步”。
WizardReady=准备安装
ReadyLabel1=现在可以开始安装 [name]。
ReadyLabel2a=点击“安装”继续，或点击“上一步”检查设置。
WizardInstalling=正在安装
FinishedHeadingLabel=[name] 安装完成
FinishedLabel=已安装 [name]。可通过开始菜单或桌面快捷方式启动。
ConfirmUninstall=确定要卸载 %1 吗？%n%n个人收藏、听歌记录和下载文件会保留。
UninstallStatusLabel=正在从电脑移除 %1，请稍候。
UninstalledAll=%1 已成功卸载，个人数据已保留。
WizardUninstalling=正在卸载
[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："; Flags: unchecked
[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\F1ower"; Filename: "{app}\F1ower.exe"
Name: "{autodesktop}\F1ower"; Filename: "{app}\F1ower.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\F1ower.exe"; Description: "启动 F1ower"; Flags: nowait postinstall skipifsilent
