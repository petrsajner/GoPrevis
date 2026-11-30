{ This routine is shared by the main installer and the portable maintenance installer. }
const
  PythonReady = 1;
  PythonMissing = 2;
  PythonRepair = 3;
  PythonOwnerFile = '.goprevis-private-python';
  PythonOwnerText = 'GoPrevis private Python environment v1';

function PythonFolder: String;
begin
  Result := AddBackslash(WizardDirValue) + 'tools\python';
end;

function IsOwnedPython(const Directory: String): Boolean;
var
  Text: AnsiString;
begin
  Result := LoadStringFromFile(AddBackslash(Directory) + PythonOwnerFile, Text) and
    (Trim(String(Text)) = PythonOwnerText);
end;

function IsReparseFolder(const Directory: String): Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if FindFirst(Directory, Found) then begin
    Result := (Found.Attributes and $400) <> 0;
    FindClose(Found);
  end;
end;

function PythonHealth(const Directory: String): Integer;
var
  Python, Check, Manifest: String;
  Code: Integer;
begin
  if not DirExists(Directory) then begin
    Result := PythonMissing;
    Exit;
  end;
  Result := PythonRepair;
  Python := Directory + '\venv\Scripts\python.exe';
  Check := Directory + '\check_runtime.py';
  Manifest := Directory + '\runtime.json';
  if not (FileExists(Python) and FileExists(Check) and FileExists(Manifest)) then Exit;
  try
    if (CompareText(GetSHA256OfFile(Manifest), '{#ManifestHash}') <> 0) or
       (CompareText(GetSHA256OfFile(Check), '{#CheckHash}') <> 0) then Exit;
    if Exec(Python, '-I -B "' + Check + '"', Directory, SW_HIDE, ewWaitUntilTerminated, Code) and
       (Code = 0) then Result := PythonReady;
  except
    Log('Python health check could not run: ' + GetExceptionMessage);
  end;
end;

function PythonStatusText(State: Integer): String;
begin
  case State of
    PythonReady: Result := 'Ready';
    PythonMissing: Result := 'Not installed';
  else
    Result := 'Needs installation or repair';
  end;
end;
