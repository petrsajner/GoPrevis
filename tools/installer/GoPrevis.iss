; Build via build-installer.ps1. ExportDir and AppVersion are absolute/validated there.
#ifndef ExportDir
  #error ExportDir is required
#endif
#ifndef AppVersion
  #error AppVersion is required
#endif

[Setup]
AppId=PetrSajner.GoPrevis
AppName=GoPrevis
AppVersion={#AppVersion}
AppVerName=GoPrevis {#AppVersion} Alpha
AppPublisher=Petr Sajner
AppPublisherURL=https://github.com/petrsajner/GoPrevis
AppCopyright=Copyright Petr Sajner 2026
VersionInfoVersion={#AppVersion}.0
VersionInfoCompany=Petr Sajner
VersionInfoDescription=GoPrevis Setup
VersionInfoProductName=GoPrevis
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\GoPrevis
DefaultGroupName=GoPrevis
DisableProgramGroupPage=yes
AllowNoIcons=yes
ChangesAssociations=yes
ChangesEnvironment=yes
UninstallDisplayIcon={app}\GoPrevis.exe
SetupIconFile={#ExportDir}\assets\goprevis.ico
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
OutputBaseFilename=GoPrevis-{#AppVersion}-Windows-x64-Setup

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
; First in the solid archive so PrepareToInstall can publish the two live
; command paths before Setup begins changing the rest of the installation.
Source: "{#ExportDir}\tools\mcp\GoPrevis.Mcp.exe"; Flags: dontcopy
Source: "{#ExportDir}\GoPrevis.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#ExportDir}\GoPrevis.pck"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#ExportDir}\data_GoPrevis_windows_x86_64\*"; DestDir: "{app}\data_GoPrevis_windows_x86_64"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "{#ExportDir}\tools\ffmpeg\*"; DestDir: "{app}\tools\ffmpeg"; Flags: ignoreversion recursesubdirs
Source: "{#ExportDir}\tools\blender\goprevis_to_blend.py"; DestDir: "{app}\tools\blender"; Flags: ignoreversion
Source: "{#ExportDir}\tools\runtime-setup\GoPrevis-Python-Setup.exe"; DestDir: "{app}\tools\runtime-setup"; Flags: ignoreversion nocompression
Source: "{#ExportDir}\assets\goprevis.ico"; DestDir: "{app}\assets"; Flags: ignoreversion
Source: "{#ExportDir}\assets\goprevis.png"; DestDir: "{app}\assets"; Flags: ignoreversion
Source: "{#ExportDir}\catalog\*.json"; DestDir: "{app}\catalog"; Flags: ignoreversion
Source: "{#ExportDir}\examples\*"; DestDir: "{app}\examples"; Excludes: ".gdignore,*.import,*.tmp,__pycache__"; Flags: ignoreversion recursesubdirs
Source: "{#ExportDir}\samples\*"; DestDir: "{app}\samples"; Excludes: ".gdignore,*.import,*.tmp"; Flags: ignoreversion recursesubdirs
Source: "{#ExportDir}\LICENSES\*"; DestDir: "{app}\LICENSES"; Flags: ignoreversion recursesubdirs
Source: "{#ExportDir}\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#ExportDir}\docs\*"; DestDir: "{app}\docs"; Excludes: ".gdignore,*.import"; Flags: ignoreversion recursesubdirs
Source: "{#ExportDir}\GoPrevis-User-Guide-EN.pdf"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\docs\WINDOWS-INSTALLATION.md"; DestDir: "{app}"; DestName: "README.md"; Flags: ignoreversion

[Icons]
Name: "{group}\GoPrevis"; Filename: "{app}\GoPrevis.exe"; WorkingDir: "{app}"
Name: "{group}\User guide"; Filename: "{app}\GoPrevis-User-Guide-EN.pdf"; WorkingDir: "{app}"
Name: "{userdesktop}\GoPrevis"; Filename: "{app}\GoPrevis.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[UninstallDelete]
Type: files; Name: "{app}\tools\mcp\GoPrevis.Mcp.exe"
Type: files; Name: "{app}\tools\mcp\goprevis-mcp.exe"
Type: dirifempty; Name: "{app}\tools\mcp"

[Registry]
Root: HKCU; Subkey: "Software\Classes\GoPrevis.Project"; ValueType: string; ValueName: ""; ValueData: "GoPrevis project"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\GoPrevis.Project\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\GoPrevis.exe"",0"
Root: HKCU; Subkey: "Software\Classes\GoPrevis.Project\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\GoPrevis.exe"" -- ""--open=%1"""
Root: HKCU; Subkey: "Software\Classes\GoPrevis.Archive"; ValueType: string; ValueName: ""; ValueData: "GoPrevis scene archive"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\GoPrevis.Archive\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\GoPrevis.exe"",0"
Root: HKCU; Subkey: "Software\Classes\GoPrevis.Archive\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\GoPrevis.exe"" -- ""--open=%1"""
Root: HKCU; Subkey: "Software\Classes\.goprevis"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.goprevis\OpenWithProgids"; ValueType: string; ValueName: "GoPrevis.Project"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.goprevispack"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.goprevispack\OpenWithProgids"; ValueType: string; ValueName: "GoPrevis.Archive"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty

[Run]
Filename: "{app}\GoPrevis.exe"; WorkingDir: "{app}"; Description: "Launch GoPrevis"; Flags: nowait postinstall skipifsilent

[Code]
#include "McpCommand.iss"
#include "PythonEnvironment.iss"
#include "PythonPage.iss"

procedure OfferDefault(const Extension, ProgId: String);
var
  Existing: String;
begin
  { Respect existing associations in the merged per-user / machine view. }
  if not RegQueryStringValue(HKCR, Extension, '', Existing) or (Existing = '') then
    RegWriteStringValue(HKCU, 'Software\Classes\' + Extension, '', ProgId);
end;

procedure ReleaseDefault(const Extension, ProgId: String);
var
  Key, Existing: String;
begin
  Key := 'Software\Classes\' + Extension;
  if RegQueryStringValue(HKCU, Key, '', Existing) and (CompareText(Existing, ProgId) = 0) then
    RegDeleteValue(HKCU, Key, '');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    RegisterMcpDirectory;
    OfferDefault('.goprevis', 'GoPrevis.Project');
    OfferDefault('.goprevispack', 'GoPrevis.Archive');
    RunSelectedPythonSetup;
  end;
  if CurStep = ssDone then FinishMcpCommands;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CheckPythonChoice;
  Result := PrepareMcpCommands;
end;

procedure DeinitializeSetup;
begin
  RollbackMcpCommands;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    RemoveManagedPython;
    RetireInstalledMcpCommands;
    RemoveOwnedMcpDirectory;
    ReleaseDefault('.goprevis', 'GoPrevis.Project');
    ReleaseDefault('.goprevispack', 'GoPrevis.Archive');
  end;
end;
