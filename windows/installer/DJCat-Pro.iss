; 电教猫 Pro 的安装包。选盘那一页照 Pro 5 的安装包，装在 Pro 5 的位置上就换掉它，设置照用。
; 不放 Inno Setup 自己的卸载程序：更新会换掉整个文件夹，它留不下来，卸载一律交给每个版本都带着的 updater.exe。

#define AppName "电教猫 Pro"
#define Url "https://github.com/bilixuesheng/DJCat-Pro-5"
; Windows 里的那一条，Pro 5 起就是它
#define Id "{F8AFEC7D-367E-4C7E-8079-C7D721ACF4B3}"

[Setup]
AppId={{#Id}
AppName={#AppName}
AppVersion={#Version}
AppVerName={#AppName} {#Version}
AppPublisher=XUESHENG
AppPublisherURL={#Url}
VersionInfoVersion={#NumericVersion}
VersionInfoDescription={#AppName} 安装程序
DefaultDirName={code:GetDefaultDir}
DisableProgramGroupPage=yes
Uninstallable=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
PrivilegesRequired=lowest
OutputDir={#Output}
OutputBaseFilename=DJCat-Pro-v{#Version}-Windows-x86_64-Setup
SetupIconFile=..\src\DJCat.App\Assets\logo.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; 电教猫关掉主窗口只是藏起来，要强制关
CloseApplications=force
RestartApplications=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "{#Language}"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

; Pro 5 留在程序文件夹里的东西。桌面上老名字的快捷方式由电教猫启动时改名，这里删了的话，没勾「创建桌面快捷方式」就没有了。
[InstallDelete]
Type: filesandordirs; Name: "{app}\PIL"
Type: filesandordirs; Name: "{app}\PySide6"
Type: filesandordirs; Name: "{app}\aiohttp"
Type: filesandordirs; Name: "{app}\app"
Type: filesandordirs; Name: "{app}\certifi"
Type: filesandordirs; Name: "{app}\charset_normalizer"
Type: filesandordirs; Name: "{app}\cryptography"
Type: filesandordirs; Name: "{app}\emoji"
Type: filesandordirs; Name: "{app}\frozenlist"
Type: filesandordirs; Name: "{app}\multidict"
Type: filesandordirs; Name: "{app}\numpy"
Type: filesandordirs; Name: "{app}\numpy.libs"
Type: filesandordirs; Name: "{app}\propcache"
Type: filesandordirs; Name: "{app}\shiboken6"
Type: filesandordirs; Name: "{app}\yarl"
Type: files; Name: "{app}\_*.pyd"
Type: files; Name: "{app}\ada92cb5d92a588d1b93__mypyc.pyd"
Type: files; Name: "{app}\pyexpat.pyd"
Type: files; Name: "{app}\select.pyd"
Type: files; Name: "{app}\unicodedata.pyd"
Type: files; Name: "{app}\win32*.pyd"
Type: files; Name: "{app}\avcodec-61.dll"
Type: files; Name: "{app}\avformat-61.dll"
Type: files; Name: "{app}\avutil-59.dll"
Type: files; Name: "{app}\swresample-5.dll"
Type: files; Name: "{app}\swscale-8.dll"
Type: files; Name: "{app}\libcrypto-3.dll"
Type: files; Name: "{app}\libffi-8.dll"
Type: files; Name: "{app}\libssl-3.dll"
Type: files; Name: "{app}\pyside6.abi3.dll"
Type: files; Name: "{app}\shiboken6.abi3.dll"
Type: files; Name: "{app}\python3.dll"
Type: files; Name: "{app}\python312.dll"
Type: files; Name: "{app}\pythoncom312.dll"
Type: files; Name: "{app}\pywintypes312.dll"
Type: files; Name: "{app}\qt6*.dll"
Type: files; Name: "{app}\msvcp140*.dll"
Type: files; Name: "{app}\vcruntime140*.dll"
Type: files; Name: "{app}\unins???.*"
Type: files; Name: "{autoprograms}\电教猫 Pro 5.lnk"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\djcat.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\djcat.exe"; Tasks: desktopicon

[Registry]
#define Entry "Software\Microsoft\Windows\CurrentVersion\Uninstall\{" + Id + "_is1"
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "DisplayName"; ValueData: "{#AppName} {#Version}"
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "DisplayVersion"; ValueData: "{#Version}"
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "DisplayIcon"; ValueData: "{app}\djcat.exe"
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "Publisher"; ValueData: "XUESHENG"
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "URLInfoAbout"; ValueData: "{#Url}"
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "InstallLocation"; ValueData: "{app}\"
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "UninstallString"; ValueData: """{app}\updater.exe"" --uninstall"
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "QuietUninstallString"; ValueData: """{app}\updater.exe"" --uninstall --quiet"
Root: HKCU; Subkey: "{#Entry}"; ValueType: dword; ValueName: "NoModify"; ValueData: 1
Root: HKCU; Subkey: "{#Entry}"; ValueType: dword; ValueName: "NoRepair"; ValueData: 1
; 下次安装靠它找到原来的位置
Root: HKCU; Subkey: "{#Entry}"; ValueType: string; ValueName: "Inno Setup: App Path"; ValueData: "{app}"

[Run]
Filename: "{app}\djcat.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]

function GetDriveType(lpRootPathName: String): UINT;
  external 'GetDriveTypeW@kernel32.dll stdcall';

const
  DRIVE_FIXED = 3;

function GetDefaultDir(Param: String): String;
var
  UserName: String;
begin
  UserName := GetUserNameString;
  if DirExists('D:\') and (GetDriveType('D:\') = DRIVE_FIXED) then
    Result := 'D:\Users\' + UserName + '\AppData\Local\Programs\DJCat Pro'
  else
    Result := ExpandConstant('{autopf}\DJCat Pro');
end;

procedure DriveButtonClick(Sender: TObject);
var
  DriveLetter: Char;
  UserName: String;
begin
  DriveLetter := Chr(TNewButton(Sender).Tag);
  UserName := GetUserNameString;
  WizardForm.DirEdit.Text := DriveLetter + ':\Users\' + UserName + '\AppData\Local\Programs\DJCat Pro';
end;

{ 卸载会删掉整个文件夹：里面已经有别的东西时，在里面单独建一个。 }
function NextButtonClick(CurPageID: Integer): Boolean;
var
  Dir: String;
  Found: TFindRec;
begin
  Result := True;
  if CurPageID <> wpSelectDir then
    Exit;
  Dir := AddBackslash(WizardForm.DirEdit.Text);
  if FileExists(Dir + 'djcat.exe') or not FindFirst(Dir + '*', Found) then
    Exit;
  try
    repeat
      if (Found.Name <> '.') and (Found.Name <> '..') then
      begin
        WizardForm.DirEdit.Text := Dir + 'DJCat Pro';
        Exit;
      end;
    until not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

procedure InitializeWizard();
var
  HintLabel: TNewStaticText;
  DriveButton: TNewButton;
  I: Integer;
  DriveLetter: Char;
  DriveRoot: String;
  ButtonLeft: Integer;
  UserName: String;
  ButtonCaption: String;
  ButtonWidth: Integer;
begin
  UserName := GetUserNameString;

  { Hint about Deep Freeze }
  HintLabel := TNewStaticText.Create(WizardForm);
  HintLabel.Parent := WizardForm.SelectDirPage;
  HintLabel.Caption :=
    '如果计算机使用了冰点还原等系统还原软件，建议将电教猫安装在不会被还原的分区' + #13#10 +
    '（通常为 D 盘或其他非系统盘）。';
  HintLabel.Top := WizardForm.DirEdit.Top + WizardForm.DirEdit.Height + ScaleY(8);
  HintLabel.Left := WizardForm.DirEdit.Left;
  HintLabel.Width := WizardForm.DirEdit.Width;
  HintLabel.WordWrap := True;
  HintLabel.AutoSize := True;

  { Drive selection buttons }
  ButtonLeft := WizardForm.DirEdit.Left;
  for I := Ord('C') to Ord('Z') do
  begin
    DriveLetter := Chr(I);
    DriveRoot := DriveLetter + ':\';
    if DirExists(DriveRoot) and (GetDriveType(DriveRoot) = DRIVE_FIXED) then
    begin
      DriveButton := TNewButton.Create(WizardForm);
      DriveButton.Parent := WizardForm.SelectDirPage;
      DriveButton.Top := HintLabel.Top + HintLabel.Height + ScaleY(8);
      DriveButton.Left := ButtonLeft;
      DriveButton.Height := ScaleY(23);

      if DriveLetter = 'C' then
      begin
        ButtonCaption := DriveLetter + ': (可能被还原)';
        ButtonWidth := ScaleX(120);
      end
      else
      begin
        ButtonCaption := DriveLetter + ': 盘';
        ButtonWidth := ScaleX(60);
      end;

      DriveButton.Width := ButtonWidth;
      DriveButton.Caption := ButtonCaption;
      DriveButton.Tag := I;
      DriveButton.OnClick := @DriveButtonClick;

      ButtonLeft := ButtonLeft + ButtonWidth + ScaleX(8);
    end;
  end;
end;
