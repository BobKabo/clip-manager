; Installer für Clippy (Inno Setup 6.6 oder neuer, gebaut im GitHub-Workflow).
; Aufruf: ISCC.exe /DAppVersion=0.140.0 /DAppVersionText="0.140.0 Beta" /DSourceDir=..\publish installer\Clippy.iss
;
; Wichtig:
; - Die exe heißt weiter ClipManager.exe (Update-Knopf älterer Versionen, siehe CLAUDE.md).
; - Standard ist "Nur für mich" (Benutzerordner, keine Adminrechte). "Für alle Benutzer" geht nach "Programme".
; - Der Update-Knopf im Programm startet bei installierten Versionen diesen Installer mit
;   /SILENT /UPDATE: gleicher Ordner, gleiche Rechte, Verknüpfungen bleiben wie sie sind, danach startet Clippy neu.
; - Clips, Einstellungen und Bibliothek liegen nie im Programmordner.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef AppVersionText
  #define AppVersionText AppVersion
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif

#define AppName "Clippy eyt"
; Muss zu src/ClipManager.Core/Toast/AppIdentity.cs passen (anders als beim Original, damit beide nebeneinander gehen)
#define DataFolder "Clippy-eyt"
#define AppExe "ClipManager.exe"
#define MiniExe "ClippyMini.exe"
#define RecorderExe "rekorder\ClippyRekorder.exe"
#define RepoUrl "https://github.com/BobKabo/clip-manager"

