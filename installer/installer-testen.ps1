# Testet den fertigen Installer im GitHub-Workflow (Windows-Runner) und macht Bildschirmfotos jeder Seite:
# normal installieren, Update-Modus wie der Update-Knopf, wieder deinstallieren.
# Aufruf: pwsh installer/installer-testen.ps1 -Setup setup-out/Clippy-Setup.exe -Out installer-bilder
param(
    [Parameter(Mandatory)] [string] $Setup,
    [Parameter(Mandatory)] [string] $Out
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$Setup = (Resolve-Path $Setup).Path
$log = Join-Path $Out 'ergebnis.txt'
$shell = New-Object -ComObject WScript.Shell
$fehler = 0

function Notiz([string] $text) { Write-Host $text; Add-Content -Path $log -Value $text -Encoding utf8 }
function Pruefe([bool] $ok, [string] $was) {
    if ($ok) { Notiz "OK     $was" } else { Notiz "FEHLER $was"; $script:fehler++ }
}

function Foto([string] $name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $Out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

Add-Type -Namespace Clippy -Name Fenster -MemberDefinition @'
[DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr hWnd);
'@

# Prozess, dem das Fenster im Vordergrund gehört
function VordergrundPid {
    $id = [uint32] 0
    [void] [Clippy.Fenster]::GetWindowThreadProcessId([Clippy.Fenster]::GetForegroundWindow(), [ref] $id)
    return [int] $id
}

# Holt das Fenster des Installers/Deinstallers nach vorne und drückt eine Taste.
# Die Taste geht NUR raus, wenn genau dieses Fenster vorne ist. Sonst landete sie in der Konsole
# des GitHub-Runners (11.12.2026: Runner verlor danach die Verbindung, Build hing 49 Minuten).
function Taste([string] $muster, [string] $taste) {
    # Muster = Prozessname. Ohne Muster: jüngstes Fenster, dessen Titel nach Clippy-Setup/Entfernen aussieht
    # (der Deinstaller läuft als Kopie unter einem zufälligen Namen im Temp-Ordner).
    for ($versuch = 0; $versuch -lt 10; $versuch++) {
        if ($muster) {
            $p = Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.ProcessName -like $muster } | Select-Object -Last 1
        } else {
            $p = Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.ProcessName -ne 'ClipManager' -and
                $_.MainWindowTitle -match 'Clippy|ntfernen|einstall' } | Sort-Object StartTime -Descending | Select-Object -First 1
        }
        if ($p) {
            if ((VordergrundPid) -ne $p.Id) {
                [void] $shell.AppActivate($p.Id)
                Start-Sleep -Milliseconds 300
                if ((VordergrundPid) -ne $p.Id) { [void] [Clippy.Fenster]::SetForegroundWindow($p.MainWindowHandle) }
            }
            Start-Sleep -Milliseconds 400
            # Dialoge (Nachfragen) gehören zum selben Prozess, auch wenn sie nicht das Hauptfenster sind
            if ((VordergrundPid) -eq $p.Id) {
                Notiz "       Taste $taste an $($p.ProcessName): $($p.MainWindowTitle)"
                [System.Windows.Forms.SendKeys]::SendWait($taste)
                return
            }
        }
        Start-Sleep -Milliseconds 600
    }
    Notiz "FEHLER Taste ${taste}: passendes Fenster nicht im Vordergrund, nichts gedrückt"
    $script:fehler++
}

# Räumt am Ende alles weg, was der Test gestartet hat (sonst hält es den Schritt offen)
function Aufraeumen {
    Get-Process | Where-Object { $_.ProcessName -like 'Clippy-Setup*' -or $_.ProcessName -like '_unins*' -or
        $_.ProcessName -in 'ClipManager', 'ClippyMini', 'ClippyRekorder' -or $_.ProcessName -like 'unins0*' } | Stop-Process -Force -ErrorAction SilentlyContinue
}

