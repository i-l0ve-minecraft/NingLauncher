#ifndef AppVersion
  #define AppVersion "3.6.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\dist\publish-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif
[Setup]
AppId={{39B8F131-56FA-43A1-9C19-D1549E5E3160}
AppName=NingLauncher
AppVersion={#AppVersion}
AppPublisher=The Nook Layer
DefaultDirName={localappdata}\Programs\NingLauncher
DefaultGroupName=NingLauncher
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#OutputDir}
OutputBaseFilename=NingLauncherSetup-{#AppVersion}
SetupIconFile=..\src\Assets\app.ico
UninstallDisplayIcon={app}\NingLauncher.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=NingLauncher.exe
RestartApplications=no
DisableProgramGroupPage=yes
[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{autoprograms}\NingLauncher"; Filename: "{app}\NingLauncher.exe"
Name: "{autodesktop}\NingLauncher"; Filename: "{app}\NingLauncher.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\NingLauncher.exe"; Description: "Запустить NingLauncher"; Flags: nowait postinstall skipifsilent
; No UninstallDelete: user instances, worlds and backups are never removed by the installer.
