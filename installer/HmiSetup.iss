; ============================================================================
;  HMI 人机界面 安装程序（Inno Setup 6）
;
;  打包内容：Hmi.Studio 设计器 + Hmi.Runtime 触摸屏运行时（各自自包含 .NET 8，
;           目标机无需安装任何 .NET 运行时）。安装时可按组件勾选。
;
;  编译：installer\build-installer.ps1 会先 dotnet publish 到 artifacts\publish，
;        再调用 ISCC.exe /DMyAppVersion=<版本> 编译本脚本。单独编译会因缺少
;        artifacts\publish\studio|runtime 而报“Source file does not exist”。
;
;  现场说明：
;   - 触摸屏只装运行时：安装类型选「仅运行时」，或自定义里取消「HMI Studio 设计器」。
;   - 数据/日志写入程序目录（Runtime\Logs、Runtime\Data\RuntimeData）。「所有用户」
;     安装到 Program Files 时，安装程序会给这些目录放开 Users 修改权限；「仅当前用户」
;     装到 %LOCALAPPDATA%\Programs 则本来就可写。
;   - Runtime 不带工程参数启动会弹工程选择框；固定某个工程时，手工把快捷方式目标改成
;     "...\Runtime\Hmi.Runtime.exe" -p "D:\Projects\xxx.hproj"（本安装包不创建开机自启）。
;   - 卸载保留 Runtime\Data（报警历史/采样数据），只删除日志目录。
; ============================================================================

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef KeepSymbols
  #define FileExcludes "*.pdb,*.xml,*.lib,*.exp"
#else
  #define FileExcludes "*.xml,*.lib,*.exp"
#endif

#define MyAppName "HMI 人机界面"
#define MyAppPublisher "SHTC"
#define MyAppId "{{5E1B0C3A-8A44-4B7E-9C21-7D2F4E6A8B90}"
#define StudioExe "Hmi.Studio.exe"
#define RuntimeExe "Hmi.Runtime.exe"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} 安装程序
VersionInfoProductName={#MyAppName}
VersionInfoVersion={#MyAppVersion}

; 默认目录随安装模式解析：所有用户 -> Program Files，仅当前用户 -> %LOCALAPPDATA%\Programs
DefaultDirName={autopf}\HMI
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes

; 首屏让用户选择「为所有用户安装 / 仅为我安装」，安装目录页仍可手工修改
PrivilegesRequiredOverridesAllowed=dialog commandline

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041

Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic

SetupIconFile=..\Hmi.Studio\Assets\AppIcon.ico
UninstallDisplayIcon={app}\HmiStudio.ico
OutputDir=..\artifacts\installer
OutputBaseFilename=HMI-Setup-{#MyAppVersion}

; 升级安装时请求关闭正在运行的程序，但不要装完自动把 Kiosk 拉起来
CloseApplications=yes
RestartApplications=no
SetupLogging=yes

[Languages]
Name: "chs"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Types]
Name: "full"; Description: "完整安装（设计器 + 运行时）"
Name: "runtime"; Description: "仅触摸屏运行时"
Name: "custom"; Description: "自定义安装"; Flags: iscustom

[Components]
Name: "studio"; Description: "HMI Studio 设计器（工程编辑、画面设计）"; Types: full custom
Name: "runtime"; Description: "HMI Runtime 触摸屏运行时（现场运行）"; Types: full runtime custom

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; 两份独立的自包含发布，组件与目录一一对应
Source: "..\artifacts\publish\studio\*"; DestDir: "{app}\Studio"; Components: studio; \
    Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "{#FileExcludes}"
Source: "..\artifacts\publish\runtime\*"; DestDir: "{app}\Runtime"; Components: runtime; \
    Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "{#FileExcludes}"
Source: "..\Hmi.Studio\Assets\AppIcon.ico"; DestDir: "{app}"; DestName: "HmiStudio.ico"; Flags: ignoreversion

[Dirs]
; 运行期会在程序目录下创建日志与数据库；「所有用户」安装到 Program Files 时必须放权，
; 否则 SQLite / NLog 写入静默失败（表现为没有报警历史、没有日志）
Name: "{app}\Studio\Logs"; Components: studio; Permissions: users-modify; Check: IsAdminInstallMode
Name: "{app}\Runtime\Logs"; Components: runtime; Permissions: users-modify; Check: IsAdminInstallMode
Name: "{app}\Runtime\Data"; Components: runtime; Permissions: users-modify; Check: IsAdminInstallMode

[Icons]
Name: "{group}\HMI Studio 设计器"; Filename: "{app}\Studio\{#StudioExe}"; Components: studio; IconFilename: "{app}\HmiStudio.ico"
Name: "{group}\HMI Runtime 运行时"; Filename: "{app}\Runtime\{#RuntimeExe}"; Components: runtime; IconFilename: "{app}\HmiStudio.ico"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\HMI Studio"; Filename: "{app}\Studio\{#StudioExe}"; Components: studio; Tasks: desktopicon; IconFilename: "{app}\HmiStudio.ico"
Name: "{autodesktop}\HMI Runtime"; Filename: "{app}\Runtime\{#RuntimeExe}"; Components: runtime; Tasks: desktopicon; IconFilename: "{app}\HmiStudio.ico"

[Run]
Filename: "{app}\Studio\{#StudioExe}"; Description: "启动 HMI Studio 设计器"; Components: studio; \
    Flags: nowait postinstall skipifsilent
Filename: "{app}\Runtime\{#RuntimeExe}"; Description: "启动 HMI Runtime 运行时"; Components: runtime; \
    Flags: nowait postinstall skipifsilent unchecked

[UninstallDelete]
; 只清理日志；Runtime\Data 内的报警历史与采样数据保留
Type: filesandordirs; Name: "{app}\Studio\Logs"
Type: filesandordirs; Name: "{app}\Runtime\Logs"
