#define Name "TV Scheduler Pro Windows"
#define Exe "TVSchedulerPro.exe"
#ifndef BuildNumber
#define BuildNumber "0"
#endif
#define VersionText "1.0." + BuildNumber
[Setup]
AppId=TVSPWindows
AppName={#Name}
AppPublisher=John Calvi
AppVersion={#VersionText}
VersionInfoProductName=TV Scheduler Pro
VersionInfoCompany=John Calvi
VersionInfoCopyright=Copyright (c) 2026 John Calvi
VersionInfoProductVersion={#VersionText}.0
VersionInfoVersion={#VersionText}.0
DefaultDirName={autopf}\TVSP Windows
DisableWelcomePage=no
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
PrivilegesRequired=admin
WizardStyle=modern
SetupIconFile=Artwork\tvsp.ico
UninstallDisplayIcon={app}\{#Exe}
OutputDir=installer
OutputBaseFilename=TVSchedulerPro-Setup-x64
Compression=lzma2
SolidCompression=yes
CloseApplications=no
RestartApplications=no
ChangesEnvironment=no
[Tasks]
Name: "startup"; Description: "Start the tray icon at sign-in for all users"; GroupDescription: "Windows tray"
[Files]
Source: "dist\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\NOTICE.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\PRIVACY.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\CODE_SIGNING.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\SOURCE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\{#Exe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\Classic\*"; DestDir: "{app}\Classic"; Flags: recursesubdirs ignoreversion
Source: "dist\win\*"; DestDir: "{app}\win"; Flags: recursesubdirs ignoreversion; Excludes: "Tray.ps1"
[Icons]
Name: "{commonprograms}\{#Name}"; Filename: "{app}\{#Exe}"; Parameters: "--tray"; Flags: runminimized
Name: "{commonstartup}\{#Name}"; Filename: "{app}\{#Exe}"; Parameters: "--tray --startup"; Tasks: startup; Flags: runminimized
Name: "{commonprograms}\{#Name} Main Page"; Filename: "{app}\{#Exe}"; Parameters: "-open_home"; Flags: runminimized
Name: "{commonprograms}\{#Name} Configuration"; Filename: "{app}\{#Exe}"; Parameters: "-open_config"; Flags: runminimized
[InstallDelete]
Type: files; Name: "{app}\Classic\images\logo.png"
; Superseded Classic artwork. Leave unrelated PNGs and the shared logo alone.
Type: files; Name: "{app}\Classic\images\classic\+5.png"
Type: files; Name: "{app}\Classic\images\classic\ManageFiles.png"
Type: files; Name: "{app}\Classic\images\classic\RunTask.png"
Type: files; Name: "{app}\Classic\images\classic\add.png"
Type: files; Name: "{app}\Classic\images\classic\addsch.png"
Type: files; Name: "{app}\Classic\images\classic\auto-delete.png"
Type: files; Name: "{app}\Classic\images\classic\auto_add.png"
Type: files; Name: "{app}\Classic\images\classic\back.png"
Type: files; Name: "{app}\Classic\images\classic\backup.png"
Type: files; Name: "{app}\Classic\images\classic\capture.png"
Type: files; Name: "{app}\Classic\images\classic\cardsetup.png"
Type: files; Name: "{app}\Classic\images\classic\delete.png"
Type: files; Name: "{app}\Classic\images\classic\disk.png"
Type: files; Name: "{app}\Classic\images\classic\down01.png"
Type: files; Name: "{app}\Classic\images\classic\edit.png"
Type: files; Name: "{app}\Classic\images\classic\email.png"
Type: files; Name: "{app}\Classic\images\classic\epg.png"
Type: files; Name: "{app}\Classic\images\classic\exclaim.png"
Type: files; Name: "{app}\Classic\images\classic\export.png"
Type: files; Name: "{app}\Classic\images\classic\files.png"
Type: files; Name: "{app}\Classic\images\classic\general.png"
Type: files; Name: "{app}\Classic\images\classic\help.png"
Type: files; Name: "{app}\Classic\images\classic\home.png"
Type: files; Name: "{app}\Classic\images\classic\import.png"
Type: files; Name: "{app}\Classic\images\classic\info.png"
Type: files; Name: "{app}\Classic\images\classic\log.png"
Type: files; Name: "{app}\Classic\images\classic\multipath.png"
Type: files; Name: "{app}\Classic\images\classic\next-schedule.png"
Type: files; Name: "{app}\Classic\images\classic\now_next.png"
Type: files; Name: "{app}\Classic\images\classic\pattern.png"
Type: files; Name: "{app}\Classic\images\classic\play.png"
Type: files; Name: "{app}\Classic\images\classic\recording-live.png"
Type: files; Name: "{app}\Classic\images\classic\reload.png"
Type: files; Name: "{app}\Classic\images\classic\schedule.png"
Type: files; Name: "{app}\Classic\images\classic\search.png"
Type: files; Name: "{app}\Classic\images\classic\settings.png"
Type: files; Name: "{app}\Classic\images\classic\showchildren.png"
Type: files; Name: "{app}\Classic\images\classic\skip.png"
Type: files; Name: "{app}\Classic\images\classic\source.png"
Type: files; Name: "{app}\Classic\images\classic\stop.png"
Type: files; Name: "{app}\Classic\images\classic\stopitem.png"
Type: files; Name: "{app}\Classic\images\classic\system-info.png"
Type: files; Name: "{app}\Classic\images\classic\tick.png"
Type: files; Name: "{app}\Classic\images\classic\up01.png"
Type: files; Name: "{app}\Classic\images\classic\watch.png"
; Retire only the files shipped in the build 236 private helper folder.
Type: files; Name: "{app}\win\ffmpeg\ffmpeg.exe"
Type: files; Name: "{app}\win\ffmpeg\x264.tar.gz"
Type: files; Name: "{app}\win\ffmpeg\COPYING.GPLv2"
Type: files; Name: "{app}\win\ffmpeg\x264-COPYING"
Type: files; Name: "{app}\win\ffmpeg\COPYING.LGPLv2.1"
Type: files; Name: "{app}\win\ffmpeg\ffmpeg-7.1.6.tar.xz"
Type: files; Name: "{app}\win\ffmpeg\build-ffmpeg.sh"
Type: dirifempty; Name: "{app}\win\ffmpeg"
Type: files; Name: "{app}\Classic\css\epgChannels.css"
Type: files; Name: "{app}\Classic\docs\popup\Schedule.aaChanName.html"
Type: files; Name: "{app}\Classic\docs\popup\email.from.html"
Type: files; Name: "{app}\Classic\docs\popup\email.from.name.html"
Type: files; Name: "{app}\Classic\docs\popup\email.server.html"
Type: files; Name: "{app}\Classic\docs\popup\email.to.html"
Type: files; Name: "{app}\Classic\docs\popup\path.data.html"
Type: files; Name: "{app}\Classic\docs\popup\path.httproot.html"
Type: files; Name: "{app}\Classic\docs\popup\path.template.html"
Type: files; Name: "{app}\Classic\docs\popup\path.theme.html"
Type: files; Name: "{app}\Classic\templates\ArchiveItemInfo.html"
Type: files; Name: "{app}\Classic\templates\ArchiveTaskList.html"
Type: files; Name: "{app}\Classic\templates\ArchivedTaskOutPut.html"
Type: files; Name: "{app}\Classic\templates\CapturePathsAvailable.html"
Type: files; Name: "{app}\Classic\templates\CardSetup.html"
Type: files; Name: "{app}\Classic\templates\EmailOptions.html"
Type: files; Name: "{app}\Classic\templates\RunCommand.html"
Type: files; Name: "{app}\Classic\templates\RunningTaskList.html"
Type: files; Name: "{app}\Classic\templates\ShowThemes.html"
Type: files; Name: "{app}\Classic\templates\TaskList.html"
Type: files; Name: "{app}\Classic\templates\TaskOutPut.html"
Type: files; Name: "{app}\Classic\templates\channel-countrylist.html"
Type: files; Name: "{app}\Classic\templates\channel-regionlist.html"
Type: files; Name: "{app}\Classic\templates\channel-stationlist.html"
Type: files; Name: "{app}\Classic\templates\channelrescan.html"
Type: files; Name: "{app}\Classic\templates\channelscan.html"
Type: files; Name: "{app}\Classic\templates\childlist.html"
Type: files; Name: "{app}\Classic\templates\epg-autoAddAddConfirmation.html"
Type: files; Name: "{app}\Classic\templates\epg-mapping.html"
Type: files; Name: "{app}\Classic\templates\epg-matchLists.html"
Type: files; Name: "{app}\Classic\templates\epg-nownext.html"
Type: files; Name: "{app}\Classic\templates\epg-questionDelete.html"
Type: files; Name: "{app}\Classic\templates\epg-reload.html"
Type: files; Name: "{app}\Classic\templates\epg-rescan.html"
Type: files; Name: "{app}\Classic\templates\epg-sourceSettings.html"
Type: files; Name: "{app}\Classic\templates\error.html"
Type: files; Name: "{app}\Classic\templates\schedulelist.html"
Type: files; Name: "{app}\Classic\themes\calvi\xsl\epg-guide.xsl"
Type: files; Name: "{app}\Classic\themes\calvi\xsl\kb-redo.xsl"
Type: files; Name: "{app}\Classic\themes\calvi\xsl\kb-root.xsl"
Type: files; Name: "{app}\Classic\themes\calvi\xsl\kb-searchtest.xsl"
Type: files; Name: "{app}\Classic\themes\calvi\xsl\kb-showlog.xsl"
Type: files; Name: "{app}\Classic\themes\calvi\xsl\target.urls"
Type: files; Name: "{app}\Classic\xsl\status.xsl"
Type: files; Name: "{app}\Classic\xsl\epg-Horizontal.xsl"
Type: files; Name: "{app}\Classic\xsl\epg-Vertical.xsl"
Type: files; Name: "{commonstartup}\{#Name}.lnk"; Tasks: not startup
[Run]
Filename: "{app}\{#Exe}"; Parameters: "--tray"; Description: "Start the TV Scheduler Pro Windows tray"; Flags: nowait postinstall skipifsilent runasoriginaluser runminimized
[Messages]
SetupWindowTitle=Setup - {#Name} v{#VersionText}
WelcomeLabel2=Setup will install {#Name} v{#VersionText} and its tray icon.%n%nSetup starts the automatic recorder service and registers the bundled x64 DirectShow filters, using dedicated Windows class IDs. Wait for recordings to finish before upgrading.
FinishedLabel={#Name} v{#VersionText} has been installed.%n%nRight-click the TV Scheduler Pro Windows tray icon and choose Open Main Page. Use Copy Access Key to sign in.
[Code]
const
  ServiceKey = 'SYSTEM\CurrentControlSet\Services\TVSPWindows';
  Writer = '{04CBCC68-DD26-4005-92CD-E73817624836}';
  SourceFilter = '{5C1EE80D-0C99-45D2-9C26-ECDD6F9CD5A7}';
  SinkFilter = '{E517C41B-DD4A-4546-A835-69E49FB0828D}';
var
  Stopped, Created, SetupDone, AddedWriter, AddedShare: Boolean;

function Attributes(Path: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function HasService: Boolean;
begin
  Result := RegKeyExists(HKLM64, ServiceKey);
end;

function IsOurs: Boolean;
var Path: String;
begin
  Result := RegQueryStringValue(HKLM64, ServiceKey, 'ImagePath', Path) and
    (CompareText(RemoveQuotes(Path), ExpandConstant('{app}\{#Exe}')) = 0);
end;

function Control(Params: String): Boolean;
var Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\sc.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function WaitState(State: String): Boolean;
var Locator, Services, Service: Variant; I: Integer;
begin
  Result := False;
  Locator := CreateOleObject('WbemScripting.SWbemLocator');
  Services := Locator.ConnectServer('.', 'root\CIMV2');
  for I := 1 to 90 do begin
    Service := Services.Get('Win32_Service.Name="TVSPWindows"');
    if Service.State = State then begin Result := True; Exit; end;
    Sleep(500);
  end;
end;

// Keep the process handle across the identity check and termination. A PID
// alone is not safe to use after waiting for the tray to exit.
function OpenTrayProcess(Access: LongWord; Inherit: LongWord; PID: LongWord): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function EndTrayProcess(ProcessHandle: THandle; ExitCode: LongWord): LongWord;
  external 'TerminateProcess@kernel32.dll stdcall';
function CloseTrayHandle(ProcessHandle: THandle): LongWord;
  external 'CloseHandle@kernel32.dll stdcall';
function TrayWindowPID(Wnd: HWND; var PID: LongWord): LongWord;
  external 'GetWindowThreadProcessId@user32.dll stdcall';

function InstalledHelper(Command: String): String;
var Path, Args: String;
begin
  Path := ExpandConstant('{app}\{#Exe}');
  Command := Trim(Command);
  if CompareText(Copy(Command, 1, Length(Path)+2), '"' + Path + '"') = 0 then
    Args := Copy(Command, Length(Path)+3, Length(Command))
  else if CompareText(Copy(Command, 1, Length(Path)), Path) = 0 then
    Args := Copy(Command, Length(Path)+1, Length(Command))
  else begin Result := ''; Exit; end;
  Result := '';
  if (Args = ' --tray') or (Args = ' --tray --startup') then Result := 'tray'
  else if Args = ' --check-updates' then Result := 'updater';
end;

procedure CloseInstalledHelper(Services: Variant; Query: String; PID: LongWord; ForceExit: Boolean);
var Matches, Item: Variant; Window: HWND; Owner: LongWord; Handle: THandle; Kind: String;
begin
  Handle := 0;
  if ForceExit then begin
    Handle := OpenTrayProcess(1, 0, PID); // PROCESS_TERMINATE
    if Handle = 0 then begin
      Log(Format('Cannot open TVSP PID %d for shutdown.', [PID]));
      Exit;
    end;
  end;
  try
    // Recheck the full installed path and exact supported arguments. Never
    // terminate the service, a shortcut helper or a different installation.
    Matches := Services.ExecQuery(Query + ' AND ProcessId=' + IntToStr(PID) + ' AND CommandLine IS NOT NULL');
    if Matches.Count <> 1 then Exit;
    Item := Matches.ItemIndex(0);
    Kind := InstalledHelper(Item.CommandLine);
    if Kind = '' then Exit;
    if ForceExit then begin
      if EndTrayProcess(Handle, 1) <> 0 then
        Log(Format('Ended remaining TVSP %s PID %d after grace period.', [Kind, PID]))
      else
        Log(Format('Failed to end TVSP %s PID %d.', [Kind, PID]));
    end else begin
      // Build 246 may have a hidden top-level updater window.
      if Kind = 'updater' then Window := FindWindowByClassName('TVSPUpdateWindow')
      else Window := FindWindowByClassName('TVSPWindowsTray');
      Owner := 0;
      if Window <> 0 then TrayWindowPID(Window, Owner);
      if (Owner = PID) and PostMessage(Window, $0010, 0, 0) then
        Log(Format('Requested TVSP %s shutdown for PID %d.', [Kind, PID]))
      else
        Log(Format('No reachable TVSP %s window for PID %d.', [Kind, PID]));
    end;
  finally
    if Handle <> 0 then CloseTrayHandle(Handle);
  end;
end;

// The service must be stopped before entering this function. The executable
// can also be in use by trays or updaters on other desktops or in disconnected sessions.
function WaitRecorderExit: String;
var Locator, Services, Processes, Item: Variant; I, J, Count: Integer;
    Path, Query, Remaining: String; PID: LongWord;
begin
  Result := '';
  Path := ExpandConstant('{app}\{#Exe}');
  StringChangeEx(Path, '\', '\\', True);
  Query := 'SELECT ProcessId, CommandLine FROM Win32_Process WHERE ExecutablePath="' + Path + '"';
  Locator := CreateOleObject('WbemScripting.SWbemLocator');
  Services := Locator.ConnectServer('.', 'root\CIMV2');
  for I := 0 to 120 do begin
    Processes := Services.ExecQuery(Query);
    Count := Processes.Count;
    if Count = 0 then Exit;
    if (I = 0) or (I = 4) or (I = 20) or (I = 120) then begin
      Remaining := '';
      for J := 0 to Count-1 do begin
        Item := Processes.ItemIndex(J);
        PID := Item.ProcessId;
        if Remaining <> '' then Remaining := Remaining + ', ';
        Remaining := Remaining + IntToStr(PID);
        if I <> 120 then CloseInstalledHelper(Services, Query, PID, I = 20);
      end;
    end;
    if I < 120 then Sleep(500);
  end;
  Result := 'TVSchedulerPro.exe is still running (PID ' + Remaining +
    '). Close the listed TVSP processes and retry setup.';
  Log(Result);
end;

function StopRecorder: String;
begin
  if HasService and not IsOurs then begin
    Result := 'TVSPWindows belongs to another installation. Check the installation folder.';
    Exit;
  end;
  if HasService then begin
    if Control('stop TVSPWindows') then Stopped := True;
    if not WaitState('Stopped') then begin
      Result := 'The TVSPWindows recorder service did not stop. Check Windows Services and retry setup.';
      Exit;
    end;
  end;
  Result := WaitRecorderExit;
end;

function RegisteredPath(Id: String): String;
begin
  if not RegQueryStringValue(HKLM64, 'SOFTWARE\Classes\CLSID\' + Id + '\InprocServer32', '', Result) then Result := '';
end;

function RegisterFilter(FileName: String; Remove: Boolean): Boolean;
var Params: String; Code: Integer;
begin
  Params := '/s "' + ExpandConstant('{app}\win\') + FileName + '"';
  if Remove then Params := '/u ' + Params;
  Result := Exec(ExpandConstant('{sys}\regsvr32.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

procedure RemoveOwnedFilters(WriterOwned, ShareOwned: Boolean);
begin
  if WriterOwned and (CompareText(RegisteredPath(Writer), ExpandConstant('{app}\win\FileWriter.ax')) = 0) then
    RegisterFilter('FileWriter.ax', True);
  if ShareOwned and (CompareText(RegisteredPath(SourceFilter), ExpandConstant('{app}\win\TSMemoryShare.ax')) = 0)
    and (CompareText(RegisteredPath(SinkFilter), ExpandConstant('{app}\win\TSMemoryShare.ax')) = 0) then
    RegisterFilter('TSMemoryShare.ax', True);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Root: String; Code: Integer;
begin
  Result := '';
  Root := ExpandConstant('{commonappdata}\{#Name}');
  if FileExists(ExpandConstant('{app}\win\Tray.exe')) or FileExists(ExpandConstant('{app}\TVSchedulerPro.jar')) then begin
    Result := 'This folder contains another installation of TV Scheduler Pro. Choose a separate folder.'; Exit;
  end;
  if DirExists(Root) then begin
    if (Attributes(Root) and $400) <> 0 then begin
      Result := 'The service data folder cannot be a link or junction.'; Exit;
    end;
    if not HasService and not RegValueExists(HKLM64, 'Software\TVSPWindows', 'RetainedProfile') then begin
      Result := 'An existing data folder has no matching installation. Back up and move ' + Root + ' before installing.'; Exit;
    end;
  end else begin
    if not CreateDir(Root) or not Exec(ExpandConstant('{sys}\icacls.exe'),
      '"' + Root + '" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F',
      '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then begin
      Result := 'Could not secure the service data folder.'; Exit;
    end;
  end;
  Result := StopRecorder;
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if Step <> ssPostInstall then Exit;
  // Register only the Windows edition classes, including on upgrades.
  // Only undo newly introduced classes on a failed first installation.
  AddedWriter := RegisteredPath(Writer) = '';
  AddedShare := (RegisteredPath(SourceFilter) = '') and (RegisteredPath(SinkFilter) = '');
  if not RegisterFilter('FileWriter.ax', False) then
    RaiseException('FileWriter registration failed. Check the x64 Visual C++ runtime.');
  if not RegisterFilter('TSMemoryShare.ax', False) then
    RaiseException('TSMemoryShare registration failed. Check the x64 Visual C++ runtime.');
  if (CompareText(RegisteredPath(Writer), ExpandConstant('{app}\win\FileWriter.ax')) <> 0)
    or (CompareText(RegisteredPath(SourceFilter), ExpandConstant('{app}\win\TSMemoryShare.ax')) <> 0)
    or (CompareText(RegisteredPath(SinkFilter), ExpandConstant('{app}\win\TSMemoryShare.ax')) <> 0) then
    RaiseException('Could not verify all three x64 TVSP DirectShow registrations.');
  if not HasService then begin
    Created := Control('create TVSPWindows binPath= "\"' + ExpandConstant('{app}\{#Exe}') +
      '\"" start= auto DisplayName= "{#Name}"');
    if not Created then RaiseException('Cannot install the Windows recorder service.');
  end;
  if not Control('description TVSPWindows "Manages digital TV tuners, programme guides and scheduled recordings, and streams live TV to Kodi."') then
    RaiseException('Cannot update the TVSPWindows service description.');
  if not Control('start TVSPWindows') or not WaitState('Running') then
    RaiseException('Cannot start TVSPWindows. Check the configured port (default 8420), stop the old TV Scheduler Pro service if it is using that port, and check the Windows event log.');
  RegWriteDWordValue(HKLM64, 'Software\TVSPWindows', 'RetainedProfile', 1);
  SetupDone := True;
end;

procedure DeinitializeSetup;
begin
  if SetupDone then Exit;
  if Created then Control('delete TVSPWindows');
  if AddedWriter or AddedShare then RemoveOwnedFilters(AddedWriter, AddedShare);
  if Stopped and HasService then Control('start TVSPWindows');
end;

function InitializeUninstall: Boolean;
begin
  Result := not HasService or IsOurs;
  if not Result then MsgBox('TVSPWindows belongs to another installation.', mbError, MB_OK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Code: Integer; Problem: String;
begin
  if Step <> usUninstall then Exit;
  Problem := StopRecorder;
  if Problem <> '' then RaiseException(Problem);
  if not Exec(ExpandConstant('{app}\{#Exe}'), '--remove-firewall', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    Log('Unable to remove managed TVSP firewall rule. Check Windows Firewall.');
  if HasService and not Control('delete TVSPWindows') then RaiseException('Cannot remove TVSPWindows.');
  RemoveOwnedFilters(True, True);
end;

procedure InitializeWizard;
begin
  Log('Installer welcome: ' + WizardForm.WelcomeLabel2.Caption);
end;