$appDir = Join-Path $env:LOCALAPPDATA 'Programs\Clippy eyt'
$exe = Join-Path $appDir 'ClipManager.exe'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Clippy eyt.lnk'
$startmenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Clippy eyt.lnk'

# 1) Normale Installation, Seite für Seite mit Enter (= Standard-Knopf)
Notiz "Installer: $Setup ($([math]::Round((Get-Item $Setup).Length / 1MB, 1)) MB)"
# Das Windows auf GitHub ist englisch, die Tasten unten passen zum deutschen Assistenten
$proc = Start-Process $Setup -ArgumentList '/LANG=de' -PassThru
Start-Sleep 6; Foto '1-fuer-wen'
Taste 'Clippy-Setup*' '{ENTER}'   # Nur für mich (empfohlen)
Start-Sleep 4; Foto '2-willkommen'
Taste 'Clippy-Setup*' '{ENTER}'
Start-Sleep 2; Foto '3-zielordner'
Taste 'Clippy-Setup*' '{ENTER}'
Start-Sleep 2; Foto '4-symbole'
Taste 'Clippy-Setup*' '{ENTER}'
Start-Sleep 2; Foto '5-bereit'
Taste 'Clippy-Setup*' '{ENTER}'
Start-Sleep 2; Foto '6-installiere'
# Fertig, wenn die letzte Seite da ist (Titel bleibt gleich, also an der fertigen Installation + Wartezeit erkennen)
for ($i = 0; $i -lt 120 -and -not (Test-Path (Join-Path $appDir 'unins000.dat')); $i++) { Start-Sleep 1 }
Start-Sleep 10; Foto '7-fertig'
Taste 'Clippy-Setup*' ' '         # Haken "Clippy jetzt starten" raus
Start-Sleep 1
Taste 'Clippy-Setup*' '{ENTER}'   # Fertigstellen
for ($i = 0; $i -lt 3 -and -not $proc.WaitForExit(10000); $i++) { Taste 'Clippy-Setup*' '{ENTER}' }
Pruefe ($proc.HasExited) 'Setup nach "Fertigstellen" zu'
Get-Process ClipManager -ErrorAction SilentlyContinue | Stop-Process -Force

Pruefe (Test-Path $exe) "ClipManager.exe in $appDir"
Pruefe (Test-Path (Join-Path $appDir 'ffmpeg\ffmpeg.exe')) 'ffmpeg mitinstalliert'
$mini = Join-Path $appDir 'ClippyMini.exe'
Pruefe (Test-Path $mini) 'Mini-Programm für die Einblendung mitinstalliert'
$rekorder = Join-Path $appDir 'rekorder\ClippyRekorder.exe'
Pruefe ((Test-Path $rekorder) -and (Test-Path (Join-Path $appDir 'rekorder\obs.dll'))) 'Aufnahme mitinstalliert'
Pruefe (Test-Path (Join-Path $appDir 'unins000.exe')) 'Deinstaller vorhanden (daran erkennt Clippy die Installation)'
Pruefe (Test-Path $desktop) 'Desktop-Symbol'
Pruefe (Test-Path $startmenu) 'Startmenü-Eintrag'
$uninstallKey = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue |
    Where-Object { $_.PSChildName -like '*71D7D7C5-0AC6-4C61-AC9C-D7EF3A7E2C95*' }
Pruefe ($null -ne $uninstallKey) 'Eintrag unter "Apps & Features"'
if ($uninstallKey) { Notiz ("       Version dort: " + (Get-ItemProperty $uninstallKey.PSPath).DisplayVersion) }

# Einblendung und eingebaute Aufnahme einschalten: Beide Programme laufen dann beim Update und beim Deinstallieren im Hintergrund
New-Item -ItemType Directory -Force (Join-Path $env:APPDATA 'Clippy-eyt') | Out-Null
Set-Content (Join-Path $env:APPDATA 'Clippy-eyt\einblendung.txt') "an=1`nautostart=1`naufnahme=1" -Encoding utf8NoBOM
@{ video = @{ source = 'monitor'; fpsNum = 30; outputHeight = 480 }; encoder = @{ id = 'obs_x264'; settings = @{ rate_control = 'CBR'; bitrate = 1500; preset = 'veryfast' } }
   audio = @{ tracks = @(@{ name = 'Alles'; bitrate = 128 }) }; sources = @(); clip = @{ seconds = 10; folder = (Join-Path $env:TEMP 'test-clips') } } |
    ConvertTo-Json -Depth 9 | Set-Content (Join-Path $env:APPDATA 'Clippy-eyt\aufnahme.json') -Encoding utf8NoBOM
$stand = Join-Path $env:APPDATA 'Clippy-eyt\aufnahme-stand.txt'
function NimmtAuf([int] $sekunden) {
    for ($i = 0; $i -lt $sekunden; $i++) {
        $p = Get-Process ClippyRekorder -ErrorAction SilentlyContinue
        if ($p -and (Test-Path $stand) -and (Get-Content $stand -Raw) -match "recorder=capturing[\s\S]*pid=$($p.Id)\b") { return $p }
        Start-Sleep 1
    }
}
Start-Process $mini
$rekVorher = NimmtAuf 40
Pruefe ($null -ne $rekVorher) 'Eingebaute Aufnahme läuft'
$vorher = Get-Process ClippyMini -ErrorAction SilentlyContinue
Pruefe ($null -ne $vorher) 'Mini-Programm läuft'
# Bis v0.29 startete die Aufnahme selbst mit Windows, nach dem Update macht das nur noch das Mini-Programm
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
Set-ItemProperty $run 'Clippy eyt Aufnahme' "`"$rekorder`" --tray"
Set-Content (Join-Path $env:APPDATA 'Clippy-eyt\settings.json') '{ "RecorderEnabled": true, "RecorderAutostart": true, "LastRunVersion": "999.0.0" }' -Encoding utf8NoBOM

# 2) Update wie der Update-Knopf: Desktop-Symbol vorher löschen, es darf nicht wiederkommen
Remove-Item $desktop -ErrorAction SilentlyContinue
Get-Process ClipManager -ErrorAction SilentlyContinue | Stop-Process -Force
$upd = Start-Process $Setup -ArgumentList '/SILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /UPDATE' -PassThru
Start-Sleep 3; Foto '8-update-fortschritt'
$upd.WaitForExit(180000) | Out-Null
Pruefe ($upd.ExitCode -eq 0) "Update-Modus beendet (Code $($upd.ExitCode))"
Start-Sleep 8
$laeuft = Get-Process ClipManager -ErrorAction SilentlyContinue
Pruefe ($null -ne $laeuft) 'Clippy startet nach dem Update von selbst'
Foto '9-clippy-nach-update'
$nachher = Get-Process ClippyMini -ErrorAction SilentlyContinue
Pruefe ($null -ne $nachher -and $nachher.Id -ne $vorher.Id) 'Mini-Programm wurde fürs Update beendet und läuft wieder'
$rekNachher = NimmtAuf 40
Pruefe ($null -ne $rekNachher -and $rekNachher.Id -ne $rekVorher.Id) 'Aufnahme wurde fürs Update beendet und nimmt wieder auf'
Pruefe ($null -eq (Get-ItemProperty $run).'Clippy eyt Aufnahme') 'Alter Autostart der Aufnahme ist weg'
Pruefe ((Get-ItemProperty $run).'Clippy eyt Einblendung' -like '*ClippyMini.exe*') 'Mini-Programm startet mit Windows'
$laeuft | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep 2
Pruefe (-not (Test-Path $desktop)) 'Gelöschtes Desktop-Symbol bleibt nach Update weg'
Pruefe (Test-Path $startmenu) 'Startmenü-Eintrag bleibt nach Update'

# 2b) Von Hand drüberinstallieren, während Clippy hängt und ein fremdes Programm (wie das Snipping Tool) eine DLL von OBS geladen hat
Add-Type -Namespace Clippy -Name Prozess -MemberDefinition '[DllImport("ntdll.dll")] public static extern int NtSuspendProcess(System.IntPtr process);'
$hook = Join-Path $appDir 'rekorder\core\win-capture\data\graphics-hook64.dll'
# 1 = nur laden, nichts daraus starten
$fremdCode = "Add-Type -Namespace T -Name K -MemberDefinition '[DllImport(""kernel32.dll"", CharSet = CharSet.Unicode)] public static extern System.IntPtr LoadLibraryExW(string f, System.IntPtr z, uint a);'; " +
    "if ([T.K]::LoadLibraryExW('$hook', [IntPtr]::Zero, 1) -eq [IntPtr]::Zero) { exit 1 }; Start-Sleep 300"
$fremd = Start-Process pwsh -ArgumentList '-NoProfile', '-EncodedCommand', ([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($fremdCode))) -WindowStyle Hidden -PassThru
$haengt = Start-Process $exe -PassThru
Start-Sleep 12
Pruefe (-not $fremd.HasExited) 'Fremdes Programm hat die DLL geladen'
$gesperrt = $false
try { [IO.File]::Open($hook, 'Open', 'ReadWrite', 'ReadWrite').Dispose() } catch { $gesperrt = $true }
Pruefe $gesperrt 'DLL ist dadurch gesperrt'
[void] [Clippy.Prozess]::NtSuspendProcess($haengt.Handle)
# Gehört nicht zu Clippy, liegt aber im selben Ordner und ist offen: muss so heißen bleiben
$fremdeDatei = Join-Path $appDir 'rekorder\fremd.dll'
Set-Content $fremdeDatei 'fremd'
$offeneDatei = [IO.File]::Open($fremdeDatei, 'Open', 'Read', 'Read, Delete')
$setupLog = Join-Path $Out 'setup-von-hand.txt'
$hand = Start-Process $Setup -ArgumentList '/LANG=de', '/NORESTART', "/LOG=`"$setupLog`"" -PassThru
Start-Sleep 6
# Willkommen, Zielordner, Symbole, Bereit
foreach ($seite in 1..4) { Taste 'Clippy-Setup*' '{ENTER}'; Start-Sleep 2 }
Start-Sleep 5; Foto '10-clippy-offen-frage'
Pruefe (-not $haengt.HasExited) 'Setup fragt, bevor es Clippy schließt'
Taste 'Clippy-Setup*' '{ENTER}'  # Ja, schließen
for ($i = 0; $i -lt 90 -and -not ((Test-Path $setupLog) -and (Get-Content $setupLog -Raw) -match 'Installation process succeeded'); $i++) { Start-Sleep 1 }
Start-Sleep 5; Foto '11-von-hand-fertig'
Pruefe ((Get-Content $setupLog -Raw) -match 'Installation process succeeded') 'Drüberinstallieren klappt'
Pruefe $haengt.HasExited 'Hängendes Clippy wurde beendet'
Pruefe (-not $fremd.HasExited) 'Fremdes Programm läuft weiter'
Pruefe ((Test-Path $hook) -and (Test-Path "$hook.clippy-alt1")) 'Gesperrte DLL ist umbenannt, die neue liegt da'
Pruefe (Test-Path $fremdeDatei) 'Fremde Datei im selben Ordner heißt noch gleich'
$offeneDatei.Dispose()
Remove-Item $fremdeDatei
$fremd | Stop-Process -Force
Taste 'Clippy-Setup*' ' '        # Haken "Clippy jetzt starten" raus
Start-Sleep 1
Taste 'Clippy-Setup*' '{ENTER}'
for ($i = 0; $i -lt 3 -and -not $hand.WaitForExit(10000); $i++) { Taste 'Clippy-Setup*' '{ENTER}' }
Pruefe $hand.HasExited 'Setup danach zu'

# 2c) Update, während Clippy noch offen ist: Es wird normal geschlossen, alte Reste verschwinden
$offen = Start-Process $exe -PassThru
Start-Sleep 12
$upd = Start-Process $Setup -ArgumentList '/SILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /UPDATE' -PassThru
$upd.WaitForExit(180000) | Out-Null
Start-Sleep 8
Pruefe ($upd.ExitCode -eq 0 -and $offen.HasExited) 'Update schließt ein offenes Clippy selbst'
Pruefe ($null -ne (Get-Process ClipManager -ErrorAction SilentlyContinue)) 'Clippy läuft danach wieder'
Pruefe ($null -eq (Get-ChildItem $appDir -Recurse -Filter '*.clippy-alt*')) 'Umbenannte Datei vom letzten Mal ist weg'

# 3) Deinstallieren: Nachfrage, dann Frage nach den eigenen Daten (Standard: behalten)
$dataDir = Join-Path $env:APPDATA 'Clippy-eyt'
New-Item -ItemType Directory -Force $dataDir | Out-Null
Set-Content (Join-Path $dataDir 'test.txt') 'bleibt' -Encoding utf8
$un = Start-Process (Join-Path $appDir 'unins000.exe') -PassThru
Start-Sleep 4; Foto '12-deinstallieren'
Taste '' 'j'                     # Ja, entfernen (Standard-Knopf ist dort Nein)
Start-Sleep 4; Foto '13-daten-frage'
Taste '' '{ENTER}'               # Nein, behalten (Standard)
# ClipManager.exe geht zuerst, der Rest kann noch dauern
for ($i = 0; $i -lt 60 -and ((Test-Path $exe) -or (Test-Path (Split-Path $rekorder))); $i++) { Start-Sleep 1 }
Start-Sleep 2; Foto '14-entfernt'
Taste '' '{ENTER}'
Start-Sleep 3
Pruefe (-not (Test-Path $exe)) 'Programm entfernt'
Pruefe (-not (Test-Path $mini)) 'Mini-Programm entfernt'
Pruefe (-not (Test-Path (Split-Path $rekorder))) 'Eingebaute Aufnahme entfernt'
Pruefe ($null -eq (Get-Process ClippyRekorder -ErrorAction SilentlyContinue)) 'Aufnahme läuft nicht mehr'
Pruefe ($null -eq (Get-ItemProperty $run).'Clippy eyt Einblendung') 'Autostart-Eintrag entfernt'
Pruefe (-not (Test-Path $startmenu)) 'Startmenü-Eintrag entfernt'
Pruefe (Test-Path (Join-Path $dataDir 'test.txt')) 'Eigene Daten bei "Nein" behalten'

# 5) Englischer Assistent: nur ansehen
Start-Process $Setup -ArgumentList '/LANG=en'
Start-Sleep 6; Foto '15-englisch-fuer-wen'
Taste 'Clippy-Setup*' '{ENTER}'
Start-Sleep 4; Foto '16-englisch-willkommen'

Aufraeumen
Notiz "Fehler: $fehler"

# Bildschirmfotos zusätzlich klein als JPEG ins Log (Base64), damit man sie ohne Artifact-Download ansehen kann
Write-Host "::group::Bildschirmfotos (Base64)"
$jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
$par = New-Object System.Drawing.Imaging.EncoderParameters 1
$par.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 80L
foreach ($f in Get-ChildItem $Out -Filter *.png | Sort-Object { [int]($_.BaseName -split '-')[0] }) {
    $img = [System.Drawing.Image]::FromFile($f.FullName)
    $ms = New-Object System.IO.MemoryStream
    $img.Save($ms, $jpeg, $par); $img.Dispose()
    Write-Host "BILD $($f.BaseName) $([Convert]::ToBase64String($ms.ToArray()))"
}
Write-Host "::endgroup::"
exit $fehler
