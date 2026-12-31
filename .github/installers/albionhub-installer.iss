; AlbionHub Client installer (based on SAT's release-installer.iss; own AppId so it never replaces an installed SAT)
#define MyAppName "AlbionHub Client"
#define MyAppPublisher "AlbionHub (albionhub.cn)"
#define MyAppExeName "StatisticsAnalysisTool.exe"
#define MyAppId "{{05FB5035-9335-4731-8251-EE589907CE56}"

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif

#ifndef MyAppVersionInfo
  #define MyAppVersionInfo "0.0.0.0"
#endif

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=https://albionhub.cn/client
AppSupportURL=https://albionhub.cn/client
AppComments=Based on Statistics Analysis Tool by Triky313 (GPL-3.0)
DefaultDirName={autopf}\AlbionHub Client
DefaultGroupName={#MyAppName}
UsePreviousAppDir=yes
DisableDirPage=auto
DisableProgramGroupPage=yes
; per-user install (no admin prompt), so the program can update itself silently
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; always Chinese, like the site: Windows may be in English, and an older version was installed in English
ShowLanguageDialog=no
LanguageDetectionMethod=none
UsePreviousLanguage=no
; an update closes the open program (it has already been asked to exit)
CloseApplications=force
CloseApplicationsFilter={#MyAppExeName}
RestartApplications=no
OutputDir=..\..
OutputBaseFilename=AlbionHub-Client-v{#MyAppVersion}-windows-x64
SetupIconFile=..\..\src\StatisticsAnalysisTool\albionhub.ico
VersionInfoVersion={#MyAppVersionInfo}
VersionInfoProductVersion={#MyAppVersionInfo}
VersionInfoProductName={#MyAppName}

[Languages]
; a Chinese Windows gets the Chinese pages by itself (no question about the language)
Name: "chinese"; MessagesFile: "compiler:Default.isl,albionhub-chinese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\..\src\StatisticsAnalysisTool\bin\Release\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[InstallDelete]
; debug files that versions up to 1.0.9 installed (107 MB)
Type: files; Name: "{app}\libSkiaSharp.pdb"
Type: files; Name: "{app}\libHarfBuzzSharp.pdb"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
; an automatic update runs Setup silently: open the new version afterwards
Filename: "{app}\{#MyAppExeName}"; Flags: nowait skipifnotsilent
