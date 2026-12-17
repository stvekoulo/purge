[Code]
function IsPurgeUpdate: Boolean;
begin
  Result := ExpandConstant('{param:PURGEUPDATE|0}') = '1';
end;

function OpenProcess(Access: LongWord; InheritHandle: Boolean; ProcessId: LongWord): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: LongWord): LongWord;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

// In-app update only, and before Inno checks AppMutex: wait for the Purge that
// launched this setup to exit, then close a leftover instance of this same user
// (tray icon) so its binaries are not locked. A manual install never kills
// Purge: AppMutex asks the user to close it instead.
function InitializeSetup(): Boolean;
var
  ParentId: Integer;
  Parent: THandle;
  ResultCode: Integer;
begin
  Result := True;
  if not IsPurgeUpdate then Exit;
  ParentId := StrToIntDef(ExpandConstant('{param:PURGEPID|0}'), 0);
  if ParentId > 0 then
  begin
    Parent := OpenProcess($00100000, False, ParentId);
    if Parent <> 0 then
    begin
      try
        if WaitForSingleObject(Parent, 30000) <> 0 then
        begin
          MsgBox('Fermez Purge puis réessayez. / Close Purge and try again.', mbError, MB_OK);
          Result := False;
          Exit;
        end;
      finally
        CloseHandle(Parent);
      end;
    end;
  end;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Purge.exe /T /FI "USERNAME eq ' + GetUserNameString + '"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(500);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Purge.exe /T', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(500);
  end;
end;
