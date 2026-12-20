; SPDX-License-Identifier: GPL-2.0-or-later
; The installer, for Inno Setup 6.6 or later. Built by scripts\build.ps1 -Installer, which puts the program into dist\Relaunchy first.

#ifndef Version
  #error Build this with scripts\build.ps1 -Installer, which passes the version on.
#endif
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{B03EB506-C9DD-4B86-9C84-18D6B67EE79B}
AppName=Relaunchy
AppVersion={#Version}
AppVerName=Relaunchy {#Version}
AppPublisher=Relaunchy contributors
AppPublisherURL=https://github.com/ariadne-coil/Relaunchy
AppSupportURL=https://github.com/ariadne-coil/Relaunchy/issues
AppUpdatesURL=https://github.com/ariadne-coil/Relaunchy/releases
VersionInfoVersion={#Version}
; For the current user only, so that no administrator rights are needed. This makes {autopf} %LocalAppData%\Programs.
PrivilegesRequired=lowest
DefaultDirName={autopf}\Relaunchy
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic
SetupIconFile=..\src\Relaunchy\Resources\relaunchy.ico
UninstallDisplayIcon={app}\Relaunchy.exe
; The [Run] section starts it again.
RestartApplications=no
OutputDir=..\dist
OutputBaseFilename=Relaunchy-{#Version}-setup

[Messages]
FinishedLabel=Relaunchy is installed. Press Caps Lock to open it, unless you have chosen another key in its options.

[Tasks]
; Only asked the first time. After that the program's own options decide, and an update leaves the setting alone.
Name: autostart; Description: "Start Relaunchy when I sign in to Windows"; Check: IsNew

[InstallDelete]
; Left by the installation script that came before this installer.
Type: files; Name: "{app}\install.ps1"
Type: files; Name: "{app}\install.cmd"
Type: files; Name: "{app}\installed-files.txt"

[Files]
Source: "..\dist\Relaunchy\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Relaunchy"; Filename: "{app}\Relaunchy.exe"; WorkingDir: "{app}"; Comment: "Keystroke launcher"

[Registry]
; The same value that the program's options write.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "Relaunchy"; ValueData: """{app}\Relaunchy.exe"""; Tasks: autostart
; The entry of the old installation script in the list of installed apps.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\Relaunchy"; Flags: deletekey

[Run]
Filename: "{app}\Relaunchy.exe"; Description: "Start Relaunchy now"; Flags: postinstall nowait skipifsilent
; A silent update starts it again only when it was running before.
Filename: "{app}\Relaunchy.exe"; Parameters: "/background"; Flags: nowait; Check: RestartSilently

[Code]
const
  InstanceMutex = 'Relaunchy.Instance';
var
  WasRunning: Boolean;

function IsNew: Boolean;
begin
  Result := not FileExists(ExpandConstant('{app}\Relaunchy.exe'));
end;

function RestartSilently: Boolean;
begin
  Result := WizardSilent and WasRunning;
end;

function IsInUse(const FileName: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  try
    Stream := TFileStream.Create(FileName, fmOpenReadWrite);
    Stream.Free;
  except
    Result := True;
  end;
end;

{ Asks the running program to exit, which also saves its settings, and waits until Windows has let go of its files. }
procedure CloseRelaunchy;
var
  FileName: String;
  Code, Tries: Integer;
begin
  FileName := ExpandConstant('{app}\Relaunchy.exe');
  if not FileExists(FileName) or not CheckForMutexes(InstanceMutex) then Exit;
  WasRunning := True;
  Exec(FileName, '/exit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Tries := 0;
  while (CheckForMutexes(InstanceMutex) or IsInUse(FileName)) and (Tries < 100) do
  begin
    Sleep(100);
    Tries := Tries + 1;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseRelaunchy;
  Result := '';
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Command: String;
begin
  if Step <> usUninstall then Exit;
  CloseRelaunchy;
  { The options may have written this after the installation. }
  if RegQueryStringValue(HKCU, '{#RunKey}', 'Relaunchy', Command) and (CompareText(Command, ExpandConstant('"{app}\Relaunchy.exe"')) = 0) then
    RegDeleteValue(HKCU, '{#RunKey}', 'Relaunchy');
end;
