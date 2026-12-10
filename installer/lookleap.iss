; LookLeap for Windows: the installer (Inno Setup 6).
;
; Installs for the person who runs it, into their own profile, so it never
; asks for administrator rights. It puts LookLeap.exe into
; %LOCALAPPDATA%\Programs\LookLeap, adds a Start-menu shortcut and, if the
; box is ticked, starts LookLeap at sign-in. The uninstaller removes all of
; that again, including the sign-in entry when LookLeap's own switch made it.
;
; Build it after publishing the app:
;   dotnet publish src\LookLeap.App -p:PublishProfile=win-x64
;   iscc /DAppVersion=0.2.0 installer\lookleap.iss
;
; Install without any window (for scripts and package managers):
;   LookLeap-0.2.0-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
; add  /TASKS="startup"  to also start LookLeap at sign-in.
; Uninstall without any window:
;   "%LOCALAPPDATA%\Programs\LookLeap\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
; Where the published app lies and where the installer is written, seen from this file's folder.
#ifndef SourceDir
  #define SourceDir "..\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish"
#endif

[Setup]
; Identifies LookLeap to Windows across versions. Never change it.
AppId={{6F0B2C1E-9D7A-4C55-B1E3-2A7C5D9E4F10}
AppName=LookLeap
AppVersion={#AppVersion}
AppVerName=LookLeap {#AppVersion}
AppPublisher=Rahul Jatania
AppPublisherURL=https://github.com/jatsrahul/lookleap-windows
AppSupportURL=https://github.com/jatsrahul/lookleap-windows/issues
AppUpdatesURL=https://github.com/jatsrahul/lookleap-windows/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=LookLeap
VersionInfoDescription=LookLeap Setup
; Per user, no administrator rights, no prompt asking for them.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\LookLeap
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
; 64-bit Windows only. Newer versions of Inno Setup have a name that also covers
; Windows on Arm, which can run 64-bit Intel programs; older ones know only "x64".
#if Ver >= EncodeVer(6,3,0)
ArchitecturesAllowed=x64compatible
#else
ArchitecturesAllowed=x64
#endif
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=LookLeap-{#AppVersion}-setup
SetupIconFile=..\src\LookLeap.App\Assets\app.ico
UninstallDisplayIcon={app}\LookLeap.exe
UninstallDisplayName=LookLeap
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; The running app is stopped by the code below, not by Windows' restart manager.
CloseApplications=no
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Start LookLeap when I sign in"; GroupDescription: "Options:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\LookLeap.exe"; DestDir: "{app}"; Flags: ignoreversion
; Anything else a later version may publish beside the program.
Source: "{#SourceDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{autoprograms}\LookLeap"; Filename: "{app}\LookLeap.exe"; Comment: "Look at another display and the cursor is already there"

[Registry]
; The same value LookLeap's own "Start when I sign in" switch writes, so the switch shows it.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "LookLeap"; ValueData: """{app}\LookLeap.exe"""; Tasks: startup

[Run]
Filename: "{app}\LookLeap.exe"; Description: "Start LookLeap now"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; What an interrupted update may have left behind.
Type: filesandordirs; Name: "{app}\update-staging"
Type: filesandordirs; Name: "{app}\update-old"
Type: files; Name: "{app}\update.lock"
; The note LookLeap writes when something unexpected goes wrong.
Type: filesandordirs; Name: "{localappdata}\LookLeap"

[Code]
// A running LookLeap holds its program file; it has to end before the file
// can be replaced or removed. It saves its settings the moment they change,
// so nothing is lost by stopping it.
procedure StopLookLeap;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM LookLeap.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  // Give Windows a moment to let go of the file.
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopLookLeap;
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopLookLeap;
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // The sign-in entry, whoever made it: this installer's task or LookLeap's own switch.
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'LookLeap');
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', 'LookLeap');
    // "Welcome shown" and "last update check".
    RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\LookLeap');
    // Settings and calibration are the user's own work: asked about, and kept when nobody is there to answer.
    if not UninstallSilent then
    begin
      if MsgBox('Also remove your LookLeap settings and calibration?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(ExpandConstant('{userappdata}\LookLeap'), True, True, True);
    end;
  end;
end;