[Setup]
; Nie ändern: daran erkennt Windows (und der Installer bei Updates) die bestehende Installation.
AppId={{71D7D7C5-0AC6-4C61-AC9C-D7EF3A7E2C95}
AppName={#AppName}
AppVersion={#AppVersionText}
AppVerName={#AppName} {#AppVersionText}
AppPublisher=eyt
AppPublisherURL={#RepoUrl}
AppSupportURL={#RepoUrl}/issues
AppUpdatesURL={#RepoUrl}/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup

DefaultDirName={autopf}\{#AppName}
DisableDirPage=no
DisableWelcomePage=no
DisableProgramGroupPage=yes
DisableReadyPage=no
DirExistsWarning=no
ShowLanguageDialog=no

; Standard: nur für den aktuellen Benutzer (keine Adminrechte, Update-Knopf ohne Nachfrage).
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousPrivileges=yes
UsePreviousAppDir=yes
UsePreviousTasks=yes

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

; Clippy, Mini-Programm und Aufnahme schließt der Installer selbst (StopAll unten). Die Automatik von Windows bleibt aus: Sie nennt alle
; Programme, in denen die Spielaufnahme von OBS steckt (Spiele, Snipping Tool), und will auch die beenden.
CloseApplications=no

WizardStyle=modern dark
WizardImageFile=seite-100.png,seite-150.png,seite-200.png
WizardSmallImageFile=logo-100.png,logo-150.png,logo-200.png
SetupIconFile=..\src\ClipManager\Assets\eyt.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}

OutputDir=..\setup-out
OutputBaseFilename=Clippy-Setup
Compression=lzma2/max
SolidCompression=yes

[Languages]
; Setup nimmt die Sprache von Windows (passt keine: die erste hier), bei Updates die von der ersten Installation.
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Messages]
; Clippy duzt, also auch der Installer.
de.SetupWindowTitle=%1 installieren
de.PrivilegesRequiredOverrideTitle=Für wen installieren?
de.PrivilegesRequiredOverrideInstruction=Für wen soll Clippy installiert werden?
de.PrivilegesRequiredOverrideText1=%1 kann für alle Benutzer dieses PCs (braucht Adminrechte) oder nur für dich installiert werden.
de.PrivilegesRequiredOverrideText2=%1 kann nur für dich oder für alle Benutzer dieses PCs (braucht Adminrechte) installiert werden.
de.PrivilegesRequiredOverrideAllUsers=Für &alle Benutzer
de.PrivilegesRequiredOverrideAllUsersRecommended=Für &alle Benutzer (empfohlen)
de.PrivilegesRequiredOverrideCurrentUser=Nur für &mich
de.PrivilegesRequiredOverrideCurrentUserRecommended=Nur für &mich (empfohlen)
de.SetupAppRunningError=Clippy läuft gerade noch.%n%nMach Clippy bitte zu und klick dann auf "OK" (oder auf "Abbrechen", um aufzuhören).
de.UninstallAppRunningError=Clippy läuft gerade noch.%n%nMach Clippy bitte zu und klick dann auf "OK" (oder auf "Abbrechen", um aufzuhören).
de.ExitSetupMessage=Clippy ist noch nicht fertig installiert.%n%nDu kannst das Setup später einfach nochmal starten.%n%nSetup jetzt beenden?
de.WelcomeLabel1=Willkommen beim Clippy-Setup
de.WelcomeLabel2=Der Assistent installiert [name/ver] auf deinem PC.%n%nClippy nimmt deine Clips auf, zeigt sie dir, du kannst sie schneiden und passend fürs Discord-Limit exportieren.
de.ClickNext=Klick auf "Weiter", um loszulegen.
de.WizardSelectDir=Zielordner wählen
de.SelectDirDesc=Wohin soll Clippy installiert werden?
de.SelectDirLabel3=Clippy wird in diesen Ordner installiert.
de.SelectDirBrowseLabel=Zum Ändern auf "Durchsuchen …" klicken. Deine Clips, Einstellungen und Schnitte liegen woanders und bleiben, egal welchen Ordner du nimmst.
de.DiskSpaceMBLabel=Mindestens [mb] MB freier Speicherplatz sind nötig.
de.DiskSpaceGBLabel=Mindestens [gb] GB freier Speicherplatz sind nötig.
de.WizardSelectTasks=Symbole
de.SelectTasksDesc=Wo soll Clippy zu finden sein?
de.SelectTasksLabel2=Wähl aus, was der Assistent anlegen soll, und klick dann auf "Weiter".
de.WizardReady=Bereit zur Installation
de.ReadyLabel1=Clippy kann jetzt installiert werden.
de.ReadyLabel2a=Klick auf "Installieren". Mit "Zurück" kannst du noch was ändern.
de.ReadyLabel2b=Klick auf "Installieren", um loszulegen.
de.WizardInstalling=Installiere …
de.InstallingLabel=Einen Moment, Clippy wird installiert.
de.FinishedHeadingLabel=Clippy ist installiert
de.FinishedLabelNoIcons=Clippy ist fertig installiert.
de.FinishedLabel=Clippy ist fertig installiert und lässt sich über die angelegten Symbole starten.
de.FinishedRestartLabel=Clippy ist installiert, aber das alte Clippy ließ sich nicht beenden.%n%nStarte den PC einmal neu, danach läuft die neue Version. Jetzt neu starten?
de.ClickFinish=Klick auf "Fertigstellen", um das Setup zu schließen.
de.ConfirmUninstall=Willst du %1 wirklich entfernen?
de.UninstallStatusLabel=Einen Moment, %1 wird entfernt.
de.UninstalledAll=%1 wurde entfernt.

en.FinishedRestartLabel=Clippy is installed, but the old Clippy could not be closed.%n%nRestart your PC once, then the new version will run. Restart now?
en.WelcomeLabel1=Welcome to the Clippy setup
en.WelcomeLabel2=This will install [name/ver] on your PC.%n%nClippy records your clips and shows them to you. You can cut them and export them so they fit the Discord limit.
en.SelectDirBrowseLabel=Click "Browse" to change it. Your clips, settings and cuts are stored somewhere else and stay, no matter which folder you pick.
en.SelectTasksDesc=Where should Clippy show up?

[CustomMessages]
de.DesktopIcon=Symbol auf dem &Desktop
en.DesktopIcon=Icon on the &desktop
de.StartMenuIcon=Eintrag im &Startmenü (auch über die Windows-Suche zu finden)
en.StartMenuIcon=Entry in the &Start menu (Windows search finds it too)
de.StartNow=Clippy jetzt starten
en.StartNow=Start Clippy now
de.CloseNow=Clippy ist noch offen.%n%nSoll das Setup es schließen? Ein Export, der gerade läuft, geht dabei verloren.
en.CloseNow=Clippy is still open.%n%nShould Setup close it? An export that is still running will be lost.
de.StillRunning=Clippy läuft noch. Mach es zu und klick dann auf "Zurück" und nochmal auf "Installieren".
en.StillRunning=Clippy is still running. Close it, then click "Back" and "Install" again.
de.RestartPc=Clippy ist aktualisiert, aber das alte Clippy ließ sich nicht beenden.%n%nStarte den PC bitte einmal neu, danach läuft die neue Version.
en.RestartPc=Clippy is updated, but the old Clippy could not be closed.%n%nPlease restart your PC once, then the new version will run.
de.DeleteData=Sollen auch deine Einstellungen, Favoriten, Schnitte und der Zwischenspeicher gelöscht werden?%n%nDeine Clips bleiben auf jeden Fall liegen. Nimm "Nein", wenn du Clippy später wieder installieren willst.
en.DeleteData=Do you also want to delete your settings, favorites, cuts and the cache?%n%nYour clips stay in any case. Choose "No" if you want to install Clippy again later.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"
Name: "startmenuicon"; Description: "{cm:StartMenuIcon}"

[InstallDelete]
; Wird neu gefüllt (Clip-Töne). Bis 0.6 lagen hier auch Skripte für ein extra installiertes OBS
Type: filesandordirs; Name: "{app}\obs"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; BeforeInstall: MoveIfLocked

[Icons]
; Bei Updates (/UPDATE) werden Verknüpfungen nicht angefasst: Wer das Desktop-Symbol gelöscht hat, bekommt es nicht wieder.
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: startmenuicon; Check: not IsUpdate
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon; Check: not IsUpdate

[UninstallDelete]
; Eintrag, den Clippy selbst angelegt hat (Einstellungen → Programm → "Clippy im Startmenü"), wenn der Haken beim Installieren aus war.
Type: files; Name: "{autoprograms}\{#AppName}.lnk"

[Run]
; Normale Installation: Haken "Clippy jetzt starten" auf der letzten Seite.
Filename: "{app}\{#AppExe}"; Description: "{cm:StartNow}"; Flags: nowait postinstall skipifsilent
; Update aus dem Programm (/SILENT /UPDATE): Clippy danach wieder starten, als normaler Benutzer.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: CanRestart

[Code]
const
  // Endung für Dateien, die noch jemand benutzt (siehe MoveIfLocked)
  OldFileExt = '.clippy-alt';

var
  DeleteUserData, OldClippyRuns, Installed: Boolean;
  MovedFrom, MovedTo: TStringList;

// True, wenn der Update-Knopf im Programm den Installer gestartet hat.
function IsUpdate: Boolean;
begin
  Result := Pos('/UPDATE', UpperCase(GetCmdTail)) > 0;
end;

// Das Mini-Programm läuft meist im Tray und würde seine exe sperren, genauso die eingebaute Aufnahme.
// Erst das Mini-Programm, denn es startet eine beendete Aufnahme sonst wieder. Clippy startet beide nach dem Update selbst.
procedure StopMini;
var
  Code: Integer;
  Mini, Recorder: String;
begin
  Mini := ExpandConstant('{app}\{#MiniExe}');
  if FileExists(Mini) then
    Exec(Mini, '--beenden', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Recorder := ExpandConstant('{app}\{#RecorderExe}');
  if FileExists(Recorder) then
    Exec(Recorder, '--beenden', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// Prozess-Nummern von Clippy aus genau diesem Ordner. Das Original von KevOnFire heißt genauso und bleibt in Ruhe.
function ClippyProcesses: TArrayOfString;
var
  Locator, Service, List, Process: Variant;
  I: Integer;
begin
  SetArrayLength(Result, 0);
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Service := Locator.ConnectServer('.', 'root\cimv2');
    List := Service.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name = "{#AppExe}"');
    for I := 0 to List.Count - 1 do
    begin
      Process := List.ItemIndex(I);
      // Leer, wenn Clippy als Administrator läuft und Setup nicht
      if not VarIsNull(Process.ExecutablePath) then
        if CompareText(Process.ExecutablePath, ExpandConstant('{app}\{#AppExe}')) = 0 then
        begin
          SetArrayLength(Result, GetArrayLength(Result) + 1);
          Result[GetArrayLength(Result) - 1] := IntToStr(Process.ProcessId);
        end;
    end;
  except
    Log('Laufendes Clippy suchen: ' + GetExceptionMessage);
  end;
end;

// Ohne Force wie ein Klick auf das X, Clippy speichert dabei alles.
function CloseClippy(Force: Boolean; Seconds: Integer): Boolean;
var
  Running: TArrayOfString;
  Options: String;
  I, Code: Integer;
begin
  Running := ClippyProcesses;
  if Force then
    Options := '/F ';
  for I := 0 to GetArrayLength(Running) - 1 do
    Exec(ExpandConstant('{sys}\taskkill.exe'), Options + '/PID ' + Running[I], '', SW_HIDE, ewWaitUntilTerminated, Code);
  for I := 1 to Seconds * 2 do
  begin
    if GetArrayLength(Running) = 0 then
      Break;
    Sleep(500);
    Running := ClippyProcesses;
  end;
  Result := GetArrayLength(Running) = 0;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  // Vorher fragen: Clippy geht sofort zu, auch mitten im Export
  if not WizardSilent and (GetArrayLength(ClippyProcesses) > 0) then
    if MsgBox(CustomMessage('CloseNow'), mbConfirmation, MB_YESNO) <> IDYES then
    begin
      Result := CustomMessage('StillRunning');
      Exit;
    end;
  // Klappt es auch hart nicht, geht es trotzdem weiter, siehe MoveIfLocked
  if not CloseClippy(False, 10) then
    CloseClippy(True, 5);
  // Nach Clippy, denn das startet das Mini-Programm
  StopMini;
end;

function IsLocked(FileName: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  try
    Stream := TFileStream.Create(FileName, fmOpenReadWrite or fmShareDenyNone);
    Stream.Free;
  except
    Result := True;
  end;
end;

// Nach einem Update startet Clippy von selbst, außer das alte hängt noch.
function CanRestart: Boolean;
begin
  Result := IsUpdate and not OldClippyRuns;
end;

// Räumt Dateien vom letzten Mal weg, soweit sie niemand mehr benutzt.
procedure DeleteOldFiles(Folder: String);
var
  Find: TFindRec;
begin
  if not FindFirst(Folder + '\*', Find) then
    Exit;
  try
    repeat
      if Find.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then
      begin
        if (Find.Name <> '.') and (Find.Name <> '..') then
          DeleteOldFiles(Folder + '\' + Find.Name);
      end
      else if Pos(OldFileExt, Find.Name) > 0 then
        DeleteFile(Folder + '\' + Find.Name);
    until not FindNext(Find);
  finally
    FindClose(Find);
  end;
end;

// Macht Platz für die Datei, die Setup gleich schreibt ([Files], BeforeInstall): Eine laufende exe oder geladene DLL lässt sich
// nicht überschreiben, aber umbenennen. Das andere Programm (ein Spiel, das Snipping Tool, ein hängendes Clippy) merkt nichts.
// Fremde Dateien im selben Ordner kommen hier nie vorbei.
procedure MoveIfLocked;
var
  Path, Target: String;
  I: Integer;
begin
  Path := ExpandConstant(CurrentFileName);
  if not FileExists(Path) or not IsLocked(Path) then
    Exit;
  I := 1;
  while FileExists(Path + OldFileExt + IntToStr(I)) do
    I := I + 1;
  Target := Path + OldFileExt + IntToStr(I);
  if RenameFile(Path, Target) then
  begin
    Log('Noch in Benutzung, umbenannt: ' + Path);
    MovedFrom.Add(Path);
    MovedTo.Add(Target);
    if CompareText(ExtractFileName(Path), '{#AppExe}') = 0 then
      OldClippyRuns := True;
  end;
end;

function InitializeSetup: Boolean;
begin
  MovedFrom := TStringList.Create;
  MovedTo := TStringList.Create;
  Result := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    DeleteOldFiles(ExpandConstant('{app}'));
  if CurStep = ssPostInstall then
    Installed := True;
  // Beim Update gibt es keine letzte Seite, auf der es stehen könnte
  if (CurStep = ssDone) and OldClippyRuns and IsUpdate then
    MsgBox(CustomMessage('RestartPc'), mbInformation, MB_OK);
end;

// Das alte Clippy hängt noch, ein neues käme daran nicht vorbei (SingleInstance.cs)
function NeedRestart: Boolean;
begin
  Result := OldClippyRuns;
end;

// Abgebrochen: Umbenannte Dateien zurück, sonst fehlen sie der alten Version
procedure DeinitializeSetup;
var
  I: Integer;
begin
  if (MovedTo = nil) or Installed then
    Exit;
  for I := 0 to MovedFrom.Count - 1 do
    if not FileExists(MovedFrom[I]) then
      RenameFile(MovedTo[I], MovedFrom[I]);
end;

// "Mit Adminrechten aufnehmen": Windows-Aufgabe und Kopie unter "Programme" räumt Clippy selbst weg (AdminSetup.cs), Windows fragt dafür einmal nach.
procedure RemoveAdminCopy;
var
  Code: Integer;
begin
  if DirExists(ExpandConstant('{commonpf64}\Clippy eyt Aufnahme')) and not UninstallSilent then
    ShellExec('runas', ExpandConstant('{app}\{#AppExe}'), '--aufnahme-admin aus', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    if not CloseClippy(False, 10) then
      CloseClippy(True, 5);
    StopMini;
    DeleteOldFiles(ExpandConstant('{app}'));
    RemoveAdminCopy;
    // Autostart-Einträge des Mini-Programms (ToastAutostart.cs) und der früheren Aufnahme
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Clippy eyt Einblendung');
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Clippy eyt Aufnahme');
    DeleteUserData := (not UninstallSilent) and (MsgBox(
      CustomMessage('DeleteData'),
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES);
  end;

  if (CurUninstallStep = usPostUninstall) and DeleteUserData then
  begin
    // Einstellungen, Bibliothek (Favoriten, Schnitte, Kategorien), Objekt-Bilder
    DelTree(ExpandConstant('{userappdata}\{#DataFolder}'), True, True, True);
    // Vorschaubilder, Tonspuren, Log
    DelTree(ExpandConstant('{localappdata}\{#DataFolder}'), True, True, True);
  end;
end;
