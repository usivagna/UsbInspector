; Builds one setup program that holds the x64 and the Arm64 app and installs whichever fits the PC.
; It expects the app in publish\x64 and publish\arm64, which is where .github\workflows\release.yml puts it.

#ifndef Version
  #error Say which version to build, such as: iscc /DVersion=1.2.0 installer\UsbInspector.iss
#endif

[Setup]
; Windows recognizes an update by this ID, so it must never change.
AppId={{785FFD8D-5ED8-4406-8BBA-DEA92B89EF89}
AppName=USB Inspector
AppVersion={#Version}
AppPublisher=usivagna
AppPublisherURL=https://github.com/usivagna/UsbInspector
AppSupportURL=https://github.com/usivagna/UsbInspector/issues
AppUpdatesURL=https://github.com/usivagna/UsbInspector/releases
UninstallDisplayName=USB Inspector
UninstallDisplayIcon={app}\UsbInspector.App.exe
; This one only takes digits, so 1.2.0-beta.1 becomes 1.2.0.
VersionInfoVersion={#Copy(Version, 1, Pos("-", Version + "-") - 1)}

MinVersion=10.0.17763
ArchitecturesAllowed=win64
ArchitecturesInstallIn64BitMode=win64

; The app can restart itself as administrator, so it normally goes in Program Files, where other programs can't
; tamper with it. Someone without administrator rights can still choose to install it just for themselves.
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\USB Inspector
DisableProgramGroupPage=yes
; Setup doesn't count files that depend on the PC, so this says roughly how much space the app takes.
ExtraDiskSpaceRequired=320_000_000

#ifdef Signed
; Signs the uninstaller and the setup program. The release workflow tells Inno Setup what "azure" runs.
SignTool=azure
#endif

OutputDir=..\publish
OutputBaseFilename=UsbInspector-{#Version}-setup
SetupIconFile=..\src\UsbInspector.App\Assets\AppIcon.ico
WizardStyle=modern dynamic
WizardSmallImageFile=icon.png
WizardSmallImageFileDynamicDark=icon.png
Compression=lzma2/ultra64
SolidCompression=yes

[Files]
Source: "..\publish\x64\*"; DestDir: "{app}"; Check: not IsArm64; Flags: ignoreversion recursesubdirs
; Compressed on its own, so that Setup doesn't have to unpack the version it isn't installing.
Source: "..\publish\arm64\*"; DestDir: "{app}"; Check: IsArm64; Flags: ignoreversion recursesubdirs solidbreak

[Icons]
Name: "{autoprograms}\USB Inspector"; Filename: "{app}\UsbInspector.App.exe"

[Run]
Filename: "{app}\UsbInspector.App.exe"; Description: "{cm:LaunchProgram,USB Inspector}"; Flags: nowait postinstall skipifsilent

[Code]
const
  WM_CLOSE = $0010;

function AppFile: String;
begin
  Result := ExpandConstant('{app}\UsbInspector.App.exe');
end;

// Windows doesn't let anyone write to a program that is running, no matter who started it.
function IsAppRunning: Boolean;
begin
  Result := False;
  if FileExists(AppFile) then
    try
      TFileStream.Create(AppFile, fmOpenReadWrite).Free;
    except
      Result := True;
    end;
end;

// The app can be running with nothing to show for it but an icon next to the clock, and Windows won't replace or
// delete a program that is running. This is the window behind that icon; see TrayIcon.
procedure QuitApp;
var
  Window: HWND;
  Tries: Integer;
begin
  Tries := 0;
  while IsAppRunning and (Tries < 100) do
  begin
    Window := FindWindowByClassName('UsbInspector.Tray');
    if Window <> 0 then
      PostMessage(Window, WM_CLOSE, 0, 0);
    Sleep(100);
    Tries := Tries + 1;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  QuitApp;
  Result := '';
end;

function IsId(Value: String): Boolean;
begin
  Result := (Length(Value) = 38) and (Value[1] = '{');
end;

// Takes back what the app has told Windows about itself: to start it at sign-in, and to show its notifications. The
// Windows App SDK keeps the latter under two IDs that it makes up, the first of which is filed under the app's path.
procedure ForgetApp(User: String);
var
  CurrentVersion, Command, Classes, Apps, Path, App, Activator: String;
begin
  CurrentVersion := User + '\Software\Microsoft\Windows\CurrentVersion\';
  if RegQueryStringValue(HKU, CurrentVersion + 'Run', 'USB Inspector', Command) and (Pos(Lowercase(AppFile), Lowercase(Command)) > 0) then
  begin
    RegDeleteValue(HKU, CurrentVersion + 'Run', 'USB Inspector');
    RegDeleteValue(HKU, CurrentVersion + 'Explorer\StartupApproved\Run', 'USB Inspector');
  end;

  Classes := User + '\Software\Classes\';
  Apps := Classes + 'AppUserModelId\';
  Path := AppFile;
  StringChangeEx(Path, '\', '.', True);
  if RegQueryStringValue(HKU, Apps + Path, 'NotificationGUID', App) and IsId(App) then
  begin
    if RegQueryStringValue(HKU, Apps + App, 'CustomActivator', Activator) and IsId(Activator) then
      RegDeleteKeyIncludingSubkeys(HKU, Classes + 'CLSID\' + Activator);
    RegDeleteKeyIncludingSubkeys(HKU, Apps + App);
    RegDeleteKeyIncludingSubkeys(HKU, Apps + Path);
  end;
end;

// The app may have been used by someone else than the administrator who is removing it. This covers everyone who is
// signed in.
procedure ForgetAppForEveryone;
var
  Users: TArrayOfString;
  I: Integer;
begin
  if RegGetSubkeyNames(HKU, '', Users) then
    for I := 0 to GetArrayLength(Users) - 1 do
      ForgetApp(Users[I]);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    QuitApp;
  if CurUninstallStep = usPostUninstall then
    ForgetAppForEveryone;
end;