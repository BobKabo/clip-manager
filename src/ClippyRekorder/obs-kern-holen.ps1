# Lädt OBS und legt nur den Aufnahme-Kern neben das gebaute Programm: ohne Oberfläche, Browser, Streaming und Plugins.
# Die Dateien bleiben unverändert, denn Anti-Cheats prüfen die Signatur der Spielaufnahme.
# Neue Version: beide Werte unten ändern (Prüfsumme = SHA-256 des ZIPs) und den Build mit Selbsttest laufen lassen.
param([Parameter(Mandatory)][string]$Ziel)
$ErrorActionPreference = 'Stop'

$version = '33.0.3'
$sha256 = '18a68c325adbda6f6082d5281021a8d1e35a6432842800618e8690b71925c107'
$module = 'win-capture', 'win-wasapi', 'obs-ffmpeg', 'obs-nvenc', 'obs-qsv11', 'obs-x264'
$ohne = 'Qt6*', 'obs64.exe', 'obs-scripting.dll', 'obs-frontend-api.dll', 'lua51.dll', 'datachannel.dll'

$temp = Join-Path ([IO.Path]::GetTempPath()) "obs-kern-$version"
$zip = "$temp.zip"
Invoke-WebRequest "https://github.com/obsproject/obs-studio/releases/download/$version/OBS-Studio-$version-Windows-x64.zip" -OutFile $zip
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $sha256) { throw "Prüfsumme von OBS $version stimmt nicht" }
if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
Expand-Archive $zip -DestinationPath $temp

Get-ChildItem "$temp/bin/64bit/*" -File -Exclude ($ohne + '*.pdb') | Copy-Item -Destination $Ziel
New-Item -ItemType Directory -Force "$Ziel/data", "$Ziel/core" | Out-Null
Copy-Item "$temp/data/libobs" "$Ziel/data" -Recurse
foreach ($m in $module) { Copy-Item "$temp/core/$m" "$Ziel/core" -Recurse }
Get-ChildItem $Ziel -Recurse -Filter *.pdb | Remove-Item

# OBS braucht die Visual-C++-Laufzeit, die nicht auf jedem PC installiert ist. Microsoft erlaubt das Mitliefern dieser Dateien.
$crt = Get-ChildItem "$env:ProgramFiles/Microsoft Visual Studio/*/*/VC/Redist/MSVC/*/x64/Microsoft.VC*.CRT" -Directory |
  Sort-Object { [version]$_.Parent.Parent.Name } -Descending | Select-Object -First 1
if (-not $crt) { throw 'Visual-C++-Laufzeit nicht gefunden' }
Copy-Item "$crt/vcruntime140.dll", "$crt/vcruntime140_1.dll", "$crt/msvcp140.dll" $Ziel

foreach ($datei in 'obs.dll', 'libobs-d3d11.dll', 'libobs-winrt.dll', 'obs-ffmpeg-mux.exe', 'obs-nvenc-test.exe', 'obs-amf-test.exe',
  'obs-qsv-test.exe', 'vcruntime140.dll', 'data/libobs/default.effect', 'core/win-capture/data/inject-helper64.exe') {
  if (-not (Test-Path "$Ziel/$datei")) { throw "$datei fehlt" }
}

# Die Hooks müssen noch die Unterschrift von OBS tragen
foreach ($dll in Get-ChildItem "$Ziel/core/win-capture/data" -Filter 'graphics-hook*.dll') {
  $signatur = Get-AuthenticodeSignature $dll.FullName
  if ($signatur.Status -ne 'Valid') { throw "$($dll.Name): Signatur ist $($signatur.Status)" }
  Write-Host "$($dll.Name): $($signatur.SignerCertificate.Subject)"
}

$liesmich = "$Ziel/LIESMICH.txt"
(Get-Content $liesmich -Raw -Encoding utf8).Replace('@OBS@', $version).Replace('@COMMIT@', "$env:GITHUB_SHA") | Set-Content $liesmich -Encoding utf8BOM -NoNewline
