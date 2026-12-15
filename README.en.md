# OurTaikoPlay

> [!NOTE]
> I saw someone on the TJADB Discord claim that this project is just a "mimic bootleg" of the official *Taiko no Tatsujin* series. By that logic, are there *any* *Taiko* simulators out there that aren't considered "bootleg" or "mimic" software? That single statement effectively disparages every *Taiko* simulator in existence—open-source projects like OpenTaiko, YataiDON, and TaikoUnity, as well as closed-source ones like TaikoNauts and TNDE, all fall under that same umbrella of criticism. If you’re so opposed to "bootleg", why not just go to an arcade? Why bother downloading and installing things on your phone or PC at all? After all, aren't there plenty of official, licensed machines at the arcade?

[![Release](https://img.shields.io/github/v/release/OurTaiko/OurTaikoPlay?label=release)](https://github.com/OurTaiko/OurTaikoPlay/releases/latest)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)

[简体中文](README.md) · **English** · [日本語](README.ja.md)

OurTaikoPlay is the Taiko game client of the [OurTaiko](https://net.ourtaiko.org) community, for Windows, macOS, Linux, Android and iPhone / iPad. It plays your own `.tja` charts and the charts the community uploads to the online library; signed in, your scores sync to the website and you can play online with others.

## Download

- On Windows and macOS, install with the [RhythmHub launcher](https://rhythmhub.sparkbarry.com/), which keeps the game up to date.
- Packages are on Releases: the [latest release](https://github.com/OurTaiko/OurTaikoPlay/releases/latest), or [nightly](https://github.com/OurTaiko/OurTaikoPlay/releases/tag/nightly), which has the newest changes and may be unstable.
- iPhone / iPad: install through TestFlight; the link is on the [download page](https://www.ourtaiko.org/play/#download).

| Platform | File | Install |
| --- | --- | --- |
| Windows (x64) | `OurTaikoPlay-<version>-Windows-x64.zip` | Extract to a writable folder (not `Program Files`) and run `OurTaikoPlay.exe` |
| macOS | `OurTaikoPlay-<version>-macOS-universal.zip` | Extract and open `OurTaikoPlay.app`; if macOS blocks it, see the [FAQ](#faq) |
| Linux (x64) | `OurTaikoPlay-<version>-Linux-x64.tar.gz` | Extract to a writable folder and run `OurTaikoPlay` |
| Android (ARM64) | `OurTaikoPlay-<version>-Android-arm64.apk` | Download and install it |

To upgrade, replace the game files with the new ones. On Windows, Linux and macOS your songs, scores and settings sit next to the game files, so back up `Songs/`, `Skins/` and your save files before replacing or deleting the game folder.

## Modes

| Mode | What it is |
| --- | --- |
| Taiko Mode | Play any song; a second player can join by hitting the drum on song select |
| Dan-i Dojo | Play up to three course songs in a row and clear the requirements to earn the rank |
| Practice Mode | Choose the starting measure, speed and branch, and practice |
| Ghost Battle | Play against other players' recorded plays on the same chart |
| Multiplayer | Up to five players on the same song; needs an account |
| Story | A story that unfolds as you play |

Scoring rules are in [Documentation/Scoring.md](Documentation/Scoring.md) (Chinese).

## Controls

| Context | Action | Default Keys |
| --- | --- | --- |
| Gameplay | Left / Right Don | `F` / `J` |
| Gameplay | Left / Right Ka | `D` / `K` |
| Menus / Selection | Move Left / Right | `D` / `K` or `←` / `→` |
| Menus / Selection | Confirm | `F` / `J` or `Enter` |
| Menus | Back | `Esc` |
| Gameplay | Pause / Resume | `Space` or `Esc` |
| Gameplay | Restart | `F1` |
| Windows | Toggle fullscreen | `Alt` + `Enter` |

Change the keys under Settings → Controls; 1P, 2P and the menus each have their own. Taiko controllers, the mouse and touch screen drums also work. For songs with both Oni and Ura Oni, press Right 10 times in a row on the Oni card to switch.

## Accounts and Multiplayer

You can play local and online songs as a guest. Signed in to an OurTaiko account, your scores on online songs sync to [net.ourtaiko.org](https://net.ourtaiko.org) and you can play Multiplayer. You sign in when you join by hitting the drum, confirming in this device's browser or by scanning a QR code with your phone.

In Multiplayer you can enter an open room, create a private room and give friends its five-digit number, or join with a room number. Everyone in the room picks a song from the online library, and a draw decides which one is played.

On [net.ourtaiko.org](https://net.ourtaiko.org) you can [upload charts](https://net.ourtaiko.org/upload), write them in the [web editor](https://net.ourtaiko.org/edit), and browse or create [Dan courses](https://net.ourtaiko.org/dans).

## Songs and Data

- **Online songs** are downloaded when you pick them and cached in `cache/`, so songs you have played still work when the server can't be reached.
- **Local songs**: put `.tja` charts and their audio in `Songs/` (created on first launch); `box.def` folders are supported.
- **Skin packs**: put one in a folder under `Skins/` and choose it in Settings; it takes effect on the next launch. See [Documentation/SkinPacks.md](Documentation/SkinPacks.md) (Chinese).

| Platform | Data folder |
| --- | --- |
| Windows / Linux | The folder of the game executable (the system's app data folder if that one is read-only) |
| macOS | Inside `OurTaikoPlay.app` (Right-click → Show Package Contents) |
| iPhone / iPad | Files app → On My iPhone / iPad → OurTaikoPlay |
| Android | The game's folder under `Android/data/` |

`settings.json` holds the system settings, `player.json` the player profile, and `scores.sqlite3` local scores and the cache index.

## FAQ

**My hits are always early or late.** After a play, the Judge Details page suggests an offset you can apply with one press. You can also set Offset A (Audio) and Offset B (Judgment) in Settings: A moves the chart relative to the music, B shifts the judgment timing.

**macOS says the app can't be opened.** Right-click `OurTaikoPlay.app` in Finder and choose Open, or choose Open Anyway in System Settings → Privacy & Security.

## Feedback

Use the templates on [Issues](https://github.com/OurTaiko/OurTaikoPlay/issues/new/choose). Search first in case it has been reported; write one problem per issue, and for a chart problem give the song and difficulty, ideally with the `.tja`.

## Acknowledgments

- [TeamMajdata / MajdataPlay](https://github.com/TeamMajdata/MajdataPlay): reference for the game design, and maintainers of the [ManagedBass fork](https://github.com/TeamMajdata/ManagedBass).
- [YataiDON](https://github.com/Yonokid/YataiDON), [OpenTaiko](https://github.com/0auBSQ/OpenTaiko): reference for visual performance and chart parsing; the 3D Don-chan is ported from YataiDON.

## License and Development

The code is licensed under the [GNU GPL v3](LICENSE); third-party libraries, fonts, art and audio keep their own licenses (see [NOTICE](NOTICE)). To run from source, build or contribute, see [CONTRIBUTING.md](CONTRIBUTING.md) (Chinese).
