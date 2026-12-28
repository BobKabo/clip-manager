<p align="center">
  <img src="docs/logo.png" alt="Logo von eyt.to" width="200" />
</p>

<h1 align="center">Clippy</h1>

<p align="center">
  Spiele-Clips aufnehmen, nach Spiel sortieren, schneiden und passend für Discord exportieren.<br />
  Windows-Programm auf Deutsch und Englisch.
</p>

<p align="center">
  <b>Deutsch</b> · <a href="README.en.md">English</a>
</p>

<p align="center">
  <b>Diese Version hat ein eigenes Design wie <a href="https://eyt.to">eyt.to</a>.</b><br />
  Das Programm stammt von <a href="https://github.com/KevOnFire/clip-manager">KevOnFire/clip-manager</a>.
</p>

<p align="center">
  <a href="#programm-herunterladen">Herunterladen</a>
  · <a href="#erste-schritte">Erste Schritte</a>
  · <a href="#unterschiede-zum-original">Unterschiede zum Original</a>
</p>

![Bibliothek mit acht Clips](docs/bibliothek.png)

Drück beim Spielen **F9** und Clippy speichert die letzte Minute als Clip. Danach schneidest du ihn und schickst ihn passend für Discord raus. Ein zusätzliches Aufnahme-Programm brauchst du nicht: Der Aufnahme-Kern von [OBS](https://obsproject.com) ist eingebaut. Deine Originale bleiben dabei unberührt, außer du willst sie ausdrücklich ersetzen.

## Was Clippy kann

### Aufnehmen

- **Clip per Taste:** F9 (änderbar) speichert die letzten Sekunden oder Minuten (einstellbar von 5 Sekunden bis 60 Minuten). Bis dahin liegt alles nur im Arbeitsspeicher
- **Spiele von selbst erkennen:** Nur das Spiel kommt ins Bild, nicht der Desktop. Der Clip heißt gleich nach dem Spiel
- **Bis zu sechs Tonspuren:** alles gemischt, Spiel, Mikro, Discord, Musik und Browser. Welche Programme das sind, wählst du aus
- **Mikro einstellen:** Gerät auswählen, live sehen, wie laut du im Clip bist, und lauter oder leiser stellen, auch mitten im Spiel
- **Läuft nebenher:** sitzt neben der Uhr, auch wenn Clippy zu ist, und startet auf Wunsch mit Windows
- **Schnell:** nimmt mit der Grafikkarte auf (NVIDIA, AMD oder Intel), sonst mit dem Prozessor
- **Einblendungen auf dem Monitor:** wenn ein Clip gespeichert wurde, wenn ein Spiel aufgenommen wird („Recording: Valorant“) und wenn dein Mikro länger nichts aufnimmt. Viele Designs, für den Clip auch eigene GIFs. Alle drei sind am Anfang aus

### Clips finden

- **Bibliothek:** Clips aus einem oder mehreren Ordnern als Kacheln, mit Vorschau beim Drüberfahren
- **Nach Spiel filtern:** Clippy erkennt das Spiel am Dateinamen und zeigt auf Wunsch nur dessen Clips, siehe [Spiele-Erkennung](#spiele-erkennung)
- **Ordnung halten:** Favoriten, eigene Kategorien, Suche, Sortierung, „NEU“ an frischen Clips, Clips verstecken oder viele auf einmal auswählen
- **Umbenennen, kopieren, löschen:** Gelöschtes landet im Papierkorb

### Schneiden und bearbeiten

![Editor mit Zeitleiste und Tonspuren](docs/editor.png)

- **Schneiden:** Anfang und Ende kürzen, Stellen in der Mitte rausschneiden. Schnitte merkt sich Clippy von selbst
- **Tonspuren einzeln:** Spiel, Mikro, Discord und Musik getrennt an/aus, lauter, leiser oder nur an einer Stelle stumm
- **Zeitlupe und Zeitraffer:** einzelne Stellen von 0,1× bis 4×, mit weichem Übergang
- **Zoom:** fest auf eine Stelle, von Hand über mehrere Punkte oder automatisch, dann verfolgt eine KI auf deinem PC das markierte Objekt
- **Objekte im Video:** Text, Boxen, Kreise, Unschärfe, Bilder, GIFs und eigene Sounds
- **VST3-Plugins:** Effekte wie Hall oder EQ auf Tonspuren (in den Einstellungen einschaltbar)
- **Gleichzeitige Clips:** Hast du im selben Moment noch einen Clip gespeichert, zeigt ihn die Zeitleiste und du springst direkt rüber

### Teilen

- **Export für Discord:** Clippy rechnet den Clip passend für dein Limit (ohne Nitro, Nitro Basic oder Nitro) und passt die Auflösung an. Schnell über die Grafikkarte (NVIDIA oder AMD), sonst über den Prozessor
- **Direkt in Discord senden:** Channel einmal per Webhook einrichten, danach reichen ein paar Klicks. Oder den fertigen Clip reinziehen oder kopieren
- **Als Link teilen:** Clip ohne Konto hochladen (catbox.moe), der Link liegt danach in der Zwischenablage
- **Bilder und GIFs:** das aktuelle Bild mit Strg+C kopieren oder aus einer kurzen Stelle ein GIF machen, das in Discord passt
- **Speichern:** in voller Qualität als Kopie, unter neuem Namen oder anstelle des Originals

### Aussehen

- **Eine Farbe für alles:** Knöpfe, Karten, Ränder und Hintergrund werden aus einer Farbe gemischt. Standard ist das Lime von eyt.to, ändern kannst du es unter **Einstellungen → Design**
- **Extras:** eigener Farbverlauf im Hintergrund und animierte Startbildschirme
- **Sprache:** Deutsch oder Englisch unter **Einstellungen → Programm**

![Einstellungen mit blauer Farbe](docs/farbe.png)

## Spiele-Erkennung

Neue Clips heißen nach dem Spiel, zum Beispiel `Valorant 2026-12-11 20-15-03.mp4`.

- **Welche Spiele?** Alles aus Steam, Epic, GOG, Riot und anderen Bibliotheken. Unbekannte Programme zählen nur im Vollbild als Spiel, Browser und Videoplayer nie.
- **Doch kein Spiel?** Unter **Einstellungen → Aufnahme** auf **Das ist kein Spiel** klicken, dann lässt Clippy das Programm in Ruhe.
- **Kein Bild vom Spiel?** Stell die Aufnahme auf **Ganzer Bildschirm**. Läuft das Spiel als Administrator, starte auch Clippy so.
- **In der Bibliothek:** Oben unter **Alle Spiele** wählst du ein Spiel aus oder suchst danach.
- **Clips aus anderen Programmen:** Auch Dateinamen von OBS, SteelSeries und NVIDIA werden erkannt, wenn das Spiel vor dem Datum steht.
- **Falsch zugeordnet?** Rechtsklick auf den Clip → **Spiel zuordnen**. Die Datei selbst bleibt, wie sie ist.

## Programm herunterladen

1. **[Clippy-Setup.exe](https://github.com/BobKabo/clip-manager/releases/latest)** bei der neuesten Version herunterladen und starten.
2. Windows fragt beim ersten Mal evtl. nach („Der Computer wurde durch Windows geschützt“): **Weitere Informationen → Trotzdem ausführen**.
3. Im Assistenten wählen: nur für dich oder für alle Benutzer, Zielordner, Desktop-Symbol und Startmenü-Eintrag.

Du brauchst ein 64-Bit-Windows. FFmpeg und die Aufnahme sind schon dabei.

**Updates** installierst du direkt im Programm: Oben rechts erscheint **Update auf …**. Zu älteren Versionen kommst du unter **Einstellungen → Programm** zurück.

**Entfernen** geht wie bei jedem Programm über Windows-Einstellungen → Apps. Deine Clips bleiben dabei immer liegen.

<details>
<summary>Ohne Installer</summary>

`ClipManager-win-x64.zip` bei der neuesten Version herunterladen, entpacken (nicht nach „Programme“) und `ClipManager.exe` starten. Der Ordner `ffmpeg` muss daneben liegen bleiben.

Die Datei heißt aus technischen Gründen weiter `ClipManager.exe`, genau wie im Original.

</details>

## Erste Schritte

1. **Aufnahme einschalten:** Beim ersten Start auf **Mit Clippy aufnehmen** klicken, später geht das unter **Einstellungen → Aufnahme**. Dort lässt du sie auf Wunsch auch mit Windows starten.
2. **Programme auswählen:** Auf derselben Seite festlegen, was Musik, Browser und Discord ist. Jedes bekommt eine eigene Tonspur.
3. **Spielen und F9 drücken.** Der Clip liegt danach in „Videos\Clippy“ und steht von selbst in der Bibliothek.
4. **Clip anklicken, schneiden, exportieren.**

Läuft ein anderes Aufnahme-Programm wie OBS, mach es beim Spielen zu: Pro Spiel kommt nur eins an das Bild.

## Tastenkürzel im Editor

| Taste | Was passiert |
| --- | --- |
| Leertaste oder K | Abspielen / Pause |
| ← / → | 1 Sekunde zurück / vor (mit Shift 5 Sekunden) |
| , / . | ein Bild zurück / vor |
| Pos1 / Ende | zum Anfang / Ende des Schnitts |
| I / O | Anfang / Ende hier setzen |
| S | hier teilen |
| Entf | Teil unter dem Abspielkopf rausschneiden oder wieder reinnehmen |
| Strg + Z | rückgängig |
| Strg + C | aktuelles Bild kopieren |
| Strg + ← / → | vorheriger / nächster Clip |
| Strg + Mausrad | Zeitleiste vergrößern |
| F | Vollbild (Esc beendet es) |

## Unterschiede zum Original

- **Eingebaute Aufnahme:** Das Original richtet ein extra installiertes OBS ein. Hier nimmt Clippy selbst auf, den OBS-Assistenten und die OBS-Skripte gibt es deshalb nicht mehr.
- **Design:** Farben, Schrift, Knöpfe und das wandernde Zeichen-Raster kommen von eyt.to, dazu ein eigener Startbildschirm.
- **Läuft nebenher:** Installiert wird es als „Clippy eyt“ mit eigenen Einstellungen. Favoriten und Schnitte aus dem Original werden nicht übernommen.
- **Eigene Updates:** Der Update-Knopf sucht in diesem Repository, nicht im Original.

## Credits

Programm und Idee: [KevOnFire](https://github.com/KevOnFire/clip-manager). Design dieser Version: [eyt](https://eyt.to).

Aufnahme: Teile von [OBS Studio](https://obsproject.com) und [ObsKit.NET](https://github.com/Segergren/ObsKit.NET), beide GPL-2.0.

Der Name Clippy stammt von Yippie, das Logo von [eyt.to](https://eyt.to).

"Sneaky Snitch" Kevin MacLeod (incompetech.com), Licensed under Creative Commons: By Attribution 4.0 License, http://creativecommons.org/licenses/by/4.0/

KI fürs Verfolgen: VitTrack (OpenCV Zoo) und SAM 2.1 (Meta, ONNX-Fassung von square-zero-labs), Apache License 2.0.

Fonts "Pacifico" (The Pacifico Project Authors), "Anton" (The Anton Project Authors) and "JetBrains Mono" (The JetBrains Mono Project Authors), SIL Open Font License 1.1, https://openfontlicense.org

## Für Entwickler

Ausführliche Übergabe für Agents und Entwickler: [CLAUDE.md](CLAUDE.md).

- C# / .NET 10, WPF mit [WPF-UI](https://github.com/lepoco/wpfui), NAudio für den Ton, FFmpeg als externes Programm.
- `src/ClipManager.Core`: Logik ohne Oberfläche (läuft auch unter Linux, hat Tests).
- `src/ClipManager`: WPF-Oberfläche (nur Windows).
- `src/ClipManager/Theme`: das Design (Farben, Knöpfe, Hintergrund).
- `src/ClippyMini`: kleines Tray-Programm für die Einblendungen.
- `src/ClippyRekorder`: eingebaute Aufnahme, ein eigenes Programm unter der [GPL-2.0](src/ClippyRekorder/LICENSE) mit unveränderten Teilen von OBS Studio und [ObsKit.NET](https://github.com/Segergren/ObsKit.NET). Welche Fassungen drin sind, steht in seiner `LIESMICH.txt`.
- `installer`: Inno-Setup-Skript für `Clippy-Setup.exe`.
- Tests: `dotnet test tests/ClipManager.Core.Tests`
