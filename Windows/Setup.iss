#define Name "TV Scheduler Pro Windows"
#define Exe "TVSchedulerPro.exe"
#ifndef BuildNumber
#define BuildNumber "0"
#endif
#define VersionText "1.0." + BuildNumber
[Setup]
AppId=TVSPWindows
AppName={#Name}
AppVersion={#VersionText}
VersionInfoProductName=TV Scheduler Pro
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
Type: files; Name: "{app}\Classic\xsl\epg-Horizontal.xsl"
Type: files; Name: "{app}\Classic\xsl\epg-Vertical.xsl"
Type: files; Name: "{commonstartup}\{#Name}.lnk"; Tasks: not startup
[Run]
Filename: "{app}\{#Exe}"; Parameters: "--tray"; Description: "Start the TV Scheduler Pro Windows tray"; Flags: nowait postinstall skipifsilent runasoriginaluser runminimized
[Messages]
SetupWindowTitle=Setup - {#Name} v{#VersionText}
WelcomeLabel2=Setup will install {#Name} v{#VersionText} and its tray icon.%n%nSetup starts the automatic recorder service and registers missing DirectShow filters. Wait for recordings to finish before upgrading.
FinishedLabel={#Name} v{#VersionText} has been installed.%n%nRight-click the TV Scheduler Pro Windows tray icon and choose Open Main Page. Use Copy Access Key to sign in.
[Code]
const
  ServiceKey = 'SYSTEM\CurrentControlSet\Services\TVSPWindows';
  Writer = '{F29F52D4-7C92-4B7C-B8AC-479767AFDF7C}';
  SourceFilter = '{92FE2AAA-262B-4C9B-A204-7BE9C1067A3C}';
  SinkFilter = '{A1E74C38-7A02-459A-9EE4-1597AE1849A8}';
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

function StopRecorder: Boolean;
var Window: HWND;
begin
  Result := False;
  if HasService and not IsOurs then Exit;
  Window := FindWindowByClassName('TVSPWindowsTray');
  if Window <> 0 then begin
    PostMessage(Window, $0010, 0, 0);
    Sleep(500);
  end;
  if HasService then begin
    Stopped := Control('stop TVSPWindows');
    if not WaitState('Stopped') then Exit;
  end;
  Result := True;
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
  if (RegisteredPath(SourceFilter) = '') <> (RegisteredPath(SinkFilter) = '') then begin
    Result := 'Incomplete x64 TSMemoryShare registration. Repair the existing filters first.'; Exit;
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
  if not StopRecorder then Result := 'Cannot stop TVSPWindows. Check its installation folder and service state.';
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if Step <> ssPostInstall then Exit;
  if RegisteredPath(Writer) = '' then begin
    AddedWriter := RegisterFilter('FileWriter.ax', False);
    if not AddedWriter then RaiseException('FileWriter registration failed. Check the x64 Visual C++ runtime.');
  end;
  if RegisteredPath(SourceFilter) = '' then begin
    AddedShare := RegisterFilter('TSMemoryShare.ax', False);
    if not AddedShare then RaiseException('TSMemoryShare registration failed. Check the x64 Visual C++ runtime.');
  end;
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
begin
  if Step <> usUninstall then Exit;
  if not StopRecorder then RaiseException('Cannot stop TVSPWindows.');
  if HasService and not Control('delete TVSPWindows') then RaiseException('Cannot remove TVSPWindows.');
  RemoveOwnedFilters(True, True);
end;

procedure InitializeWizard;
begin
  Log('Installer welcome: ' + WizardForm.WelcomeLabel2.Caption);
end;
