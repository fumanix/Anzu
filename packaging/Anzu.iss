[Setup]
AppId=Anzu.Desktop
AppName=Anzu
AppVersion={#AppVer}
VersionInfoVersion={#FileVer}
VersionInfoTextVersion={#AppVer}
VersionInfoProductTextVersion={#AppVer}
AppPublisher=Anzu
#ifdef DevelopmentSigning
SignTool=AnzuDev
SignedUninstaller=yes
AppVerName=Anzu {#AppVer}（自签名）
#endif
; The small x86 wizard runs in 64-bit install mode and installs the x64 application.
SetupArchitecture=x86
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
DefaultDirName={autopf}\Anzu
UsePreviousAppDir=yes
DisableDirPage=no
DirExistsWarning=no
AppMutex=Global\Anzu.Desktop.Running
DisableWelcomePage=no
DisableProgramGroupPage=yes
AllowUNCPath=no
AllowRootDirectory=no
UninstallDisplayIcon={app}\Anzu.exe
SetupIconFile=..\assets\brand\Anzu.ico
WizardStyle=modern dynamic
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
ChangesAssociations=no

[Languages]
Name: "zhCN"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Dirs]
Name: "{app}"; Flags: uninsalwaysuninstall
Name: "{app}\plugins"; Flags: uninsalwaysuninstall
Name: "{app}\notices"; Flags: uninsalwaysuninstall

[Files]
Source: "{#Stage}\app\*"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\app\plugins\Anzu.Plugins.SystemTools.dll"; DestDir: "{app}\plugins"; Flags: ignoreversion
Source: "{#Stage}\app\plugins\Anzu.Plugins.Translation.dll"; DestDir: "{app}\plugins"; Flags: ignoreversion
Source: "{#Stage}\notices\*"; DestDir: "{app}\notices"; Flags: ignoreversion recursesubdirs
Source: "{#Stage}\release.json"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
; Exact update artifacts only. Never recursively delete a chosen install directory.
Type: files; Name: "{app}\Anzu.exe.anzu-old"
Type: files; Name: "{app}\Anzu.exe.anzu-new"
Type: files; Name: "{app}\Anzu.dll.anzu-old"
Type: files; Name: "{app}\Anzu.dll.anzu-new"
Type: files; Name: "{app}\Anzu.Core.dll.anzu-old"
Type: files; Name: "{app}\Anzu.Core.dll.anzu-new"
Type: files; Name: "{app}\Anzu.deps.json.anzu-old"
Type: files; Name: "{app}\Anzu.deps.json.anzu-new"
Type: files; Name: "{app}\Anzu.runtimeconfig.json.anzu-old"
Type: files; Name: "{app}\Anzu.runtimeconfig.json.anzu-new"
Type: files; Name: "{app}\Microsoft.Search.Interop.dll.anzu-old"
Type: files; Name: "{app}\Microsoft.Search.Interop.dll.anzu-new"
Type: files; Name: "{app}\AnzuTray.ico.anzu-old"
Type: files; Name: "{app}\AnzuTray.ico.anzu-new"
Type: files; Name: "{app}\plugins\Anzu.Plugins.SystemTools.dll.anzu-old"
Type: files; Name: "{app}\plugins\Anzu.Plugins.SystemTools.dll.anzu-new"
Type: files; Name: "{app}\plugins\Anzu.Plugins.Translation.dll.anzu-old"
Type: files; Name: "{app}\plugins\Anzu.Plugins.Translation.dll.anzu-new"

[Icons]
Name: "{commonprograms}\Anzu"; Filename: "{app}\Anzu.exe"; WorkingDir: "{app}"; AppUserModelID: "Anzu.Launcher"
Name: "{commondesktop}\Anzu"; Filename: "{app}\Anzu.exe"; WorkingDir: "{app}"; Tasks: desktopicon; AppUserModelID: "Anzu.Launcher"

[Run]
Filename: "{app}\Anzu.exe"; Description: "启动 Anzu"; Flags: nowait postinstall skipifsilent runasoriginaluser unchecked

[Code]
const
  ProductKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Anzu.Desktop_is1';
  RuntimeUrl = 'https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.16/windowsdesktop-runtime-10.0.16-win-x64.exe';
  RuntimeHash = 'cb64d47d25e65b95d9a33acacabc8742bf432db2cc687e0642765566fc3a3fd3';
  RuntimeFile = 'windowsdesktop-runtime-10.0.16-win-x64.exe';
  SystemToolsFile = 'Anzu.Plugins.SystemTools.dll';
  TranslationFile = 'Anzu.Plugins.Translation.dll';

type
  { SECURITY_ATTRIBUTES layout for the x86 setup process }
  TDirSecurity = record
    Size: Cardinal;
    Descriptor: Cardinal;
    Inherit: Cardinal;
  end;

var
  DownloadPage: TDownloadWizardPage;
  PreviousDir, CreatedDir: String;

function DriveTypeOf(Path: String): Cardinal;
  external 'GetDriveTypeW@kernel32.dll stdcall';
function ReadVolume(Root: String; Name, NameSize, Serial, MaxComponent: Cardinal;
  var Flags: Cardinal; FileSystem, FileSystemSize: Cardinal): BOOL;
  external 'GetVolumeInformationW@kernel32.dll stdcall';
function AttributesOf(Path: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function FromSDDL(Sddl: String; Revision: Cardinal; var Descriptor: Cardinal; Size: Cardinal): BOOL;
  external 'ConvertStringSecurityDescriptorToSecurityDescriptorW@advapi32.dll stdcall';
function MakeDirectory(Path: String; var Security: TDirSecurity): BOOL;
  external 'CreateDirectoryW@kernel32.dll stdcall';
function FreeLocal(Memory: Cardinal): Cardinal;
  external 'LocalFree@kernel32.dll stdcall';

function HasCoreRuntime(Root: String; MinPatch: Integer): Boolean;
var
  Info: TFindRec;
  Base: String;
begin
  Result := False;
  Base := AddBackslash(Root)+'shared\Microsoft.NETCore.App\';
  if not FindFirst(Base+'10.0.*',Info) then Exit;
  try
    repeat
      if (Copy(Info.Name,1,5) = '10.0.') and (StrToIntDef(Copy(Info.Name,6,20),-1) >= MinPatch)
        and FileExists(Base+Info.Name+'\coreclr.dll') then begin
        Result := True;
        Exit;
      end;
    until not FindNext(Info);
  finally
    FindClose(Info);
  end;
end;

function HasDesktopRuntime: Boolean;
var
  Info: TFindRec;
  Root, Base, V: String;
begin
  Result := False;
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Root) then
    Root := ExpandConstant('{commonpf64}\dotnet');
  Base := AddBackslash(Root)+'shared\Microsoft.WindowsDesktop.App\';
  if not FindFirst(Base+'10.0.*',Info) then Exit;
  try
    repeat
      V := Info.Name;
      if (Copy(V,1,5) = '10.0.') and (StrToIntDef(Copy(V,6,20),-1) >= 0) and
        FileExists(Base+V+'\PresentationFramework.dll') and
        HasCoreRuntime(Root,StrToIntDef(Copy(V,6,20),-1)) then begin
        Result := True;
        Exit;
      end;
    until not FindNext(Info);
  finally
    FindClose(Info);
  end;
end;

procedure InitializeWizard;
begin
  RegQueryStringValue(HKLM64, ProductKey, 'Inno Setup: App Path', PreviousDir);
  DownloadPage := CreateDownloadPage('准备 .NET 10 桌面运行时','正在从微软下载并校验安装文件…',nil);
  DownloadPage.ShowBaseNameInsteadOfUrl := True;
  if not HasDesktopRuntime then
    WizardForm.WelcomeLabel2.Caption := '此向导将为这台电脑上的所有用户安装 Anzu。' + #13#10#13#10 +
      '此电脑需要 x64 .NET 10 桌面运行时。点击“安装”后将从微软下载约 57.2 MiB，校验后安装。' + #13#10#13#10 +
      '如需离线安装，请先安装微软桌面运行时。';
end;

function SafePluginPath(Path: String; IsDirectory: Boolean): Boolean;
var
  Attr: Cardinal;
begin
  Attr := AttributesOf(Path);
  if Attr = $FFFFFFFF then begin
    { Only missing files and paths are safe to create. }
    Result := (DLLGetLastError = 2) or (DLLGetLastError = 3);
    Exit;
  end;
  Result := ((Attr and $400) = 0) and (((Attr and $10) <> 0) = IsDirectory);
end;

{ Inspect only the application root and its two known subdirectories.
  Unknown content is never overwritten, moved or removed. }
function InspectRemains(Dir, Subdir: String; var HasFiles: Boolean): Boolean;
var
  Entry: TFindRec;
  Name, Base, Path: String;
begin
  Result := False;
  Path := AddBackslash(Dir)+Subdir;
  if not FindFirst(AddBackslash(Path)+'*',Entry) then Exit;
  try
    repeat
      Name := Entry.Name;
      if (Name = '.') or (Name = '..') then Continue;
      if (Entry.Attributes and $400) <> 0 then Exit;
      if (Entry.Attributes and $10) <> 0 then begin
        if (Subdir <> '') or ((Name <> 'plugins') and (Name <> 'notices')) then Exit;
        if not InspectRemains(Dir,Name,HasFiles) then Exit;
      end else begin
        Base := Name;
        if (ExtractFileExt(Name) = '.anzu-new') or (ExtractFileExt(Name) = '.anzu-old') then
          Base := ChangeFileExt(Name,'');
        if Subdir = 'plugins' then begin
          if (Base <> TranslationFile) and (Base <> SystemToolsFile) then Exit;
        end else if (Subdir <> '') or
          ((Base <> 'Anzu.exe') and (Base <> 'Anzu.dll') and (Base <> 'Anzu.Core.dll') and
           (Base <> 'Anzu.deps.json') and (Base <> 'Anzu.runtimeconfig.json') and
           (Base <> 'AnzuTray.ico') and (Base <> 'Microsoft.Search.Interop.dll') and
           (Base <> TranslationFile) and (Base <> SystemToolsFile) and
           (Name <> 'unins000.exe') and (Name <> 'unins000.dat') and (Name <> 'unins000.msg') and
           (Name <> 'release.json')) then Exit;
        HasFiles := True;
      end;
    until not FindNext(Entry);
    Result := True;
  finally
    FindClose(Entry);
  end;
end;

function ReclaimDestination(Dir: String): String;
var
  HasFiles: Boolean;
  Backup: String;
begin
  Result := '无法准备安装目录。请从托盘退出 Anzu，关闭占用该目录的程序后重试。';
  HasFiles := False;
  if not InspectRemains(Dir,'',HasFiles) then Exit;
  if HasFiles then begin
    Backup := Dir+'.backup-'+GetDateTimeString('yyyymmdd-hhnnss','-','-');
    if SuppressibleMsgBox('检测到旧安装遗留文件。是否将原目录保留为备份，再安装 Anzu？'+#13#10+
      Backup,mbConfirmation,MB_YESNO or MB_DEFBUTTON2,IDNO) <> IDYES then begin
      Result := '已保留原目录。请检查其中的文件，或选择其他安装目录。';
      Exit;
    end;
    HasFiles := False;
    if not InspectRemains(Dir,'',HasFiles) or not RenameFile(Dir,Backup) then Exit;
  end else begin
    { RemoveDir fails if a file appeared. Recreate the root with the installer ACL. }
    if DirExists(Dir+'\plugins') and not RemoveDir(Dir+'\plugins') then Exit;
    if DirExists(Dir+'\notices') and not RemoveDir(Dir+'\notices') then Exit;
    if not RemoveDir(Dir) then Exit;
  end;
  Result := '';
end;

function CheckDestination(Dir: String): String;
var
  Parent, Part, Plugins: String;
  HasFiles: Boolean;
  I: Integer;
  Flags: Cardinal;
begin
  Result := '请选择本机固定磁盘上的应用专用目录。';
  if (Length(Dir)<4) or (Copy(Dir,2,2) <> ':\') or (Pos(':',Copy(Dir,3,Length(Dir)))>0) then Exit;
  if DriveTypeOf(Copy(Dir,1,3)) <> 3 then Exit;
  if not ReadVolume(Copy(Dir,1,3),0,0,0,0,Flags,0,0) then Exit;
  if (Flags and 8) = 0 then begin
    Result := '请选择支持 Windows 文件权限的磁盘，例如 NTFS 分区。';
    Exit;
  end;
  if (PreviousDir <> '') and (CompareText(Dir,PreviousDir) <> 0) then begin
    Result := '升级将沿用原目录。若要更换目录，请先卸载已安装的 Anzu。';
    Exit;
  end;
  Parent := Copy(Dir,1,3);
  Part := '';
  for I := 4 to Length(Dir)+1 do begin
    if (I > Length(Dir)) or (Dir[I] = '\') then begin
      if (Part = '') or (Copy(Part,Length(Part),1) = '.') or (Copy(Part,Length(Part),1) = ' ') then Exit;
      Parent := AddBackslash(Parent)+Part;
      Part := '';
      if DirExists(Parent) and ((AttributesOf(Parent) and $400) <> 0) then begin
        Result := '安装路径不能经过目录链接，请选择实际的本机目录。';
        Exit;
      end;
    end else Part := Part + Dir[I];
  end;
  if FileExists(Dir) then begin
    Result := '安装路径已被同名文件占用，请选择其他目录。';
    Exit;
  end;
  if (PreviousDir = '') and (Dir <> CreatedDir) and DirExists(Dir) then begin
    HasFiles := False;
    if not InspectRemains(Dir,'',HasFiles) then begin
      Result := '该目录含有其他文件、目录链接或无法读取的内容。请检查后重试，或选择新的目录。'+#13#10+Dir;
      Exit;
    end;
  end;
  Plugins := AddBackslash(Dir)+'plugins';
  if not SafePluginPath(Plugins,True) or
     not SafePluginPath(AddBackslash(Plugins)+SystemToolsFile,False) or
     not SafePluginPath(AddBackslash(Plugins)+TranslationFile,False) or
     not SafePluginPath(AddBackslash(Dir)+SystemToolsFile,False) or
     not SafePluginPath(AddBackslash(Dir)+TranslationFile,False) then begin
    Result := '插件目录或内置插件路径异常。请检查目录链接和文件类型。';
    Exit;
  end;
  Result := '';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Error: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then Exit;
  Error := CheckDestination(WizardDirValue);
  Result := Error = '';
  if not Result then SuppressibleMsgBox(Error,mbError,MB_OK,IDOK);
end;

function CreateProtectedDir(Dir: String): Boolean;
var
  SA: TDirSecurity;
begin
  Result := False;
  SA.Size := 12;
  SA.Inherit := 0;
  if not FromSDDL('D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;GRGX;;;BU)',1,SA.Descriptor,0) then Exit;
  try
    Result := MakeDirectory(Dir,SA);
    if Result and (Dir = WizardDirValue) then CreatedDir := Dir;
  finally
    FreeLocal(SA.Descriptor);
  end;
end;

function EnsureParents(Dir: String): Boolean;
var
  I: Integer;
  Parent: String;
begin
  Result := False;
  for I := 4 to Length(Dir) do
    if Dir[I] = '\' then begin
      Parent := Copy(Dir,1,I-1);
      if not DirExists(Parent) and not CreateProtectedDir(Parent) then Exit;
      if (AttributesOf(Parent) and $400) <> 0 then Exit;
    end;
  Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
  Dir: String;
begin
  Dir := WizardDirValue;
  Result := CheckDestination(Dir);
  if Result <> '' then Exit;
  if not HasDesktopRuntime then begin
    DownloadPage.Clear;
    DownloadPage.Add(RuntimeUrl,RuntimeFile,RuntimeHash);
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
        DownloadPage.SetText('正在安装微软 .NET 10 桌面运行时…','');
        if not Exec(ExpandConstant('{tmp}\')+RuntimeFile,'/install /quiet /norestart',
            ExpandConstant('{tmp}'),SW_HIDE,ewWaitUntilTerminated,Code) then begin
          Result := '无法启动微软运行时安装程序。';
          Exit;
        end;
        if Code = 3010 then NeedsRestart := True
        else if (Code <> 0) and (Code <> 1638) then begin
          Result := '微软运行时安装失败，错误码 '+IntToStr(Code)+'。请先安装 x64 .NET 10 桌面运行时。';
          Exit;
        end;
        if not HasDesktopRuntime then
          Result := '未检测到 x64 .NET 10 桌面运行时。请完成运行时安装后重试。';
      except
        Result := '未能下载或校验微软运行时。请检查网络，或先离线安装 x64 .NET 10 桌面运行时。'+#13#10+GetExceptionMessage;
      end;
    finally
      DownloadPage.Hide;
    end;
    if Result <> '' then Exit;
  end;
  Result := CheckDestination(Dir);
  if Result <> '' then Exit;
  if not EnsureParents(Dir) then begin
    Result := '无法创建安装目录，请检查父目录权限。';
    Exit;
  end;
  if (PreviousDir = '') and (Dir <> CreatedDir) and DirExists(Dir) then begin
    Result := ReclaimDestination(Dir);
    if Result <> '' then Exit;
  end;
  if ((PreviousDir = '') and (Dir <> CreatedDir)) or not DirExists(Dir) then
    if not CreateProtectedDir(Dir) then
      Result := '无法创建受保护的安装文件夹，请检查目录权限或使用默认位置。';
end;

procedure RemoveLegacyPlugin(Name: String);
var
  Path: String;
begin
  Path := AddBackslash(PreviousDir)+Name;
  if SafePluginPath(Path,False) and FileExists(Path) then
    if not DeleteFile(Path) then Log('Could not remove legacy plugin: '+Path);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Keep the previous installation usable if copying the new files fails. }
  if (CurStep = ssPostInstall) and (PreviousDir <> '') and
     (CheckDestination(WizardDirValue) = '') then begin
    RemoveLegacyPlugin(SystemToolsFile);
    RemoveLegacyPlugin(TranslationFile);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  RunKey, Command: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  RunKey := 'Software\Microsoft\Windows\CurrentVersion\Run';
  if RegQueryStringValue(HKCU,RunKey,'Anzu',Command) and
      (CompareText(Command,'"'+ExpandConstant('{app}\Anzu.exe')+'" --silent') = 0) then
    RegDeleteValue(HKCU,RunKey,'Anzu');
end;
