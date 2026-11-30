{ The path marker records precisely the entry this installation owns.
  An installation whose directory was already on PATH leaves it user-owned. }
const
  EnvironmentKey = 'Environment';
  McpStateKey = 'Software\Petr Sajner\GoPrevis\Installer';
  McpDirectoryValue = 'McpDirectoryAddedToPath';
  MissingPathValue = 'CreatedUserPath';

function WinRegGetValue(Key: LongWord; SubKey, ValueName: String; Flags: LongWord;
  var ValueType: LongWord; Data: LongWord; var Size: LongWord): Longint;
  external 'RegGetValueW@advapi32.dll stdcall';

function ReplaceMcpFile(Target, Staged, Backup: String; Flags, Exclude, Reserved: LongWord): Boolean;
  external 'ReplaceFileW@kernel32.dll stdcall';

type
  TMcpPublication = record
    Target, Staged, Backup: String;
    Installed: Boolean;
  end;

var
  PrimaryCommand, AliasCommand: TMcpPublication;
  PreparedDirectory: String;

function McpDirectory: String;
begin
  Result := ExpandConstant('{app}\tools\mcp');
end;

function AdjacentName(const Target, Suffix: String): String;
var
  Prefix: String;
  I: Integer;
begin
  Prefix := ExtractFileDir(Target) + '\~goprevis-mcp-' + ExtractFileName(Target) + '-';
  I := 0;
  repeat
    I := I + 1;
    Result := Prefix + IntToStr(I) + Suffix;
  until not FileOrDirExists(Result);
end;

procedure RetireMcpFile(const Path: String);
var
  Retired: String;
begin
  if (Path = '') or not FileExists(Path) then Exit;
  if DeleteFile(Path) then Exit;
  { Windows permits renaming an active image, but may deny deletion until
    the old process exits. Leave it under an installer-owned cleanup name. }
  Retired := AdjacentName(Path, '.retired');
  if not RenameFile(Path, Retired) then Log('Could not retire ' + Path);
end;

procedure CleanRetiredMcpFiles(const Directory: String);
var
  Entry: TFindRec;
