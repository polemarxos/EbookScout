; The Setup of EbookScout. The zip stays as it is, and only the zip is used by the app's own updates.
; ISCC /DAppVersion=1.2.3 /DSourceDir=<published folder> /O<folder> EbookScout.iss
#ifndef AppVersion
  #error AppVersion
#endif

[Setup]
AppId={{B2C7F4D1-6A3E-4F58-9D0B-7E41A9C6E530}
AppName=EbookScout
AppVersion={#AppVersion}
AppVerName=EbookScout {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://github.com/polemarxos/EbookScout
AppSupportURL=https://github.com/polemarxos/EbookScout/issues
VersionInfoVersion={#AppVersion}
; Only for this user, without administrator rights, unless "all users" is chosen. The app keeps its data next to itself.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
DefaultDirName={autopf}\EbookScout
DisableProgramGroupPage=yes
DisableDirPage=no
UninstallDisplayIcon={app}\EbookScout.exe
SetupIconFile=..\EbookScout\Assets\ebookscout.ico
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
Compression=lzma2/max
SolidCompression=yes
OutputBaseFilename=EbookScout-Setup-{#AppVersion}
; Programs of this folder are ended below, also those without a window.
CloseApplications=no
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "el"; MessagesFile: "Greek.isl"

[CustomMessages]
en.DeleteAll=Delete your data too: the list of your books, the settings, and Prowlarr with its indexers?%n%nChoose No to keep them for the next installation. Downloaded books always stay.
el.DeleteAll=Να διαγραφούν και τα δεδομένα σου: η λίστα των βιβλίων σου, οι ρυθμίσεις και το Prowlarr με τους indexers του;%n%nΔιάλεξε «Όχι» για να μείνουν για την επόμενη εγκατάσταση. Τα βιβλία που κατέβασες μένουν πάντα.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
; In an installation for all users the app must still be able to update itself and to write its data.
Name: "{app}"; Permissions: users-modify; Check: IsAdminInstallMode
Name: "{app}"; Check: not IsAdminInstallMode

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "\data\*,\tools\Prowlarr\*,\tools\Prowlarr-data\*"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\EbookScout"; Filename: "{app}\EbookScout.exe"
Name: "{autodesktop}\EbookScout"; Filename: "{app}\EbookScout.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\EbookScout.exe"; Description: "{cm:LaunchProgram,EbookScout}"; Flags: nowait postinstall skipifsilent

[Code]
{ Ends every program that runs from the folder: EbookScout, its network engine and its Prowlarr. }
procedure StopAll(Folder: String);
var
  Code: Integer;
begin
  StringChangeEx(Folder, '''', '''''', True);
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "$d = ''' + AddBackslash(Folder) + '''; foreach ($i in 1..3) { ' +
    'Get-Process EbookScout, ebookscout-net, Prowlarr, Prowlarr.Console -ErrorAction SilentlyContinue | ' +
    'Where-Object { $_.Path -and $_.Path.StartsWith($d, [StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force; Start-Sleep -Milliseconds 700 }"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\EbookScout.exe')) then
    StopAll(ExpandConstant('{app}'));
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  App: String;
  Code: Integer;
  Everything: Boolean;
begin
  App := ExpandConstant('{app}');
  if Step = usUninstall then
  begin
    StopAll(App);
    { The firewall rule is taken back by the app itself. Only that may ask for administrator rights. }
    if UninstallSilent then
      Exec(App + '\EbookScout.exe', '--uninstall silent', App, SW_HIDE, ewWaitUntilTerminated, Code)
    else
      Exec(App + '\EbookScout.exe', '--uninstall', App, SW_HIDE, ewWaitUntilTerminated, Code);
    Everything := (not UninstallSilent) and (MsgBox(CustomMessage('DeleteAll'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES);
    { What came after the installation: Prowlarr itself, leftovers of updates, and only after a yes the data. }
    DelTree(App + '\tools\Prowlarr', True, True, True);
    DelTree(App + '\data\update', True, True, True);
    DelTree(App + '\data\cache', True, True, True);
    if Everything then
    begin
      DelTree(App + '\data', True, True, True);
      DelTree(App + '\tools\Prowlarr-data', True, True, True);
      DeleteFile(App + '\tools\prowlarr-defaults.zip');
    end;
  end;
  if Step = usPostUninstall then
  begin
    { Files that a later version brought by its own update. Only in a folder that is surely ours. }
    if CompareText(ExtractFileName(App), 'EbookScout') = 0 then
    begin
      DelTree(App + '\*.dll', False, True, False);
      DelTree(App + '\EbookScout*.*', False, True, False);
      DelTree(App + '\tools\*.exe', False, True, False);
      DelTree(App + '\tools\*.cmd', False, True, False);
    end;
    RemoveDir(App + '\tools');
    RemoveDir(App);
  end;
end;
