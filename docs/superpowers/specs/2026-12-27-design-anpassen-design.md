# Design selbst anpassen

Stand: 27.12.2026, umgesetzt auf `feat/design-anpassen`, noch nicht committet.

## Ziel
Wer Clippy benutzt, stellt das Aussehen in **Einstellungen → Design** selbst ein, ohne Code und ohne Neustart.
Bisher gingen nur Akzentfarbe, Farbverlauf und Startbildschirm.

## Was dazukommt
| Bereich | Einstellbar |
|---|---|
| Fertige Designs | Ein Klick setzt Akzent, Hintergrund, Schriftfarbe, Schriftart, Ecken und Raster auf einmal |
| Farben | Hintergrund und Schrift frei, auch hell. Leisere Töne mischt Clippy daraus, Lesbarkeit ist garantiert |
| Schrift | Nozzle (Standard), JetBrains Mono oder jede in Windows installierte Schrift |
| Ecken | 0 (eckig) bis 200 % (sehr rund) |
| Hintergrund | Raster bewegt / still / aus, Lichtflecken an / aus |
| Logo | Eigenes Bild für Logo und Fenstersymbol |
| Icons | Jedes Symbol gegen ein anderes oder ein eigenes Bild tauschen, alle umrandet oder gefüllt |
| Weitergeben | Ganzes Design als eine Datei speichern und laden, alles zurücksetzen |

## Nicht dabei
- Symbol der EXE, der Taskleisten-Verknüpfung, des Tray-Programms ClippyMini und das Logo im Startbildschirm bleiben eyt.
- Anordnung der Bedienelemente.

## Entscheidungen
- **Ein Ort:** `AppSettings.Look` (`LookSettings`, Core). Leere Werte = Standard; damit sieht Clippy ohne Änderung exakt aus wie vorher.
- **Farben** rechnet weiter `SiteColors`, jetzt mit Hintergrund und Schrift. Zu schwacher Kontrast wird korrigiert statt verboten.
- **Icons** laufen über einen Stil für alle `SymbolIcon` statt über Änderungen an jeder Stelle. Neue Symbole sind so von selbst dabei.
- **Bilder** liegen als Kopie in `%AppData%\Clippy-eyt\Design-Bilder`, benannt nach ihrer Prüfsumme.
- **Design-Datei** (`.clippydesign`) ist ein ZIP mit `design.json` und Bildern. Sie kommt von fremden Leuten: feste Größen- und Mengengrenzen, nur einfache Dateinamen, nur Bilder, ungültige Werte fallen auf Standard.

## Ansätze
1. *Theme-Dateien (XAML) zum Selbstschreiben:* mächtig, aber nicht „ganz einfach“, und fremdes XAML kann Code ausführen.
2. *Regler in den Einstellungen (gewählt):* sofort sichtbar, sicher, passt zur vorhandenen Design-Seite.

## Prüfung
Core-Tests für Farben (Standard bleibt gleich, hell und dunkel lesbar), Einstellungen und Design-Dateien; Oberfläche von Hand.
