# Open Launcher

[![Release](https://img.shields.io/github/v/release/voqamu/OpenLauncher?label=release&color=ff8a3d)](https://github.com/voqamu/OpenLauncher/releases/latest)
[![GPL 3.0 license](https://img.shields.io/badge/license-GPL--3.0-blue)](LICENSE)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078d4)

[Русский](README.md) | **English**

An unofficial open-source launcher for Arizona RP and Rodina RP: server list with player counts and ping, game download and repair, MoonLoader with libraries, and a portable mode. A single file, no installation and no administrator rights. The interface is in Russian only.

![Animated Open Launcher window: finding and choosing a server, script sets, builds, the light theme, a night sky in the header and the Rodina servers](docs/launcher.webp)

> [!IMPORTANT]
> This launcher is not affiliated with the Arizona Games team. Download it only from the [releases page](https://github.com/voqamu/OpenLauncher/releases/latest). The file has no digital signature, so Windows may show a warning: [what to do about it](#if-windows-warns-about-an-unknown-publisher).

## Features

- **Download the game from scratch** into the launcher folder and keep it updated. You can see which files will change before an update and limit the download speed. A game installed by the official launcher is still updated by that launcher.
- **[Portable mode](#portable-mode):** the launcher, the game and its settings live in one folder.
- **MoonLoader and mods:** installs MoonLoader with popular libraries, turns scripts on and off one by one or in sets, and shows which libraries they are missing. If the game breaks after a change, it puts the scripts back as they were.
- **Repair («Починить игру»):** finds damaged and missing files and downloads only those.
- **Reset («Сбросить игру»):** moves MoonLoader, scripts and mods to a backup folder and gives you a clean game.
- **Crash help:** if the game crashes, the launcher reads the logs, names the likely culprit and offers to start the game once without scripts.
- **PC check:** if the game does not start, it tells you whether there is enough space, the needed Windows components are installed and the antivirus has not removed files.
- **[Builds](docs/builds.md) (BETA, documented in Russian):** several sets of mods, scripts and textures for one game, switching between them and a file with mods for a friend. Still being tested, errors are possible.
- **Report a problem:** prepares a report without nicknames or paths and opens a GitHub page. You send it yourself.
- **Russian and English.**
- **Launcher updates:** it notices a new version by itself, but installs it only when you press the button and only if it carries the author's signature.

There are five colour palettes to choose from, dark and light, and the header shows the sky: by the clock, dawn, day, sunset or night. There are also x2 and x4 marks in the server list, the time until PayDay on Arizona, favourite servers, several saved nicknames, desktop shortcuts to a chosen server and game launch settings.

## Download

You need Windows 10 (version 1903 or newer) or Windows 11.

1. Open the [latest release](https://github.com/voqamu/OpenLauncher/releases/latest).
2. Under **Assets**, click `OpenLauncher.exe`. You do not need the "Source code" archives to play.
3. Create a separate folder for the launcher, for example `C:\Games\OpenLauncher`, and move the file there. Do not run it from Downloads or put it in `Program Files`: it keeps its settings next to itself.
4. Run `OpenLauncher.exe`.

### If Windows warns about an unknown publisher

The file has no paid digital signature, so Windows may show "Windows protected your PC". If you downloaded the file from this page, click "More info", then "Run anyway". Your browser may also ask you to confirm the download.

To check that the file has not been tampered with, compare its checksum with the one in the release description. Open PowerShell in the launcher folder and run:

```powershell
Get-FileHash .\OpenLauncher.exe
```

If you would rather not run a prebuilt file, build it yourself with `open-launcher\build.cmd`: Windows already has everything it needs.

### Updating

The launcher notices new releases by itself and offers to update. You can also do it by hand: close the launcher and replace `OpenLauncher.exe` with the new file. Your settings are stored separately and will be kept.

## Portable mode

Use it to keep the game together with the launcher: move both to another drive or computer as one folder, or play a separate copy without touching your main one.

**How to turn it on.** There is no switch: the mode works when the game is inside the launcher folder. There are two ways:

- click «Скачать игру в папку лаунчера» (download the game to the launcher folder) in the «Файлы игры» (game files) section;
- or close the game and copy its `arizona` folder into a `game` folder next to `OpenLauncher.exe`, so that you get `game\arizona\gta_sa.exe`.

Start the game from the launcher, not from `gta_sa.exe`.

**What moves with the folder:** the game itself, scripts and mods, launcher settings, and the settings, chat logs and screenshots that the game writes to the `profile` folder instead of Documents.

**What does not move:** whatever the game keeps in the Windows registry, including chat settings and auto-login. On another computer you will have to set these up again and recreate your server shortcuts.

**Do not give this folder to others:** `profile` contains your chat history and screenshots, and possibly login data.

If Documents has been moved on your computer, for example to OneDrive, the `profile` folder does not work, and the launcher warns you before starting the game.

## Inspiration

Open Launcher was inspired by the [mini launcher by Air](https://t.me/by_air/63) (in Russian). It starts the game without checking and re-downloading files, so a modified build stays as it is. Thanks to the author for the idea.

Air made a small program that only starts the game, while Open Launcher also downloads, repairs and updates the game and helps with mods.

| | Air 8.0 | Open Launcher 1.6.0 |
|---|---|---|
| Starts the game without a forced file check and re-download | yes | yes |
| Arizona and Rodina | yes | yes |
| Shortcut to a chosen server, CDN choice | yes | yes |
| Your own libraries from `preloading_plugins` | `.dll` and `.asi` | `.dll` only |
| Tells you when a game update is out | yes | yes |
| Downloads, updates and repairs the game | no, the official launcher does that | yes, updates only the game in its own folder |
| Mod conflicts and crashes | you sort them out yourself | names the likely cause of a crash and puts the scripts back as they were before your changes |
| File signed with a certificate | yes | no, Windows may show a warning. The launcher checks its own updates against the author's key |
| Source code | we found no link to it | [open](open-launcher/src), GPL 3.0 |

If you only need to start a ready build quickly, the launcher by Air is enough. The information about it was taken in December 2026 from the version 8.0 instructions and the author's posts about versions [6.0](https://t.me/by_air/20), [7.0](https://t.me/by_air/50) and [8.0](https://t.me/by_air/63). If something is out of date, [let us know](https://github.com/voqamu/OpenLauncher/issues).

## More

A detailed description of the settings and of everything the program does on your computer is available in Russian: [open-launcher/README.md](open-launcher/README.md).

## License

Copyright (C) 2026 Open Launcher contributors

[GNU GPL version 3](LICENSE) only (`GPL-3.0-only`). You may use, modify and share the launcher, but if you share your version, you must publish its source code under the same terms. No warranty.
