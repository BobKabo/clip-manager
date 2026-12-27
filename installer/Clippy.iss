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

; Läuft Clippy noch, fragt der Installer, ob er es schließen soll (Mutex aus SingleInstance.cs).
AppMutex=Clippy.Eyt.SingleInstance
CloseApplications=yes
RestartApplications=no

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
de.ClickFinish=Klick auf "Fertigstellen", um das Setup zu schließen.
de.ConfirmUninstall=Willst du %1 wirklich entfernen?
de.UninstallStatusLabel=Einen Moment, %1 wird entfernt.
de.UninstalledAll=%1 wurde entfernt.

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
de.DeleteData=Sollen auch deine Einstellungen, Favoriten, Schnitte und der Zwischenspeicher gelöscht werden?%n%nDeine Clips bleiben auf jeden Fall liegen. Nimm "Nein", wenn du Clippy später wieder installieren willst.
en.DeleteData=Do you also want to delete your settings, favorites, cuts and the cache?%n%nYour clips stay in any case. Choose "No" if you want to install Clippy again later.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"
Name: "startmenuicon"; Description: "{cm:StartMenuIcon}"

[InstallDelete]
; Wird neu gefüllt (Clip-Töne). Bis 0.6 lagen hier auch Skripte für ein extra installiertes OBS
Type: filesandordirs; Name: "{app}\obs"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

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
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: IsUpdate

[Code]
var
  DeleteUserData: Boolean;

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

// Kommt vor der Prüfung, ob Dateien gerade benutzt werden (sonst fragt Setup, ob es das Mini-Programm schließen soll)
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopMini;
  Result := '';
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
    StopMini;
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
