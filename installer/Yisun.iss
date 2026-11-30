; 一瞬 Yisun 安装包脚本（Inno Setup 6）
; 用法：ISCC.exe Yisun.iss /DAppVersion=2.4.0
; 产物：..\dist\Yisun-Setup-v<版本>.exe
;
; 依赖：..\dist\publish\ 下是 dotnet publish 的输出（由 tools/build-release.ps1 生成）

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

#define AppName "一瞬 Yisun"
#define AppNameCN "一瞬"
#define AppExe "Yisun.exe"
#define AppPublisher "一瞬 Yisun"
#define AppUrl "https://github.com/"
#define AppId "{{8F3A2C1E-6B4D-4E7A-9C15-2D7B5A0E4F31}"

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}
DefaultDirName={autopf}\Yisun
DefaultGroupName={#AppNameCN}
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=..\dist
OutputBaseFilename=Yisun-Setup-v{#AppVersion}
SetupIconFile=..\wpf\LaunchDeck.App\Assets\app.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 按用户安装（不弹 UAC）：{autopf} 在 lowest 下解析为 %LOCALAPPDATA%\Programs，
; 与程序自身的 HKCU\Run 自启、%APPDATA%\Yisun 用户数据口径一致，避免「以管理员装、却给管理员写 HKCU」的错位
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
DisableWelcomePage=no
; 升级时若程序正在运行，先请用户关闭（避免覆盖 exe 失败）
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加图标："; Flags: unchecked
Name: "autostart"; Description: "开机自动启动一瞬（登录后静默驻留托盘，不弹窗）"; GroupDescription: "可选设置："; Flags: unchecked

[Files]
Source: "..\dist\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,*.xml,*.log"

[Icons]
Name: "{group}\{#AppNameCN}"; Filename: "{app}\{#AppExe}"
Name: "{group}\卸载 {#AppNameCN}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppNameCN}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; P5：开机自启写 HKCU\Run（与程序内「开机自启」开关同一个值名，不会重复）
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Yisun"; ValueData: """{app}\{#AppExe}"" --autostart"; Flags: uninsdeletevalue; Tasks: autostart
; 顺便清掉旧版本（LaunchDeck）留下的自启项，指向已不存在的 exe 只会在开机时报错
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "LaunchDeck"; Flags: deletevalue uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "立即运行 {#AppNameCN}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; 只删程序目录内的运行期残留；用户数据在 %APPDATA%\Yisun，由卸载时的询问决定是否删除
Type: filesandordirs; Name: "{app}\logs"

[Code]
const
  DotnetDownloadUrl = 'https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0';

{ .NET 8 桌面运行时是否已安装：桌面运行时固定装在 Program Files\dotnet（64 位） }
function HasNet8DesktopRuntime(): Boolean;
var
  FindRec: TFindRec;
  Base: String;
begin
  Result := False;
  if IsWin64 then
    Base := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App')
  else
    Base := ExpandConstant('{commonpf}\dotnet\shared\Microsoft.WindowsDesktop.App');

  if FindFirst(Base + '\8.*', FindRec) then
  begin
    Result := True;
    FindClose(FindRec);
  end;
end;

procedure OpenDotnetDownloadPage();
var
  ErrCode: Integer;
begin
  ShellExec('open', DotnetDownloadUrl, '', '', SW_SHOWNORMAL, ewNoWait, ErrCode);
end;

{ 4.4 验收 N5：缺运行时时引导，不硬挡安装（用户可先装完再补运行时） }
function InitializeSetup(): Boolean;
begin
  Result := True;
  if HasNet8DesktopRuntime() then
    Exit;

  if MsgBox('未检测到 .NET 8 桌面运行时（.NET Desktop Runtime 8.x）。'
    + #13#10#13#10
    + '一瞬基于 .NET 8 构建，缺少该运行时将无法启动。'
    + #13#10
    + '是否现在打开微软官方下载页？安装完再回来运行一瞬即可，本安装可以继续。',
    mbConfirmation, MB_YESNO) = IDYES then
    OpenDotnetDownloadPage();
end;

{ P6/N6：卸载收尾
  · 先清自启项：这个值可能是安装时勾选写的，也可能是程序里「开机自启」开关运行时写的，
    后者不会被 uninsdeletevalue 覆盖，必须无条件删（否则留下指向已删除 exe 的启动项）
  · 再问是否删用户配置，默认保留 }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Yisun');
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'LaunchDeck');
    Exit;
  end;

  if CurUninstallStep <> usPostUninstall then
    Exit;
  if UninstallSilent then
    Exit;   { 静默卸载一律保留配置，绝不静默删用户数据 }

  DataDir := ExpandConstant('{userappdata}\Yisun');
  if not DirExists(DataDir) then
    Exit;

  if MsgBox('是否同时删除用户配置？' + #13#10#13#10
    + '包含：布局、文件夹、隐藏清单、设置、图标缓存' + #13#10
    + '位置：' + DataDir + #13#10#13#10
    + '选择「否」将保留配置，重新安装后可继续使用。',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    DelTree(DataDir, True, True, True);
end;
