var
  PythonPage: TWizardPage;
  PythonStatus, PythonChoice: TNewStaticText;
  PythonSelect, PythonSkip: TNewButton;
  PythonCheckedDir: String;
  PythonState: Integer;
  PythonRequested, PythonFailed: Boolean;

function PythonPageLabel(Top, Height: Integer; const Text: String): TNewStaticText;
begin
  Result := TNewStaticText.Create(PythonPage);
  Result.Parent := PythonPage.Surface;
  Result.AutoSize := False;
  Result.WordWrap := True;
  Result.SetBounds(0, ScaleY(Top), PythonPage.SurfaceWidth, ScaleY(Height));
  Result.Caption := Text;
end;

procedure ShowPythonChoice;
begin
  PythonStatus.Caption := 'Environment status: ' + PythonStatusText(PythonState);
  if PythonState = PythonReady then begin
    PythonSelect.Caption := 'Repair environment';
    PythonSkip.Caption := 'Keep current environment';
  end else begin
    if PythonState = PythonMissing then PythonSelect.Caption := 'Install environment'
    else PythonSelect.Caption := 'Repair environment';
    PythonSkip.Caption := 'Skip for now';
  end;
  if PythonRequested then begin
    if PythonState = PythonMissing then PythonChoice.Caption := 'Selected: install with GoPrevis.'
    else PythonChoice.Caption := 'Selected: rebuild the GoPrevis Python environment.';
  end else if PythonState = PythonReady then PythonChoice.Caption := 'Selected: keep the current environment.'
  else PythonChoice.Caption := 'Selected: skip this component. You can install it later.';
  PythonSkip.Enabled := PythonRequested;
end;

procedure SelectPython(Sender: TObject);
begin
  PythonRequested := Sender = PythonSelect;
  ShowPythonChoice;
end;

procedure CheckPythonChoice;
var
  Mode, Directory: String;
begin
  Directory := PythonFolder;
  if CompareText(PythonCheckedDir, Directory) = 0 then Exit;
  PythonCheckedDir := Directory;
  PythonState := PythonHealth(Directory);
  Mode := Lowercase(ExpandConstant('{param:PYTHONRUNTIME|auto}'));
  if Mode = 'yes' then PythonRequested := True
  else if Mode = 'no' then PythonRequested := False
  else if PythonState = PythonReady then PythonRequested := False
  else if (PythonState = PythonMissing) and (CompareText(GetPreviousData('PythonDirectory',''),Directory) = 0) then
    PythonRequested := GetPreviousData('PythonPreference','yes') <> 'no'
  else PythonRequested := True;
  Log('GoPrevis Python state: ' + PythonStatusText(PythonState));
  ShowPythonChoice;
end;

procedure InitializePythonPage;
begin
  PythonPage := CreateCustomPage(wpSelectDir, 'Python environment',
    'Choose whether to install the private environment used for scripting.');
  PythonPageLabel(0, 36, 'Python, NumPy, Pillow and the GoPrevis SDK run in a virtual environment inside GoPrevis. All installation files are included for offline use.');
  PythonStatus := PythonPageLabel(42, 18, '');
  PythonStatus.Font.Style := [fsBold];
  PythonPageLabel(61, 26, '{#RuntimeLabel} (64-bit)');
  PythonSelect := TNewButton.Create(PythonPage);
  PythonSelect.Parent := PythonPage.Surface;
  PythonSelect.SetBounds(0, ScaleY(95), ScaleX(128), ScaleY(24));
  PythonSelect.OnClick := @SelectPython;
  PythonSkip := TNewButton.Create(PythonPage);
  PythonSkip.Parent := PythonPage.Surface;
  PythonSkip.SetBounds(ScaleX(136), ScaleY(95), ScaleX(164), ScaleY(24));
  PythonSkip.OnClick := @SelectPython;
  PythonChoice := PythonPageLabel(130, 38, '');
end;

procedure RunSelectedPythonSetup;
var
  Code: Integer;
  RuntimeSetup: String;
begin
  if not PythonRequested then Exit;
  RuntimeSetup := ExpandConstant('{app}\tools\runtime-setup\GoPrevis-Python-Setup.exe');
  ForceDirectories(ExpandConstant('{localappdata}\GoPrevis'));
  WizardForm.StatusLabel.Caption := 'Installing and checking the private Python environment…';
  WizardForm.StatusLabel.Update;
  PythonFailed := not Exec(RuntimeSetup, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="' +
    ExpandConstant('{app}') + '" /LOG="' + ExpandConstant('{localappdata}\GoPrevis\python-setup.log') + '"',
    ExtractFileDir(RuntimeSetup), SW_HIDE, ewWaitUntilTerminated, Code);
  if not PythonFailed then PythonFailed := Code <> 0;
  if not PythonFailed then PythonFailed := PythonHealth(PythonFolder) <> PythonReady;
  if PythonFailed then Log('Private Python setup failed. Maintenance exit code: ' + IntToStr(Code))
  else begin
    PythonState := PythonReady;
    Log('GoPrevis Python environment is ready.');
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if PythonFailed then Result := 20 else Result := 0;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey,'PythonDirectory',PythonFolder);
  if PythonRequested or (PythonState = PythonReady) then SetPreviousData(PreviousDataKey,'PythonPreference','yes')
  else SetPreviousData(PreviousDataKey,'PythonPreference','no');
end;

procedure InitializeWizard;
begin
  InitializePythonPage;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = PythonPage.ID then CheckPythonChoice;
  if (CurPageID = wpFinished) and PythonRequested then begin
    if PythonFailed then WizardForm.FinishedLabel.Caption := 'GoPrevis is installed. The Python environment needs repair. Close any running Python jobs and use Install / Repair in the Python environment settings. Details are in ' +
      ExpandConstant('{localappdata}\GoPrevis\python-setup.log') + '.'
    else WizardForm.FinishedLabel.Caption := WizardForm.FinishedLabel.Caption + #13#10 + #13#10 +
      'The private Python environment is ready.';
  end;
end;

procedure RemoveManagedPython;
var
  ToolsDirectory, Directory: String;
  I: Integer;
begin
  { A venv can be installed later, after the main uninstall log was created. }
  ToolsDirectory := ExpandConstant('{app}\tools');
  if IsReparseFolder(ToolsDirectory) then Exit;
  for I := 0 to 1 do begin
    if I = 0 then Directory := ToolsDirectory + '\python'
    else Directory := ToolsDirectory + '\~goprevis-python.previous';
    if not IsReparseFolder(Directory) and IsOwnedPython(Directory) then begin
      if not DelTree(Directory, True, True, True) then
        Log('Could not completely remove the managed Python environment at ' + Directory);
    end;
  end;
end;
