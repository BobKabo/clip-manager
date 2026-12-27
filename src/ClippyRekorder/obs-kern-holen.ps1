# Lädt OBS und legt nur den Aufnahme-Kern neben das gebaute Programm: ohne Oberfläche, Browser, Streaming und Skripte.
# Die Dateien bleiben unverändert, denn Anti-Cheats prüfen die Unterschrift der Spielaufnahme.
# Neue Version: beide Werte unten ändern (Prüfsumme = SHA-256 des ZIPs), dann läuft im Workflow aufnahme-testen.ps1.
param([Parameter(Mandatory)][string]$Ziel)
$ErrorActionPreference = 'Stop'

$version = '33.0.3'
$sha256 = '18a68c325adbda6f6082d5281021a8d1e35a6432842800618e8690b71925c107'
$module = 'win-capture', 'win-wasapi', 'obs-ffmpeg', 'obs-nvenc', 'obs-qsv11', 'obs-x264', 'obs-filters', 'nv-filters', 'obs-vst'

# Qt braucht nur das Modul für VST-Plugins, davon reichen drei Dateien
$ohne = 'obs64.exe', 'obs-scripting.dll', 'obs-frontend-api.dll', 'lua51.dll', 'datachannel.dll', 'Qt6Network.dll', 'Qt6Svg.dll', 'Qt6Xml.dll', '*.pdb'

$temp = [IO.Path]::GetTempPath()
$zip = Join-Path ($env:OBS_ZIP_ORDNER ?? $temp) "obs-$version.zip"
if (-not (Test-Path $zip)) {
  New-Item -ItemType Directory -Force (Split-Path $zip) | Out-Null
  Invoke-WebRequest "https://github.com/obsproject/obs-studio/releases/download/$version/OBS-Studio-$version-Windows-x64.zip" -OutFile $zip
}
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $sha256) { throw "Prüfsumme von OBS $version stimmt nicht" }
$obs = Join-Path $temp "obs-kern-$version"
if (-not (Test-Path "$obs/bin")) { Expand-Archive $zip -DestinationPath $obs }

New-Item -ItemType Directory -Force "$Ziel/data", "$Ziel/core" | Out-Null
Get-ChildItem "$obs/bin/64bit/*" -File -Exclude $ohne | Copy-Item -Destination $Ziel
Copy-Item "$obs/data/libobs" "$Ziel/data" -Recurse -Force
foreach ($m in $module) { Copy-Item "$obs/core/$m" "$Ziel/core" -Recurse -Force }
Get-ChildItem $Ziel -Recurse -Filter *.pdb | Remove-Item

# Von den Übersetzungen reichen Deutsch und Englisch
Get-ChildItem "$Ziel/core/*/data/locale" -Filter *.ini | Where-Object Name -NotIn 'de-DE.ini', 'en-US.ini' | Remove-Item

# OBS braucht die Visual-C++-Laufzeit, die nicht auf jedem PC installiert ist. Microsoft erlaubt das Mitliefern dieser Dateien.
$crt = Get-ChildItem "$env:ProgramFiles/Microsoft Visual Studio/*/*/VC/Redist/MSVC/*/x64/Microsoft.VC*.CRT" -Directory |
  Sort-Object { [version]$_.Parent.Parent.Name } -Descending | Select-Object -First 1
if (-not $crt) { throw 'Visual-C++-Laufzeit nicht gefunden' }
Copy-Item "$crt/vcruntime140.dll", "$crt/vcruntime140_1.dll", "$crt/msvcp140.dll", "$crt/msvcp140_1.dll", "$crt/msvcp140_2.dll" $Ziel

foreach ($datei in 'obs.dll', 'libobs-d3d11.dll', 'libobs-winrt.dll', 'obs-ffmpeg-mux.exe', 'obs-nvenc-test.exe', 'obs-amf-test.exe',
  'obs-qsv-test.exe', 'vcruntime140.dll', 'Qt6Core.dll', 'Qt6Gui.dll', 'Qt6Widgets.dll', 'data/libobs/default.effect',
  'core/win-capture/data/inject-helper64.exe', 'core/obs-filters/obs-filters.dll') {
  if (-not (Test-Path "$Ziel/$datei")) { throw "$datei fehlt" }
}

# Die Hooks müssen noch die Unterschrift von OBS tragen
foreach ($dll in Get-ChildItem "$Ziel/core/win-capture/data" -Filter 'graphics-hook*.dll') {
  $signatur = Get-AuthenticodeSignature $dll.FullName
  if ($signatur.Status -ne 'Valid') { throw "$($dll.Name): Signatur ist $($signatur.Status)" }
  Write-Host "$($dll.Name): $($signatur.SignerCertificate.Subject)"
}

$liesmich = "$Ziel/LIESMICH.txt"
(Get-Content $liesmich -Raw -Encoding utf8).Replace('@OBS@', $version).Replace('@COMMIT@', "$($env:QUELL_COMMIT ?? $env:GITHUB_SHA ?? 'main')") | Set-Content $liesmich -Encoding utf8BOM -NoNewline
$groesse = (Get-ChildItem $Ziel -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Aufnahme-Kern liegt bereit: {0:N0} MB" -f $groesse)
