#define AppVersion "0.2.1"
#define AppName "FiosLivetube-NCMtoFB"
#define AppPublisher "Fio"
#define AppURL "https://github.com/fiocadny/FiosLivetube-NCMtoFB"

[Setup]
#ifdef TEST_BUILD
AppId={{082F780B-5CD9-4E18-9031-37751275985F}
OutputBaseFilename=FiosLivetube-NCMtoFB-{#AppVersion}-setup-test
#else
AppId={{AE3CE9F8-0DC4-49F1-AECB-6A7A965F697B}
OutputBaseFilename=FiosLivetube-NCMtoFB-{#AppVersion}-setup
#endif
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases
AppCopyright=Copyright (C) 2026 Fio and contributors
DefaultDirName={commonpf64}\FiosLivetube-NCMtoFB
DefaultGroupName=FiosLivetube-NCMtoFB
DisableDirPage=yes
DisableProgramGroupPage=yes
#ifdef TEST_BUILD
PrivilegesRequired=lowest
#else
PrivilegesRequired=admin
#endif
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
CloseApplications=force
RestartApplications=yes
Uninstallable=yes
CreateUninstallRegKey=yes
UninstallDisplayName={#AppName} {#AppVersion}
UninstallDisplayIcon={uninstallexe}
VersionInfoVersion={#AppVersion}.0
VersionInfoProductVersion={#AppVersion}.0
VersionInfoCompany={#AppPublisher}
VersionInfoDescription=网易云音乐到 foobar2000 音频桥接安装器
VersionInfoProductName={#AppName}
OutputDir=..\dist
LicenseFile=..\LICENSE
InfoAfterFile=README-installer.md

[Languages]
Name: "chinesesimp"; MessagesFile: "build\ChineseSimplified.isl"

[Files]
Source: "build\payload\BetterNCMII.dll"; DestDir: "{app}\payload"; Flags: ignoreversion
Source: "build\payload\FiosLivetube-NCMtoFB-{#AppVersion}.plugin"; DestDir: "{app}\payload"; Flags: ignoreversion
Source: "build\payload\main.js"; DestDir: "{app}\payload"; DestName: "plugin-main.js"; Flags: ignoreversion
Source: "build\payload\manifest.json"; DestDir: "{app}\payload"; DestName: "plugin-manifest.json"; Flags: ignoreversion
Source: "build\payload\plugin.path.meta"; DestDir: "{app}\payload"; Flags: ignoreversion
Source: "build\payload\foo_ncm_pcm_bridge.dll"; DestDir: "{app}\payload"; Flags: ignoreversion
Source: "build\payload\VC_redist.x64.exe"; DestDir: "{app}\payload"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "README-installer.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "payload-ready.txt"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: DeployExternalFiles

[Icons]
Name: "{group}\项目说明"; Filename: "{app}\README.md"
Name: "{group}\安全卸载 FiosLivetube-NCMtoFB"; Filename: "{uninstallexe}"

[Code]
const
  { VS_VERSION_INFO stores each component as a 16-bit word. NetEase's public
    build 205386 is therefore exposed by GetVersionNumbersString as 8778. }
  RequiredNcmVersion = '3.1.38.8778';
  RequiredNcmDisplayVersion = '3.1.38.205386';
  RequiredFoobarVersion = '2.25.10.0';
  FileRecordCount = 6;

var
  NcmExe: String;
  NcmRoot: String;
  FoobarExe: String;
  FoobarRoot: String;
  FoobarProfileRoot: String;
  BetterNcmDataRoot: String;
  NcmVersion: String;
  FoobarVersion: String;
  NcmVersionCompatible: Boolean;
  FoobarVersionCompatible: Boolean;
  HostVersionsCompatible: Boolean;
  UnsupportedConsentByParameter: Boolean;
  StatePath: String;
  BackupRoot: String;
  DetectionPage: TOutputMsgMemoWizardPage;
  CompatibilityRiskPage: TInputOptionWizardPage;
  ExternalDeploymentDone: Boolean;
  UninstallTestMode: Boolean;
  VcRuntimeRestartRequired: Boolean;

function IsTestMode: Boolean;
begin
  #ifdef TEST_BUILD
  Result := CompareText(ExpandConstant('{param:ALLOWTESTMODE|0}'), '1') = 0;
  #else
  Result := False;
  #endif
end;

function NormalizeExeCandidate(const Candidate, ExeName: String): String;
begin
  Result := '';
  if Candidate = '' then
    Exit;

  if FileExists(Candidate) then
  begin
    if CompareText(ExtractFileName(Candidate), ExeName) = 0 then
      Result := ExpandFileName(Candidate);
    Exit;
  end;

  if FileExists(AddBackslash(Candidate) + ExeName) then
    Result := ExpandFileName(AddBackslash(Candidate) + ExeName);
end;

function FindRegisteredExe(const ExeName: String): String;
var
  Candidate: String;
  Key: String;
begin
  Result := '';
  Key := 'Software\Microsoft\Windows\CurrentVersion\App Paths\' + ExeName;

  if RegQueryStringValue(HKEY_LOCAL_MACHINE_64, Key, '', Candidate) then
    Result := NormalizeExeCandidate(Candidate, ExeName);
  if Result <> '' then
    Exit;

  if RegQueryStringValue(HKEY_LOCAL_MACHINE_32, Key, '', Candidate) then
    Result := NormalizeExeCandidate(Candidate, ExeName);
  if Result <> '' then
    Exit;

  if RegQueryStringValue(HKEY_CURRENT_USER_64, Key, '', Candidate) then
    Result := NormalizeExeCandidate(Candidate, ExeName);
  if Result <> '' then
    Exit;

  if RegQueryStringValue(HKEY_CURRENT_USER_32, Key, '', Candidate) then
    Result := NormalizeExeCandidate(Candidate, ExeName);
end;

function LocateNcmExe: String;
var
  OverridePath: String;
begin
  Result := '';
  if IsTestMode then
  begin
    OverridePath := ExpandConstant('{param:NCMPath|}');
    Result := NormalizeExeCandidate(OverridePath, 'cloudmusic.exe');
    if Result <> '' then
      Exit;
  end;

  Result := FindRegisteredExe('cloudmusic.exe');
  if Result <> '' then
    Exit;

  Result := NormalizeExeCandidate(ExpandConstant('{commonpf64}\NetEase\CloudMusic'), 'cloudmusic.exe');
  if Result <> '' then
    Exit;

  Result := NormalizeExeCandidate(ExpandConstant('{commonpf32}\NetEase\CloudMusic'), 'cloudmusic.exe');
end;

function LocateFoobarExe: String;
var
  OverridePath: String;
begin
  Result := '';
  if IsTestMode then
  begin
    OverridePath := ExpandConstant('{param:FoobarPath|}');
    Result := NormalizeExeCandidate(OverridePath, 'foobar2000.exe');
    if Result <> '' then
      Exit;
  end;

  Result := FindRegisteredExe('foobar2000.exe');
  if Result <> '' then
    Exit;

  Result := NormalizeExeCandidate(ExpandConstant('{commonpf64}\foobar2000'), 'foobar2000.exe');
  if Result <> '' then
    Exit;

  Result := NormalizeExeCandidate(ExpandConstant('{localappdata}\Programs\foobar2000'), 'foobar2000.exe');
end;

function DetectFoobarProfileRoot: String;
var
  OverridePath: String;
begin
  if IsTestMode then
  begin
    OverridePath := ExpandConstant('{param:FoobarProfilePath|}');
    if OverridePath <> '' then
    begin
      Result := ExpandFileName(OverridePath);
      Exit;
    end;
  end;

  if FileExists(AddBackslash(FoobarRoot) + 'portable_mode_enabled') then
  begin
    Result := AddBackslash(FoobarRoot) + 'profile';
    Exit;
  end;

  Result := ExpandConstant('{userappdata}\foobar2000-v2');
end;

function DetectBetterNcmDataRoot: String;
var
  OverridePath: String;
begin
  if IsTestMode then
  begin
    OverridePath := ExpandConstant('{param:BetterNCMDataPath|}');
    if OverridePath <> '' then
    begin
      Result := ExpandFileName(OverridePath);
      Exit;
    end;
  end;
  Result := 'C:\betterncm';
end;

function CheckHostVersion(const Path, RequiredVersion: String;
  var ActualVersion: String): Boolean;
begin
  ActualVersion := '';
  Result := GetVersionNumbersString(Path, ActualVersion);
  if not Result then
  begin
    ActualVersion := '无法读取版本资源';
    Exit;
  end;

  Result := CompareText(ActualVersion, RequiredVersion) = 0;
end;

function DetectAndValidateHosts: Boolean;
begin
  Result := False;
  NcmExe := LocateNcmExe;
  if NcmExe = '' then
  begin
    SuppressibleMsgBox('未能定位网易云音乐 cloudmusic.exe，安装已拒绝。', mbCriticalError, MB_OK, IDOK);
    Exit;
  end;

  FoobarExe := LocateFoobarExe;
  if FoobarExe = '' then
  begin
    SuppressibleMsgBox('未能定位 foobar2000.exe，安装已拒绝。', mbCriticalError, MB_OK, IDOK);
    Exit;
  end;

  NcmVersionCompatible := CheckHostVersion(NcmExe, RequiredNcmVersion, NcmVersion);
  FoobarVersionCompatible := CheckHostVersion(FoobarExe, RequiredFoobarVersion, FoobarVersion);
  HostVersionsCompatible := NcmVersionCompatible and FoobarVersionCompatible;

  if not NcmVersionCompatible then
    Log('Unsupported NetEase Cloud Music version detected: ' + NcmVersion + ' at ' + NcmExe);
  if not FoobarVersionCompatible then
    Log('Unsupported foobar2000 version detected: ' + FoobarVersion + ' at ' + FoobarExe);

  NcmRoot := ExtractFileDir(NcmExe);
  FoobarRoot := ExtractFileDir(FoobarExe);
  FoobarProfileRoot := DetectFoobarProfileRoot;
  BetterNcmDataRoot := DetectBetterNcmDataRoot;
  Result := True;
end;

function InitializeSetup: Boolean;
begin
  ExternalDeploymentDone := False;
  UnsupportedConsentByParameter :=
    CompareText(ExpandConstant('{param:ALLOWUNSUPPORTED|0}'), '1') = 0;

  Result := IsWin64;
  if not IsWin64 then
  begin
    SuppressibleMsgBox('本项目只支持 64 位 Windows。', mbCriticalError, MB_OK, IDOK);
    Exit;
  end;

  Result := DetectAndValidateHosts;
  if not Result then
    Exit;

  if (not HostVersionsCompatible) and WizardSilent and
    (not UnsupportedConsentByParameter) then
  begin
    Log('Silent installation refused: unsupported host versions require /ALLOWUNSUPPORTED=1.');
    Result := False;
  end;
end;

procedure InitializeWizard;
var
  Summary: String;
  RiskText: String;
  PageAfterId: Integer;
  PageCaption: String;
  PageDescription: String;
begin
  PageAfterId := wpWelcome;
  if (not HostVersionsCompatible) and (not UnsupportedConsentByParameter) then
  begin
    RiskText :=
      '检测到的宿主版本：' + #13#10 +
      '网易云音乐：' + NcmVersion + #13#10 + NcmExe + #13#10#13#10 +
      'foobar2000：' + FoobarVersion + #13#10 + FoobarExe + #13#10#13#10 +
      '建议版本：' + #13#10 +
      '网易云音乐 ' + RequiredNcmDisplayVersion +
        '（文件数值版本 ' + RequiredNcmVersion + '）' + #13#10 +
      'foobar2000 ' + RequiredFoobarVersion + ' x64' + #13#10#13#10 +
      '继续安装的风险：网易云内部接口、BetterNCM 注入点和母带 DLL 哈希可能已经变化；' +
      '可能出现插件无法加载、无声、403、切歌异常或播放器不稳定。' +
      '母带处理在校验不通过时会回退，但其他兼容性问题无法保证。';
    CompatibilityRiskPage := CreateInputOptionPage(wpWelcome,
      '宿主版本未经验证', '请确认是否承担兼容性风险', RiskText, False, False);
    CompatibilityRiskPage.Add('我已阅读上述风险，仍要继续安装到检测到的版本');
    PageAfterId := CompatibilityRiskPage.ID;
  end;

  if HostVersionsCompatible then
  begin
    PageCaption := '宿主检测通过';
    PageDescription := '版本与安装位置符合已验证基线';
  end
  else
  begin
    PageCaption := '宿主检测完成（存在兼容性风险）';
    PageDescription := '安装器将按用户选择继续使用未经验证的宿主版本';
  end;

  Summary :=
    '检测到的宿主：' + #13#10#13#10 +
    '网易云音乐（文件数值版本 ' + NcmVersion + '）' + #13#10 + NcmExe + #13#10#13#10 +
    'foobar2000 ' + FoobarVersion + #13#10 + FoobarExe + #13#10#13#10 +
    'foobar2000 配置目录：' + #13#10 + FoobarProfileRoot + #13#10#13#10 +
    'BetterNCM 数据目录：' + #13#10 + BetterNcmDataRoot;
  DetectionPage := CreateOutputMsgMemoPage(PageAfterId,
    PageCaption, PageDescription,
    '安装器将把桥接依赖部署到以下位置：', Summary);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (not HostVersionsCompatible) and (not UnsupportedConsentByParameter) and
    (CurPageID = CompatibilityRiskPage.ID) and
    (not CompatibilityRiskPage.Values[0]) then
  begin
    SuppressibleMsgBox(
      '如需继续，请勾选“我已阅读上述风险”。否则请点击“取消”退出安装，' +
      '并安装建议的宿主版本。', mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

function ExternalId(Index: Integer): String;
begin
  case Index of
    1: Result := 'betterncm-loader';
    2: Result := 'bridge-plugin-package';
    3: Result := 'bridge-plugin-main';
    4: Result := 'bridge-plugin-manifest';
    5: Result := 'bridge-plugin-meta';
    6: Result := 'foobar-component';
  else
    Result := '';
  end;
end;

function ExternalDestination(Index: Integer): String;
begin
  case Index of
    1: Result := AddBackslash(NcmRoot) + 'msimg32.dll';
    2: Result := AddBackslash(BetterNcmDataRoot) + 'plugins\NCMFoobarPCMBridge.plugin';
    3: Result := AddBackslash(BetterNcmDataRoot) + 'plugins_runtime\NCMFoobarPCMBridge\main.js';
    4: Result := AddBackslash(BetterNcmDataRoot) + 'plugins_runtime\NCMFoobarPCMBridge\manifest.json';
    5: Result := AddBackslash(BetterNcmDataRoot) + 'plugins_runtime\NCMFoobarPCMBridge\.plugin.path.meta';
    6: Result := AddBackslash(FoobarProfileRoot) +
      'user-components-x64\foo_ncm_pcm_bridge\foo_ncm_pcm_bridge.dll';
  else
    Result := '';
  end;
end;

function ExternalSource(Index: Integer): String;
begin
  case Index of
    1: Result := ExpandConstant('{app}\payload\BetterNCMII.dll');
    2: Result := ExpandConstant('{app}\payload\FiosLivetube-NCMtoFB-{#AppVersion}.plugin');
    3: Result := ExpandConstant('{app}\payload\plugin-main.js');
    4: Result := ExpandConstant('{app}\payload\plugin-manifest.json');
    5: Result := ExpandConstant('{app}\payload\plugin.path.meta');
    6: Result := ExpandConstant('{app}\payload\foo_ncm_pcm_bridge.dll');
  else
    Result := '';
  end;
end;

procedure InitializeStatePaths;
begin
  StatePath := ExpandConstant('{app}\install-state.ini');
  BackupRoot := ExpandConstant('{app}\backups');
end;

function IsBundledVCRuntimeInstalled: Boolean;
var
  Installed: Cardinal;
  InstalledVersionText: String;
  BundledVersionText: String;
  InstalledVersion: Int64;
  BundledVersion: Int64;
  RuntimeKey: String;
begin
  Result := False;
  RuntimeKey := 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64';
  if not RegQueryDWordValue(HKEY_LOCAL_MACHINE_64, RuntimeKey, 'Installed', Installed) then
    Exit;
  if Installed <> 1 then
    Exit;
  if not RegQueryStringValue(HKEY_LOCAL_MACHINE_64, RuntimeKey, 'Version', InstalledVersionText) then
    Exit;
  if (Length(InstalledVersionText) > 0) and
    ((InstalledVersionText[1] = 'v') or (InstalledVersionText[1] = 'V')) then
    Delete(InstalledVersionText, 1, 1);
  if not GetVersionNumbersString(
    ExpandConstant('{app}\payload\VC_redist.x64.exe'), BundledVersionText) then
    Exit;
  if not StrToVersion(InstalledVersionText, InstalledVersion) then
    Exit;
  if not StrToVersion(BundledVersionText, BundledVersion) then
    Exit;
  Result := ComparePackedVersion(InstalledVersion, BundledVersion) >= 0;
end;

procedure EnsureVCRuntime;
var
  ResultCode: Integer;
  RuntimeInstaller: String;
begin
  if IsTestMode or IsBundledVCRuntimeInstalled then
    Exit;

  RuntimeInstaller := ExpandConstant('{app}\payload\VC_redist.x64.exe');
  if not Exec(RuntimeInstaller, '/install /passive /norestart', '', SW_SHOW,
    ewWaitUntilTerminated, ResultCode) then
    RaiseException('无法启动 Microsoft Visual C++ x64 运行库安装程序。');

  if (ResultCode = 3010) or (ResultCode = 1641) then
    VcRuntimeRestartRequired := True
  else if (ResultCode <> 0) and (ResultCode <> 1638) then
    RaiseException(Format('Microsoft Visual C++ x64 运行库安装失败（退出码 %d）。', [ResultCode]));
end;

function WriteState(const Id, Destination, Mode, Backup, InstalledHash, OriginalHash: String): Boolean;
begin
  Result :=
    SetIniString(Id, 'Destination', Destination, StatePath) and
    SetIniString(Id, 'Mode', Mode, StatePath) and
    SetIniString(Id, 'Backup', Backup, StatePath) and
    SetIniString(Id, 'InstalledHash', InstalledHash, StatePath) and
    SetIniString(Id, 'OriginalHash', OriginalHash, StatePath);
end;

function AtomicCopy(const Source, Destination, RequiredHash: String): Boolean;
var
  TempPath: String;
begin
  Result := False;
  TempPath := Destination + '.fioslivetube.tmp';
  DeleteFile(TempPath);
  if not ForceDirectories(ExtractFileDir(Destination)) then
    Exit;
  if not CopyFile(Source, TempPath, False) then
    Exit;
  if CompareText(GetSHA256OfFile(TempPath), RequiredHash) <> 0 then
  begin
    DeleteFile(TempPath);
    Exit;
  end;
  if FileExists(Destination) and (not DeleteFile(Destination)) then
  begin
    DeleteFile(TempPath);
    Exit;
  end;
  Result := RenameFile(TempPath, Destination);
  if not Result then
    DeleteFile(TempPath);
end;

function CanAdoptIdenticalFile(Index: Integer): Boolean;
begin
  { Index 1 is the shared BetterNCM loader and may belong to other plugins.
    Indexes 2..6 are this project's package, runtime and component paths. }
  Result := (Index >= 2) and (Index <= FileRecordCount);
end;

function InstallOwnedFile(Index: Integer): Boolean;
var
  Id: String;
  Source: String;
  Destination: String;
  SourceHash: String;
  DestinationHash: String;
  OriginalHash: String;
  BackupPath: String;
  Mode: String;
begin
  Result := False;
  Id := ExternalId(Index);
  Source := ExternalSource(Index);
  Destination := ExternalDestination(Index);

  if (Id = '') or (not FileExists(Source)) then
    Exit;
  SourceHash := GetSHA256OfFile(Source);

  if FileExists(Destination) then
  begin
    DestinationHash := GetSHA256OfFile(Destination);
    if CompareText(DestinationHash, SourceHash) = 0 then
    begin
      if CanAdoptIdenticalFile(Index) then
      begin
        Mode := 'adopted';
        Log('Adopted identical project file: ' + Destination);
      end
      else
      begin
        Mode := 'preserved';
        Log('Preserved identical shared file: ' + Destination);
      end;
      Result := WriteState(Id, Destination, Mode, '', SourceHash, DestinationHash);
      Exit;
    end;

    if not ForceDirectories(BackupRoot) then
      Exit;
    BackupPath := AddBackslash(BackupRoot) + Id + '.original';
    DeleteFile(BackupPath);
    if not CopyFile(Destination, BackupPath, False) then
      Exit;
    OriginalHash := GetSHA256OfFile(Destination);
    if CompareText(GetSHA256OfFile(BackupPath), OriginalHash) <> 0 then
      Exit;
    if CanAdoptIdenticalFile(Index) then
      Mode := 'adopted-replaced'
    else
      Mode := 'replaced';
  end
  else
  begin
    Mode := 'created';
    BackupPath := '';
    OriginalHash := '';
  end;

  if not WriteState(Id, Destination, Mode, BackupPath, SourceHash, OriginalHash) then
    Exit;
  if not AtomicCopy(Source, Destination, SourceHash) then
    Exit;

  Log('Installed owned file (' + Mode + '): ' + Destination);
  Result := True;
end;

function RestoreStateRecord(const Id: String): Boolean;
var
  Destination: String;
  Mode: String;
  BackupPath: String;
  InstalledHash: String;
  OriginalHash: String;
  CurrentHash: String;
  CompletedInstall: Boolean;
begin
  Result := True;
  Destination := GetIniString(Id, 'Destination', '', StatePath);
  Mode := GetIniString(Id, 'Mode', '', StatePath);
  BackupPath := GetIniString(Id, 'Backup', '', StatePath);
  InstalledHash := GetIniString(Id, 'InstalledHash', '', StatePath);
  OriginalHash := GetIniString(Id, 'OriginalHash', '', StatePath);
  CompletedInstall := CompareText(GetIniString('Meta', 'Completed', '0', StatePath), '1') = 0;

  if (Destination = '') or (Mode = '') then
    Exit;

  if CompareText(Mode, 'preserved') = 0 then
  begin
    Log('Uninstall preserves pre-existing identical file: ' + Destination);
    Exit;
  end;

  if FileExists(Destination) then
  begin
    CurrentHash := GetSHA256OfFile(Destination);
    if CompareText(CurrentHash, InstalledHash) <> 0 then
    begin
      Log('Uninstall preserves externally modified file: ' + Destination);
      Result := False;
      Exit;
    end;
  end;

  if (CompareText(Mode, 'created') = 0) or
    (CompareText(Mode, 'adopted') = 0) or
    ((CompareText(Mode, 'adopted-replaced') = 0) and CompletedInstall) then
  begin
    if FileExists(Destination) and (not DeleteFile(Destination)) then
    begin
      Result := False;
      Exit;
    end;
    if (BackupPath <> '') and FileExists(BackupPath) and (not DeleteFile(BackupPath)) then
      Result := False;
    Exit;
  end;

  if (CompareText(Mode, 'replaced') = 0) or
    (CompareText(Mode, 'adopted-replaced') = 0) then
  begin
    if (BackupPath = '') or (not FileExists(BackupPath)) then
    begin
      Result := False;
      Exit;
    end;
    if CompareText(GetSHA256OfFile(BackupPath), OriginalHash) <> 0 then
    begin
      Result := False;
      Exit;
    end;
    Result := AtomicCopy(BackupPath, Destination, OriginalHash);
    if Result then
      DeleteFile(BackupPath);
  end;
end;

function RestoreAllExternalFiles: Boolean;
var
  Index: Integer;
  RecordResult: Boolean;
begin
  Result := True;
  if not FileExists(StatePath) then
    Exit;

  for Index := FileRecordCount downto 1 do
  begin
    RecordResult := RestoreStateRecord(ExternalId(Index));
    if not RecordResult then
      Result := False;
  end;

  if Result then
  begin
    DeleteFile(StatePath);
    RemoveDir(BackupRoot);
  end;
end;

procedure RemoveEmptyExternalDirectories;
begin
  RemoveDir(AddBackslash(FoobarProfileRoot) + 'user-components-x64\foo_ncm_pcm_bridge');
  RemoveDir(AddBackslash(FoobarProfileRoot) + 'user-components-x64');
  RemoveDir(AddBackslash(BetterNcmDataRoot) + 'plugins_runtime\NCMFoobarPCMBridge');
  RemoveDir(AddBackslash(BetterNcmDataRoot) + 'plugins_runtime');
  RemoveDir(AddBackslash(BetterNcmDataRoot) + 'plugins');
  RemoveDir(BetterNcmDataRoot);
end;

procedure DeployExternalFiles;
var
  Index: Integer;
begin
  if ExternalDeploymentDone then
    Exit;
  ExternalDeploymentDone := True;
  InitializeStatePaths;
  EnsureVCRuntime;

  if FileExists(StatePath) and (not RestoreAllExternalFiles) then
    RaiseException('无法安全恢复上一版本的外部文件；安装已停止，备份仍保留在 ' + BackupRoot);

  SetIniString('Meta', 'Version', '{#AppVersion}', StatePath);
  SetIniString('Meta', 'NcmExe', NcmExe, StatePath);
  SetIniString('Meta', 'FoobarExe', FoobarExe, StatePath);
  SetIniString('Meta', 'FoobarProfileRoot', FoobarProfileRoot, StatePath);
  SetIniString('Meta', 'BetterNcmDataRoot', BetterNcmDataRoot, StatePath);
  SetIniBool('Meta', 'TestMode', IsTestMode, StatePath);

  try
    for Index := 1 to FileRecordCount do
      if not InstallOwnedFile(Index) then
        RaiseException('无法安全安装文件：' + ExternalDestination(Index));
    if not SetIniString('Meta', 'Completed', '1', StatePath) then
      RaiseException('无法完成项目文件接管记录。');
  except
    RestoreAllExternalFiles;
    RemoveEmptyExternalDirectories;
    RaiseException(GetExceptionMessage);
  end;
end;

function NeedRestart: Boolean;
begin
  Result := VcRuntimeRestartRequired;
end;

procedure RegisterExtraCloseApplicationsResources;
begin
  RegisterExtraCloseApplicationsResource(False, NcmExe);
  RegisterExtraCloseApplicationsResource(False, FoobarExe);
  RegisterExtraCloseApplicationsResource(False, ExternalDestination(1));
  RegisterExtraCloseApplicationsResource(False, ExternalDestination(6));
end;

procedure CloseHostApplications;
var
  ResultCode: Integer;
begin
  if UninstallTestMode then
    Exit;

  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM cloudmusic.exe /T', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM foobar2000.exe /T', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode);
  Sleep(1200);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM cloudmusic.exe /T', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM foobar2000.exe /T', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode);
  Sleep(800);
end;

function InitializeUninstall: Boolean;
begin
  Result := True;
  StatePath := ExpandConstant('{app}\install-state.ini');
  BackupRoot := ExpandConstant('{app}\backups');
  FoobarProfileRoot := GetIniString('Meta', 'FoobarProfileRoot', '', StatePath);
  BetterNcmDataRoot := GetIniString('Meta', 'BetterNcmDataRoot', '', StatePath);
  UninstallTestMode := GetIniBool('Meta', 'TestMode', False, StatePath);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    CloseHostApplications;
    if not RestoreAllExternalFiles then
      SuppressibleMsgBox(
        '部分文件已被其他程序修改或仍被占用，因此没有删除。备份和状态记录保留在：' +
        '' + #13#10 + ExpandConstant('{app}') + #13#10#13#10 +
        '这样可以避免误删用户或第三方文件。', mbInformation, MB_OK, IDOK);
    RemoveEmptyExternalDirectories;
  end;
end;
