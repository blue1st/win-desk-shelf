; DeskShelf for Windows - Inno Setup 6 Installer Script
; Encoding: UTF-8 with BOM

#ifndef MyAppVersion
  #define MyAppVersion "0.1.1"
#endif

#ifndef MyAppAsmVersion
  #define MyAppAsmVersion "0.1.1.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\win-x64-standalone"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist\release"
#endif

#ifndef OutputBaseFilename
  #define OutputBaseFilename "DeskShelf_" + MyAppVersion + "_win-x64_setup"
#endif

[Setup]
AppId={{8F3E6B2C-4D7A-4A1E-9B5C-2E6F8A1D3C9B}
AppName=DeskShelf
AppVersion={#MyAppVersion}
AppVerName=DeskShelf {#MyAppVersion}
AppPublisher=blue1st
AppPublisherURL=https://github.com/blue1st/win-desk-shelf
AppSupportURL=https://github.com/blue1st/win-desk-shelf/issues
AppUpdatesURL=https://github.com/blue1st/win-desk-shelf/releases
DefaultDirName={autopf}\DeskShelf
DefaultGroupName=DeskShelf
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
SetupIconFile=..\Assets\AppIcon.ico
UninstallDisplayIcon={app}\DeskShelf.exe
UninstallDisplayName=DeskShelf
VersionInfoVersion={#MyAppAsmVersion}
VersionInfoProductName=DeskShelf
VersionInfoDescription=DeskShelf for Windows Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
japanese.StartupTask=Windows 起動時に自動起動する（システムトレイ常駐）
english.StartupTask=Launch DeskShelf automatically when Windows starts
japanese.LaunchProgram=インストール完了後に DeskShelf を起動する
english.LaunchProgram=Launch DeskShelf after installation

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "{cm:StartupTask}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\DeskShelf.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\DeskShelf"; Filename: "{app}\DeskShelf.exe"
Name: "{autodesktop}\DeskShelf"; Filename: "{app}\DeskShelf.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DeskShelf"; ValueData: """{app}\DeskShelf.exe"""; Tasks: autostart; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "DeskShelf"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\DeskShelf.exe"; Description: "{cm:LaunchProgram}"; Flags: nowait postinstall skipifsilent
