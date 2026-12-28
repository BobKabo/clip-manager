<p align="center">
  <img src="docs/logo.png" alt="eyt.to logo" width="200" />
</p>

<h1 align="center">Clippy</h1>

<p align="center">
  Record game clips, sort them by game, cut them and export them to fit Discord.<br />
  Windows program, in English and German.
</p>

<p align="center">
  <a href="README.md">Deutsch</a> · <b>English</b>
</p>

<p align="center">
  Based on <a href="https://github.com/KevOnFire/clip-manager">KevOnFire/clip-manager</a>, with its own design like <a href="https://eyt.to">eyt.to</a>.
</p>

Press **F9** while playing and Clippy saves the last minute as a clip. Then cut it and send it out in a size that fits Discord. You don't need a separate recording program: the recording core of [OBS](https://obsproject.com) is built in. Your originals stay untouched unless you explicitly replace them.

## What Clippy can do

- **Record:** one key saves the last seconds or minutes (adjustable from 5 seconds to 60 minutes). Games are detected by themselves, with up to six audio tracks (everything mixed, game, mic, Discord, music, browser)
- **Find clips:** library with previews, filter by game, favorites, categories, search
- **Edit:** cut, change the volume of single tracks, slow motion and time-lapse, zoom with AI tracking, text, boxes, blur, images, GIFs and sounds, VST3 plugins
- **Share:** export to fit your Discord limit, send straight to a Discord channel, copy images or make GIFs

## Download

1. Download and start **[Clippy-Setup.exe](https://github.com/BobKabo/clip-manager/releases/latest)** from the newest version.
2. Windows may ask the first time (“Windows protected your PC”): **More info → Run anyway**.
3. Choose who to install it for, the folder and the shortcuts.

You need 64-bit Windows. FFmpeg and the recording are included. Updates are installed inside the program with the **Update to …** button.

## Language

New installations follow Windows: German on a German Windows, otherwise English. You can change it under **Settings → Program → Language / Sprache** (in German: **Einstellungen → Programm → Sprache / Language**). The notes for each version are only available in German.

## First steps

1. **Turn on recording:** click **Record with Clippy** on the first start, later under **Settings → Recording**.
2. **Choose your programs:** set what music, browser and Discord are in the recording window. Each gets its own audio track.
3. **Play and press F9.** The clip is in “Videos\Clippy” and shows up in the library by itself.
4. **Click the clip, cut it, export it.**

If another recording program like OBS is running, close it while playing: only one at a time can capture a game's picture.

## Credits

Program and idea: [KevOnFire](https://github.com/KevOnFire/clip-manager). Design of this version: [eyt](https://eyt.to).

Recording: parts of [OBS Studio](https://obsproject.com) and [ObsKit.NET](https://github.com/Segergren/ObsKit.NET), both GPL-2.0. More credits are in the program and in the [German README](README.md).