begin
  if not FindFirst(Directory + '\~goprevis-mcp-*.retired', Entry) then Exit;
  try
    repeat
      if (Entry.Attributes and FILE_ATTRIBUTE_DIRECTORY) = 0 then
        DeleteFile(Directory + '\' + Entry.Name);
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

function PublishMcpFile(const Payload, Target: String; var FileState: TMcpPublication): String;
var
  ErrorCode: Integer;
begin
  Result := '';
  FileState.Target := Target;
  FileState.Staged := AdjacentName(Target, '.incoming');
  FileState.Backup := '';
  FileState.Installed := False;
  if CopyFile(Payload, FileState.Staged, True) then begin
    if FileExists(Target) then begin
      FileState.Backup := AdjacentName(Target, '.rollback');
      { The explicit backup permits replacing a mapped executable. The new
        image remains separate from its other public name, so an immediately
        reconnecting client cannot lock the staging file for the second swap. }
      if ReplaceMcpFile(Target, FileState.Staged, FileState.Backup, 0, 0, 0) then
        FileState.Installed := True;
    end else
      FileState.Installed := RenameFile(FileState.Staged, Target);
  end;
  if not FileState.Installed then begin
    ErrorCode := DLLGetLastError;
    Result := 'Setup could not update the GoPrevis MCP command at ' + Target + '.' + #13#10 +
      SysErrorMessage(ErrorCode) + ' (' + IntToStr(ErrorCode) + ').';
  end;
end;

procedure RestoreMcpFile(var FileState: TMcpPublication);
var
  BackupExists: Boolean;
begin
  if FileState.Target = '' then Exit;
  BackupExists := (FileState.Backup <> '') and FileExists(FileState.Backup);
  if FileState.Installed then RetireMcpFile(FileState.Target);
  { Recover the original name even on a partial ReplaceFileW failure. }
  if BackupExists and not FileExists(FileState.Target) then begin
    if not RenameFile(FileState.Backup, FileState.Target) then
      Log('Previous MCP command is retained at ' + FileState.Backup);
  end;
  if FileState.Staged <> '' then DeleteFile(FileState.Staged);
  FileState.Target := '';
end;

procedure RollbackMcpCommands;
begin
  RestoreMcpFile(AliasCommand);
  RestoreMcpFile(PrimaryCommand);
  PreparedDirectory := '';
end;

function PrepareMcpCommands: String;
var
  Directory, Payload: String;
begin
  Directory := McpDirectory;
  Result := '';
  if (PreparedDirectory <> '') and (CompareText(PreparedDirectory, Directory) = 0) then Exit;
  RollbackMcpCommands;
  try
    if not ForceDirectories(Directory) then begin
      Result := 'Unable to create the GoPrevis MCP installation folder: ' + Directory;
      Exit;
    end;
    CleanRetiredMcpFiles(Directory);
    ExtractTemporaryFile('GoPrevis.Mcp.exe');
    Payload := ExpandConstant('{tmp}\GoPrevis.Mcp.exe');
    Result := PublishMcpFile(Payload, Directory + '\GoPrevis.Mcp.exe', PrimaryCommand);
    if Result = '' then
      Result := PublishMcpFile(Payload, Directory + '\goprevis-mcp.exe', AliasCommand);
    if Result = '' then PreparedDirectory := Directory;
  except
    Result := GetExceptionMessage;
  end;
  if Result <> '' then RollbackMcpCommands;
end;

procedure FinishMcpCommands;
begin
  RetireMcpFile(PrimaryCommand.Backup);
  RetireMcpFile(AliasCommand.Backup);
  PrimaryCommand.Target := '';
  AliasCommand.Target := '';
  PreparedDirectory := '';
end;

procedure RetireInstalledMcpCommands;
begin
  CleanRetiredMcpFiles(McpDirectory);
  RetireMcpFile(McpDirectory + '\goprevis-mcp.exe');
  RetireMcpFile(McpDirectory + '\GoPrevis.Mcp.exe');
end;

function ComparableDirectory(const Entry: String): String;
begin
  Result := RemoveBackslashUnlessRoot(RemoveQuotes(Trim(Entry)));
end;

function FindPathEntry(const Value, Directory: String; var Start, Count: Integer): Boolean;
var
  First, Last: Integer;
  Wanted: String;
begin
  Result := False;
  First := 1;
  Wanted := ComparableDirectory(Directory);
  while First <= Length(Value) do begin
    Last := First;
    while (Last <= Length(Value)) and (Value[Last] <> ';') do Last := Last + 1;
    if CompareText(ComparableDirectory(Copy(Value, First, Last - First)), Wanted) = 0 then begin
      Start := First;
      Count := Last - First;
      Result := True;
      Exit;
    end;
    First := Last + 1;
  end;
end;

function WriteUserPath(const Value: String): Boolean;
var
  ValueType, Size: LongWord;
  Status: Longint;
begin
  { RRF_NOEXPAND preserves REG_EXPAND_SZ and the user's literal %variables%. }
  ValueType := 0;
  Size := 0;
  Status := WinRegGetValue(HKCU, EnvironmentKey, 'Path', $10000006, ValueType, 0, Size);
  if (Status = 2) or ((Status = 0) and (ValueType = 2)) then
    Result := RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', Value)
  else if (Status = 0) and (ValueType = 1) then
    Result := RegWriteStringValue(HKCU, EnvironmentKey, 'Path', Value)
  else
    Result := False;
end;

procedure RemoveOwnedMcpDirectory;
var
  Directory, Value: String;
  Start, Count: Integer;
  CreatedPath: Cardinal;
begin
  if not RegQueryStringValue(HKCU, McpStateKey, McpDirectoryValue, Directory) then Exit;
  if RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Value) and FindPathEntry(Value, Directory, Start, Count) then begin
    if Start > 1 then begin
      Start := Start - 1;
      Count := Count + 1;
    end else if Count < Length(Value) then
      Count := Count + 1;
    Delete(Value, Start, Count);
    if (Value = '') and RegQueryDWordValue(HKCU, McpStateKey, MissingPathValue, CreatedPath) and (CreatedPath <> 0) then
      RegDeleteValue(HKCU, EnvironmentKey, 'Path')
    else if not WriteUserPath(Value) then begin
      Log('Could not remove GoPrevis from the user PATH.');
      Exit;
    end;
  end;
  RegDeleteValue(HKCU, McpStateKey, McpDirectoryValue);
  RegDeleteValue(HKCU, McpStateKey, MissingPathValue);
  RegDeleteKeyIfEmpty(HKCU, McpStateKey);
end;

procedure RegisterMcpDirectory;
var
  Directory, Value, Previous: String;
  Start, Count: Integer;
  CreatedPath: Cardinal;
begin
  Directory := ExpandConstant('{app}\tools\mcp');
  if RegQueryStringValue(HKCU, McpStateKey, McpDirectoryValue, Previous) and
    (CompareText(ComparableDirectory(Previous), ComparableDirectory(Directory)) <> 0) then RemoveOwnedMcpDirectory;
  CreatedPath := 0;
  if not RegValueExists(HKCU, EnvironmentKey, 'Path') then CreatedPath := 1;
  Value := '';
  if (CreatedPath = 0) and not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Value) then begin
    Log('Cannot read the user PATH. Configure the MCP client with the absolute executable path.');
    Exit;
  end;
  if FindPathEntry(Value, Directory, Start, Count) then Exit;
  if Value <> '' then Value := Value + ';';
  if not WriteUserPath(Value + Directory) then begin
    Log('Cannot update the user PATH. Configure the MCP client with the absolute executable path.');
    Exit;
  end;
  RegWriteStringValue(HKCU, McpStateKey, McpDirectoryValue, Directory);
  RegWriteDWordValue(HKCU, McpStateKey, MissingPathValue, CreatedPath);
end;
