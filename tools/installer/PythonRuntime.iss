; The full installer retains this offline component so a portable or installed
; editor can add or repair its environment while GoPrevis remains open.
[Setup]
AppId=PetrSajner.GoPrevis.Python
AppName=GoPrevis Python environment
AppVersion={#AppVersion}
AppPublisher=Petr Sajner
VersionInfoVersion={#AppVersion}.0
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DefaultDirName={code:DefaultGoPrevisDirectory}
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
Uninstallable=no
CreateUninstallRegKey=no
CloseApplications=no
RestartApplications=no
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
OutputBaseFilename=GoPrevis-Python-Setup
SetupIconFile={#GoPrevisIcon}
SetupMutex=GoPrevisPythonEnvironmentInstall

[Files]
Source: "{#PythonRuntimeDir}\*"; DestDir: "{app}\tools\python"; Flags: ignoreversion recursesubdirs createallsubdirs

[Code]
#include "PythonEnvironment.iss"

var
  RuntimeStarted, RuntimeComplete, HadPrevious, RuntimeFailed: Boolean;
  PreviousState: Integer;

function DefaultGoPrevisDirectory(Param: String): String;
begin
  Result := ExtractFileDir(ExtractFileDir(ExtractFileDir(ExpandConstant('{srcexe}'))));
end;

function RuntimeBackup: String;
begin
  Result := ExpandConstant('{app}\tools\~goprevis-python.previous');
end;

function RemoveRuntimeTree(const Directory: String): Boolean;
begin
  Result := not DirExists(Directory);
  if Result then Exit;
  if (CompareText(Directory, PythonFolder) <> 0) and (CompareText(Directory, RuntimeBackup) <> 0) then Exit;
  if not IsOwnedPython(Directory) or IsReparseFolder(Directory) then Exit;
  Result := DelTree(Directory, True, True, True);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Directory, Backup: String;
begin
  Result := '';
  if RuntimeStarted then Exit;
  Directory := PythonFolder;
  Backup := RuntimeBackup;
  if not FileExists(ExpandConstant('{app}\GoPrevis.exe')) then begin
    Result := 'Choose a GoPrevis installation containing GoPrevis.exe.';
    Exit;
  end;
  if IsReparseFolder(ExpandConstant('{app}\tools')) or IsReparseFolder(Directory) or IsReparseFolder(Backup) then begin
    Result := 'A linked Python installation folder cannot be replaced.';
    Exit;
  end;
  if DirExists(Backup) then begin
    if IsOwnedPython(Directory) and FileExists(Directory + '\.goprevis-python-verified') then begin
      if not RemoveRuntimeTree(Backup) then
        Result := 'Close running Python jobs so Setup can retire the previous environment.';
    end else if not IsOwnedPython(Backup) or not RemoveRuntimeTree(Directory) or not RenameFile(Backup, Directory) then
      Result := 'The previous Python installation could not be restored. Close running Python jobs and retry.';
    if Result <> '' then
      Exit;
  end;
  HadPrevious := DirExists(Directory);
  if HadPrevious then begin
    if not IsOwnedPython(Directory) then begin
      Result := 'The Python folder is already in use by a different installation: ' + Directory;
      Exit;
    end;
    if not RenameFile(Directory,Backup) then begin
      Result := 'The Python environment is in use. Close its running scripts and try again.';
      Exit;
    end;
  end;
  RuntimeStarted := True;
  if not ForceDirectories(Directory) or not SaveStringToFile(Directory + '\' + PythonOwnerFile, PythonOwnerText, False) then
    Result := 'The Python installation folder could not be created.';
end;

procedure CurStepChanged(Step: TSetupStep);
var
  Code: Integer;
  Directory: String;
begin
  if Step <> ssPostInstall then Exit;
  Directory := PythonFolder;
  WizardForm.StatusLabel.Caption := 'Creating the Python virtual environment and testing its packages…';
  WizardForm.StatusLabel.Update;
  if ExecAndLogOutput(Directory + '\base\python.exe', '-I -B "' + Directory + '\manage_runtime.py" install',
      Directory, SW_HIDE, ewWaitUntilTerminated, Code, nil) and (Code = 0) and
      (PythonHealth(Directory) = PythonReady) and
      SaveStringToFile(Directory + '\.goprevis-python-verified', 'OK', False) then begin
    RuntimeComplete := True;
    if HadPrevious and not RemoveRuntimeTree(RuntimeBackup) then
      Log('The previous environment is still in use. It will be retired during later maintenance.');
    Log('Verified the private Python virtual environment and packages.');
  end else begin
    RuntimeFailed := True;
    Log('The Python environment could not be provisioned. Code: ' + IntToStr(Code));
  end;
end;

procedure DeinitializeSetup;
begin
  if RuntimeStarted and not RuntimeComplete then begin
    if RemoveRuntimeTree(PythonFolder) and HadPrevious then
      if not RenameFile(RuntimeBackup, PythonFolder) then
        Log('Previous Python environment retained at ' + RuntimeBackup);
  end;
end;

procedure CurPageChanged(Id: Integer);
begin
  if Id = wpReady then begin
    PreviousState := PythonHealth(PythonFolder);
    WizardForm.ReadyMemo.Text := 'Environment status: ' + PythonStatusText(PreviousState) + #13#10#13#10 +
      '{#RuntimeLabel} (64-bit)' + #13#10 + PythonFolder + #13#10#13#10 +
      'Setup will create a private virtual environment and check its packages. Close any scripts using the existing environment before continuing.';
    if PreviousState = PythonMissing then WizardForm.NextButton.Caption := '&Install environment'
    else WizardForm.NextButton.Caption := '&Repair environment';
  end;
  if Id = wpFinished then begin
    if RuntimeFailed then WizardForm.FinishedLabel.Caption := 'Setup could not create a working Python environment. Close any scripts using this environment and run the repair again.'
    else WizardForm.FinishedLabel.Caption := 'The GoPrevis virtual environment is ready. Python, NumPy, Pillow and the GoPrevis SDK passed their checks.';
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if RuntimeFailed then Result := 20 else Result := 0;
end;
