#define MyAppName "MobileConnector"
#define MyAppVersion "4.8.3"
#define MyAppPublisher "AghaJ0n"
#define MyAppExeName "MobileConnector.exe"

[Setup]
AppId={{9B7A47AF-FA41-4D84-9B7E-A75C7D5D2A91}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\InstallerOutput
OutputBaseFilename=MobileConnector-Setup-v{#MyAppVersion}
SetupIconFile=..\MobileConnector.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked
Name: "usbdriver"; Description: "Install / repair Android USB-ADB driver (recommended)"; GroupDescription: "Android USB support:"

[Files]
Source: "..\Release\MobileConnector-v{#MyAppVersion}-win-x64-portable\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "DriverAssistant.ps1"; DestDir: "{app}\Tools"; Flags: ignoreversion
Source: "Drivers\Google\usb_driver\*"; DestDir: "{app}\Tools\Drivers\Google\usb_driver"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{autoprograms}\{#MyAppName}\USB Driver Assistant"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Tools\DriverAssistant.ps1"""; WorkingDir: "{app}\Tools"; IconFilename: "{app}\{#MyAppExeName}"

[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Tools\DriverAssistant.ps1"" -FromSetup"; StatusMsg: "Preparing Android USB/ADB driver support..."; Tasks: usbdriver; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent
