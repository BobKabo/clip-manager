# Testet die eingebaute Aufnahme im GitHub-Workflow unter echtem Windows: erst den Rekorder allein (Bildschirm, Vollbild-Programm),
# dann zusammen mit Clippy (startet mit, erkennt ein "Steam-Spiel", F9 speichert, Clip-Ordner kommt in die Bibliothek)
# und die Bedienung in Clippys Einstellungen (Clip-Länge ändern, „Clip speichern“). Die Aufnahme selbst hat kein Fenster.
# ffplay spielt das Spiel. Eine Grafikkarte oder Tongeräte gibt es hier nicht, das kann nur ein echter PC zeigen.
# Aufruf: pwsh src/ClippyRekorder/aufnahme-testen.ps1 -Programm publish -Out aufnahme-test
param(
    [Parameter(Mandatory)] [string] $Programm,
    [Parameter(Mandatory)] [string] $Out
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$Programm = (Resolve-Path $Programm).Path
$rekorder = "$Programm/rekorder/ClippyRekorder.exe"
$ff = "$Programm/ffmpeg"
$daten = "$env:LOCALAPPDATA/Clippy-eyt/rekorder"
$protokoll = "$daten/protokoll.txt"
$stand = "$env:APPDATA/Clippy-eyt/rekorder.txt"
$testbild = '-an -f lavfi -i testsrc2=size=1280x720:rate=60'
$fehler = 0

function Notiz([string] $text) { Write-Host $text; Add-Content -Path "$Out/ergebnis.txt" -Value $text -Encoding utf8 }
function Pruefe([bool] $ok, [string] $was) {
    if ($ok) { Notiz "OK     $was" } else { Notiz "FEHLER $was"; $script:fehler++ }
}
function Foto([string] $name) { & "$ff/ffmpeg.exe" -v error -y -f gdigrab -i desktop -frames:v 1 "$Out/$name.png" }
function Warte([scriptblock] $bis, [int] $sekunden) {
    for ($i = 0; $i -lt $sekunden * 2 -and -not (& $bis); $i++) { Start-Sleep -Milliseconds 500 }
}

Add-Type -Namespace Test -Name Fenster -MemberDefinition @'
[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, System.UIntPtr extra);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr window);
[DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();
'@
function Taste([byte] $taste) {
    [Test.Fenster]::keybd_event($taste, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 200
    [Test.Fenster]::keybd_event($taste, 0, 2, [UIntPtr]::Zero)
}
# Windows lässt nur nach einem Tastendruck ein anderes Fenster nach vorne. Ein echtes Spiel ist beim Spielen immer vorne.
function NachVorne($programm) {
    $programm.Refresh()
    [Test.Fenster]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [Test.Fenster]::SetForegroundWindow($programm.MainWindowHandle) | Out-Null
    [Test.Fenster]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
    Start-Sleep 1
    Notiz "       Vorne: $([Test.Fenster]::GetForegroundWindow()), gewollt: $($programm.MainWindowHandle)"
}
function PruefeClip($clip, [string] $was, [string[]] $spuren) {
    $info = & "$ff/ffprobe.exe" -v error -show_streams -show_format -of json $clip.FullName | ConvertFrom-Json
    $namen = @(($info.streams | Where-Object codec_type -eq audio).tags.handler_name)
    $hell = & "$ff/ffmpeg.exe" -v error -sseof -2 -i $clip.FullName -vf 'signalstats,metadata=print:key=lavfi.signalstats.YAVG:file=-' -frames:v 1 -f null -
    $wert = [double]("$hell" -replace '(?s).*YAVG=([\d.]+).*', '$1')
    Notiz "       $($clip.Name), $($info.format.duration) s, Helligkeit $wert, Spuren: $($namen -join ', ')"
    Pruefe (($namen -join ',') -eq ($spuren -join ',')) "${was}: Tonspuren heißen richtig"
    Pruefe (($info.streams | Where-Object codec_type -eq video).tags.handler_name -eq 'ClippyVideo') "${was}: Clippy erkennt den Clip als eigenen"
    Pruefe ($wert -gt 30) "${was}: Bild ist nicht schwarz"
    if ($was -ne 'Monitor') {
        $hell = & "$ff/ffmpeg.exe" -v error -i $clip.FullName -vf 'signalstats,metadata=print:key=lavfi.signalstats.YAVG:file=-' -frames:v 1 -f null -
        $wert = [double]("$hell" -replace '(?s).*YAVG=([\d.]+).*', '$1')
        Pruefe ($wert -gt 30) "${was}: Clip fängt nicht schwarz an (Helligkeit $wert)"
    }
    return [double]$info.format.duration
}

# 1) Rekorder allein
$spiel = Start-Process "$ff/ffplay.exe" -PassThru -ArgumentList "-fs $testbild"
Start-Sleep 4
foreach ($bild in 'Monitor', 'Game') {
    if ($bild -eq 'Game') { NachVorne $spiel }
    $p = Start-Process $rekorder -PassThru -ArgumentList '--selbsttest', "`"$Out/$bild`"", $bild
    $fertig = $p.WaitForExit(90000)
    if (-not $fertig) { $p.Kill() }
    Copy-Item $protokoll "$Out/$bild.txt" -ErrorAction SilentlyContinue
    Pruefe ($fertig -and $p.ExitCode -eq 0) "${bild}: Selbsttest"
    $clip = Get-ChildItem "$Out/$bild" -Filter *.mp4 -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $clip) { Pruefe $false "${bild}: Clip gespeichert"; Get-Content $protokoll; continue }
    $erste = if ($bild -eq 'Game') { 'Spiel' } else { 'PC-Ton' }
    $dauer = (PruefeClip $clip $bild @('Alles', $erste, 'Mikro', 'Discord', 'Musik', 'Browser'))[-1]
    Pruefe ($dauer -ge 9.5 -and $dauer -le 11.5) "${bild}: 10 s eingestellt, $dauer s bekommen"
}
$spiel.Kill()

# 2) Mit Clippy. Ein Browser im Vollbild darf nicht als Spiel gelten. Das "Steam-Spiel" läuft im normalen Fenster und muss am Ordner
#    erkannt und nach dem Namen aus Steam benannt werden.
$steam = "$Out/Steam/steamapps"
New-Item -ItemType Directory -Force "$steam/common", "$env:APPDATA/Clippy-eyt" | Out-Null
Copy-Item $ff "$steam/common/testspiel_ordner" -Recurse
Rename-Item "$steam/common/testspiel_ordner/ffplay.exe" spiel.exe
Copy-Item $ff "$Out/browser" -Recurse
Rename-Item "$Out/browser/ffplay.exe" zen.exe
'"AppState" { "appid" "1" "name" "Mein Testspiel: Teil 2™" "installdir" "testspiel_ordner" }' | Set-Content "$steam/appmanifest_1.acf"
# LastRunVersion: sonst kommt auf main, wo es das Release schon gibt, „Was ist neu“, und unter einem offenen Fenster wechselt Clippy die Seite nicht
Set-Content "$env:APPDATA/Clippy-eyt/settings.json" '{ "RecorderEnabled": true, "LastRunVersion": "999.0.0" }' -Encoding utf8NoBOM
Set-Content "$env:APPDATA/Clippy-eyt/einblendung.txt" "an=1" -Encoding utf8NoBOM

$clippy = Start-Process "$Programm/ClipManager.exe" -PassThru
Warte { (Test-Path $stand) -and (Get-Content $stand -Raw) -match 'state=waiting[\s\S]*starting=0' } 40
Pruefe ((Test-Path $stand) -and (Get-Content $stand -Raw) -match 'state=waiting[\s\S]*starting=0') 'Aufnahme startet mit Clippy und wartet auf ein Spiel'
Start-Sleep 6

$browser = Start-Process "$Out/browser/zen.exe" -PassThru -ArgumentList "-fs $testbild"
Start-Sleep 3; NachVorne $browser; Start-Sleep 4
$browser.Kill()
Pruefe ((Get-Content $protokoll -Raw) -notmatch 'Spiel erkannt:[^\n]*zen\.exe') 'Browser im Vollbild gilt nicht als Spiel'

$spiel = Start-Process "$steam/common/testspiel_ordner/spiel.exe" -PassThru -ArgumentList "-x 800 -y 600 $testbild"
Start-Sleep 3; NachVorne $spiel
Warte { (Get-Content $stand -Raw) -match 'state=capturing' } 20
Pruefe ((Get-Content $stand -Raw) -match 'state=capturing\s+game=Mein Testspiel Teil 2\s') 'Spiel aus Steam im normalen Fenster erkannt'
Start-Sleep 8
Taste 0x78 # F9
Start-Sleep -Milliseconds 2500; Foto '1-clip-im-spiel'
Start-Sleep 3
# Der Testrechner hat kein Mikro: Das ist dasselbe wie ein abgestecktes
Pruefe ((Get-Content $stand -Raw) -match 'mic=silent') 'Mikro ohne Ton wird bemerkt'
$clips = @(Get-ChildItem "$([Environment]::GetFolderPath('MyVideos'))/Clippy" -Filter *.mp4 -ErrorAction SilentlyContinue)
Pruefe ($clips.Count -eq 1 -and $clips[0].Name -like 'Mein Testspiel Teil 2 20*') "F9 speichert den Clip mit richtigem Namen: $($clips.Name -join ', ')"
if ($clips) { PruefeClip $clips[0] 'Clippy' @('Alles', 'Spiel', 'Mikro', 'Discord', 'Musik', 'Browser') | Out-Null }

$ordner = (Get-Content "$env:APPDATA/Clippy-eyt/settings.json" -Raw | ConvertFrom-Json).ClipFolders
Pruefe (@(@($ordner) -like '*\Clippy').Count -eq 1) "Clip-Ordner steht in der Bibliothek: $ordner"
Pruefe (-not $clippy.HasExited) 'Clippy läuft noch'
NachVorne $clippy; Start-Sleep 5; Foto '2-bibliothek'

# Aufnahme in Clippys Einstellungen bedienen
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
function Finde([string] $eigenschaft, [string] $wert) {
    $clippy.Refresh()
    $fenster = [Windows.Automation.AutomationElement]::FromHandle($clippy.MainWindowHandle)
    $fenster.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::$eigenschaft, $wert))
}
function Klick([string] $name) { (Finde 'NameProperty' $name).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Waehle([string] $name) { (Finde 'NameProperty' $name).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
function Gewaehlt([string] $name) { (Finde 'NameProperty' $name).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected }
Klick 'Einstellungen'
Start-Sleep 2
Waehle 'einblendung'; Start-Sleep 2; Foto '4-einblendung'
Waehle 'aufnahme'; Start-Sleep 2; Foto '4-aufnahme'
Waehle 'Clip-Länge: 30 s'
Warte { (Get-Content $stand -Raw) -match 'starting=0[\s\S]*length=30\s' } 20
Pruefe ((Get-Content "$daten/einstellungen.json" -Raw | ConvertFrom-Json).ClipSeconds -eq 30) 'Clippy speichert die Clip-Länge'
Pruefe ((Get-Content $protokoll -Raw) -match 'Puffer läuft: 30 s') 'Aufnahme übernimmt die Clip-Länge sofort'
$starts = [regex]::Matches((Get-Content $protokoll -Raw), 'Puffer läuft').Count
(Finde 'NameProperty' 'Mikro-Lautstärke').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue(6)
Warte { (Get-Content $protokoll -Raw) -match 'Mikro: Standard, 6 dB' } 10
Start-Sleep 1
Pruefe ((Get-Content "$daten/einstellungen.json" -Raw | ConvertFrom-Json).MicrophoneDb -eq 6) 'Clippy speichert die Mikro-Lautstärke'
Pruefe ((Get-Content $protokoll -Raw) -match 'Mikro: Standard, 6 dB') 'Aufnahme übernimmt die Mikro-Lautstärke'
Pruefe ([regex]::Matches((Get-Content $protokoll -Raw), 'Puffer läuft').Count -eq $starts) 'Puffer läuft dabei weiter'
NachVorne $spiel
Warte { (Get-Content $stand -Raw) -match 'state=capturing' } 20
Start-Sleep 6
Klick 'Clip speichern'
Warte { (Get-Content $stand -Raw) -match 'clip=[^\r\n]+' -and @(Get-ChildItem "$([Environment]::GetFolderPath('MyVideos'))/Clippy" -Filter 'Mein Testspiel*.mp4').Count -eq 2 } 20
$clips = @(Get-ChildItem "$([Environment]::GetFolderPath('MyVideos'))/Clippy" -Filter 'Mein Testspiel*.mp4')
Pruefe ($clips.Count -eq 2) "Knopf in Clippy speichert einen Clip: $($clips.Name -join ', ')"
NachVorne $clippy; Start-Sleep 2; Foto '5-aufnahme-im-spiel'
(Finde 'AutomationIdProperty' 'SectionScroller').GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(-1, 100)
Start-Sleep 1; Foto '6-aufnahme-unten'
$spiel.Kill()
Pruefe (-not $clippy.HasExited) 'Clippy läuft nach dem Einstellen noch'

# Zweiter Start (oder Klick auf das Symbol neben der Uhr) öffnet kein eigenes Fenster, sondern Clippys Seite
Waehle 'allgemein'; Start-Sleep 1
Start-Process $rekorder
Warte { Gewaehlt 'aufnahme' } 20
Pruefe (Gewaehlt 'aufnahme') 'ClippyRekorder.exe öffnet die Seite in Clippy'
Start-Sleep 2; Foto '3-aufnahme'
$laeuft = @(Get-Process ClippyRekorder)
Pruefe ($laeuft.Count -eq 1) 'Aufnahme läuft nur einmal'
Pruefe (@($laeuft | Where-Object MainWindowHandle -ne 0).Count -eq 0) 'Aufnahme hat kein eigenes Fenster'
Pruefe (@(Get-Process ClipManager).Count -eq 1) 'Clippy läuft nur einmal'

# 3) Beenden wie Installer und Update
$p = Start-Process $rekorder -PassThru -ArgumentList '--beenden'
Pruefe ($p.WaitForExit(40000) -and $p.ExitCode -eq 0) 'Aufnahme lässt sich beenden'
Pruefe ($null -eq (Get-Process ClippyRekorder -ErrorAction SilentlyContinue)) 'Aufnahme ist wirklich zu'
Pruefe ((Get-Content $stand -Raw) -match 'state=closed') 'Clippy erfährt, dass die Aufnahme zu ist'
$clippy.Kill()
Start-Process "$Programm/ClippyMini.exe" '--beenden' -Wait
Copy-Item $protokoll "$Out/clippy.txt"
Copy-Item "$env:LOCALAPPDATA/Clippy-eyt/log.txt" "$Out/clippy-log.txt" -ErrorAction SilentlyContinue
if ($fehler) { Get-Content "$Out/clippy.txt", "$Out/clippy-log.txt" -ErrorAction SilentlyContinue }
Remove-Item "$Out/Steam", "$Out/browser" -Recurse -Force -ErrorAction SilentlyContinue
Notiz "Fehler: $fehler"

# Bildschirmfotos zusätzlich ins Log, damit man sie ohne Artifact-Download ansehen kann
Write-Host '::group::Bildschirmfotos (Base64)'
foreach ($f in Get-ChildItem $Out -Filter *.png) {
    & "$ff/ffmpeg.exe" -v error -y -i $f.FullName -q:v 4 "$Out/$($f.BaseName).jpg"
    Write-Host "BILD $($f.BaseName) $([Convert]::ToBase64String([IO.File]::ReadAllBytes("$Out/$($f.BaseName).jpg")))"
}
Write-Host '::endgroup::'
exit $fehler
