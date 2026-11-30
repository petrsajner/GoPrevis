{ The path marker records precisely the entry this installation owns.
  An installation whose directory was already on PATH leaves it user-owned. }
const
  EnvironmentKey = 'Environment';
  McpStateKey = 'Software\Petr Sajner\GoPrevis\Installer';
  McpDirectoryValue = 'McpDirectoryAddedToPath';
  MissingPathValue = 'CreatedUserPath';

function WinCreateHardLink(ExistingLink, Target: String; SecurityAttributes: LongWord): Boolean;
  external 'CreateHardLinkW@kernel32.dll stdcall';
function WinRegGetValue(Key: LongWord; SubKey, ValueName: String; Flags: LongWord;
  var ValueType: LongWord; Data: LongWord; var Size: LongWord): Longint;
  external 'RegGetValueW@advapi32.dll stdcall';

procedure InstallMcpCommand;
var
  Target, Alias: String;
begin
  Target := ExpandConstant('{app}\tools\mcp\GoPrevis.Mcp.exe');
  Alias := ExpandConstant('{app}\tools\mcp\goprevis-mcp.exe');
  if FileExists(Alias) and not DeleteFile(Alias) then
    RaiseException('Close running GoPrevis MCP clients and run Setup again.');
  { NTFS aliases share the single-file runtime. Other filesystems can use a copy. }
  if not WinCreateHardLink(Alias, Target, 0) then
    if not CopyFile(Target, Alias, True) then RaiseException('Could not install the GoPrevis MCP command.');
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
