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
