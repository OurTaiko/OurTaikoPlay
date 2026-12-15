# OurTaikoPlay

> [!NOTE]
> I saw someone on the TJADB Discord claim that this project is just a "mimic bootleg" of the official *Taiko no Tatsujin* series. By that logic, are there *any* *Taiko* simulators out there that aren't considered "bootleg" or "mimic" software? That single statement effectively disparages every *Taiko* simulator in existence—open-source projects like OpenTaiko, YataiDON, and TaikoUnity, as well as closed-source ones like TaikoNauts and TNDE, all fall under that same umbrella of criticism. If you’re so opposed to "bootleg", why not just go to an arcade? Why bother downloading and installing things on your phone or PC at all? After all, aren't there plenty of official, licensed machines at the arcade?

**An open-source, cross-platform Taiko rhythm game: play your own charts and the community's.**

[![Release](https://img.shields.io/github/v/release/OurTaiko/OurTaikoPlay?label=release)](https://github.com/OurTaiko/OurTaikoPlay/releases/latest)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)

[简体中文](README.md) · **English** · [日本語](README.ja.md)

OurTaikoPlay is the game client of the [OurTaiko](https://net.ourtaiko.org) community. It recreates the look and feel of the Nijiiro arcade cabinets, reads the `.tja` charts on your computer, and has the OurTaiko online library built in: charts uploaded by the community are ready to play, your scores sync automatically, and you can open a room and play together with friends. It runs on Windows, macOS, Linux, Android and iPhone / iPad, in Simplified Chinese, English and Japanese.

## Download and Install

Every way to install, and the TestFlight link for iPhone / iPad, is on the [OurTaikoPlay download page](https://www.ourtaiko.org/play/#download).

**On Windows and macOS, the [RhythmHub launcher](https://rhythmhub.sparkbarry.com/) is recommended**: it keeps the game up to date (release and nightly channels) and only downloads the files that changed.

You can also download the packages directly from the [Releases page](https://github.com/OurTaiko/OurTaikoPlay/releases):

- **Release**: the [latest release](https://github.com/OurTaiko/OurTaikoPlay/releases/latest), recommended for most players.
- **Nightly**: the [nightly build](https://github.com/OurTaiko/OurTaikoPlay/releases/tag/nightly) has the newest changes; it updates often and may be unstable.

| Platform | File | How to install |
| --- | --- | --- |
| Windows (x64) | `OurTaikoPlay-<version>-Windows-x64.zip` | Extract to a writable folder (preferably not `Program Files`) and run `OurTaikoPlay.exe` |
| macOS (Intel and Apple silicon) | `OurTaikoPlay-<version>-macOS-universal.zip` | Extract `OurTaikoPlay.app` and open it; if macOS blocks the first launch, see the [FAQ](#faq) |
| Linux (x64) | `OurTaikoPlay-<version>-Linux-x64.tar.gz` | Extract to a writable folder and run `OurTaikoPlay` inside it |
| Android (ARM64) | `OurTaikoPlay-<version>-Android-arm64.apk` | Download and install it on the device; allow installing apps from your browser or file manager |
| iPhone / iPad | — | Install through TestFlight; the link is on the [download page](https://www.ourtaiko.org/play/#download) |

When installing by hand, upgrade by replacing the old game files with the new ones. Songs, scores and settings live in the [data folder](#where-is-the-data-folder); on Windows, Linux and macOS it sits next to the game files, so **back up `Songs/`, `Skins/` and your save files before replacing or deleting the game folder**.

## Getting Started

1. Launch the game and hit Don (or tap the screen) to join, then sign in to your OurTaiko account or play as a guest.
2. On the mode boards, Ka moves left and right and Don confirms; pick Taiko Mode to go to song select.
3. Pick a song and a difficulty, and play.

### Game Modes

| Mode | What it is |
| --- | --- |
| Taiko Mode | Play any song you like; a second player can hit the drum on song select to join for two-player play (with a shared Kusudama) |
| Dan-i Dojo | Play a course of songs (up to three) in a row and clear every requirement to earn the rank; Gaiden courses included |
| Practice Mode | Choose the starting measure, speed and branch, and practice as often as you like |
| Ghost Battle | Face other players' recorded plays on the same chart |
| Multiplayer | Up to five players on the same song in an online room; see [Multiplayer](#multiplayer) |
| Story | Watch a story that unfolds as you play |
| Settings | Language, audio, offsets, controls, skin packs, accounts and more |

### Features

- **The full arcade loop**: Entry → song select → gameplay → results, with standard notes, drumrolls, balloons, Kusudama, BPM / scroll changes, and Normal / Professional / Master branches.
- **Nijiiro presentation**: song boards, difficulty cards, nameplates, soul gauge, dancers, crowns, seven-tier ScoreRank icons and result animations.
- **3D Don-chan**: moves and changes expression with the rhythm and your play; change outfits (a full set, or head plus body) and pick a buddy in Settings.
- **Low-latency audio**: native audio on BASS, with WASAPI and ASIO output on Windows.
- **Many ways to play**: keyboard, taiko controllers, mouse, and on-screen touch drums on phones and tablets.
- **Scoring**: Shin-uchi scoring with a top score line; online scores are recalculated by the server with the same rules. The full rules are in [Documentation/Scoring.md](Documentation/Scoring.md) (Chinese).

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
| Android | Same as `Esc` | System Back button or gesture |

- Change the keys under Settings → Controls; 1P, 2P and the menus each have their own.
- Supports touch screen drums and mouse clicks.
- Big notes register fully on a single-side strike.
- For charts with both Oni and Ura Oni, press Right 10 times in a row on the Oni card to switch.

## Accounts and Online Features

Signed in to an OurTaiko account, your scores on the online library sync to [net.ourtaiko.org](https://net.ourtaiko.org) and you can play Multiplayer. Without an account you can still play local and online songs as a guest.

### Signing In

Hitting the drum to join (on Entry's credit screen, or as 2P on song select) opens the login panel.

- On its left is a ring of pedestals: this device's accounts ordered by when they were last used, the most recent one facing you, each with its Don as it looked at its last sign-in here. One step to the left is signing in to another account, one more is playing as a guest; to the right the accounts get older, and the ring closes back on the guest. Ka turns the ring and Don confirms.
- A Don on the other-account pedestal moves to the right half, where you sign in with this device's browser or by scanning a QR code with a phone; a Ka past either of those returns to the ring.
- In the browser or on the phone, check the code shown in the game, the device and the account before approving, then return to the game. On iPhone, iPad and Android the page opens over the game and closes by itself once you approve; on Windows the browser then asks whether to open OurTaikoPlay, which brings the game back.
- A newly signed-in account first asks whether to keep it on this device: a saved one can be picked directly next time, the other is used for this sitting only.
- Once you join as an account, its Don leaps from the pedestal to your side of the screen. 1P and 2P each choose, and one account cannot sit at both.
- The account settings sign a seat out, which also takes its account off this device.

### Multiplayer

Choose Multiplayer on Entry; it needs an OurTaiko account.

- **Open Room**: join a public room that is waiting for players, or open one anyone can join.
- **Private Room**: create a room and give your friends its 5-digit room number.
- **Enter Number**: join a friend's room with its number.

Everyone in the room picks a song (or Surprise Me), and a draw decides which one the room plays; only songs from the online library can be picked in a room.

### Custom Charts and the Community

[net.ourtaiko.org](https://net.ourtaiko.org) is OurTaiko's chart community:

- Browse community charts, player pages and scores.
- [Upload](https://net.ourtaiko.org/upload) your own charts; once published they appear in the game's online library.
- Make charts with the web [chart editor](https://net.ourtaiko.org/edit).
- Browse and create [Dan courses](https://net.ourtaiko.org/dans).

## Songs and Data

- **Online library**: online songs on song select are downloaded when you play them; songs and audio you have played are cached in `cache/`, so they still play when the server can't be reached.
- **Local songs**: put `.tja` charts and their audio in `Songs/` inside the data folder (created on first launch); `box.def` folders are supported.
- **Skin packs**: a folder of pictures and sounds in `Skins/` replaces the game's own; choose it in Settings, and it takes effect the next time the game starts. See [Documentation/SkinPacks.md](Documentation/SkinPacks.md) (Chinese) for how to make one.

### Where Is the Data Folder

| Platform | Location |
| --- | --- |
| Windows / Linux | The folder of the game executable (the system's app data folder if that one is read-only) |
| macOS | Inside `OurTaikoPlay.app` (Right-click → Show Package Contents) |
| iPhone / iPad | Files app → On My iPhone / iPad → OurTaikoPlay |
| Android | The app's own data folder (the game's folder under `Android/data/`) |

Main files: `settings.json` (system settings, including this device's default gameplay options), `player.json` (player profile), `scores.sqlite3` (local scores and cache index).

## FAQ

**My hits are always early or late.**
After a play, the Judge Details page shows your average offset and suggests a correction you can apply with one press. You can also set Offset A (Audio) and Offset B (Judgment) in Settings: A moves the chart relative to the music, B shifts the judgment timing.

**macOS says the app can't be opened or the developer can't be verified.**
Right-click `OurTaikoPlay.app` in Finder and choose Open, or choose Open Anyway in System Settings → Privacy & Security.

**Can I play when the server can't be reached?**
Yes. Local songs always play, and online songs you have played before are cached and keep playing.

**How do I switch to Ura Oni?**
Press Right 10 times in a row on the Oni difficulty card.

## Feedback and Support

- Found a problem: open an issue with the Bug report form on [Issues](https://github.com/OurTaiko/OurTaikoPlay/issues/new/choose). **One problem per issue**; for a chart, name the song and difficulty and attach the `.tja` if you can.
- Want a feature: pick the feature request form on the same [Issues](https://github.com/OurTaiko/OurTaikoPlay/issues/new/choose) page.
- Search existing issues first; if someone already reported the same problem, add your details there.

## Acknowledgments

- **[Sigaer](https://github.com/Sigaer)** — Providing the [DDFont.ttf](https://github.com/OurTaiko/OurTaikoPlay/blob/aee145dac58debe0d016e58ecdb745723ed75ae2/Assets/OurTaiko/Art/DDFont.ttf) font.
- **[TeamMajdata / MajdataPlay](https://github.com/TeamMajdata/MajdataPlay)** — Audio architecture inspiration and the [ManagedBass fork](https://github.com/TeamMajdata/ManagedBass).
- **[YataiDON](https://github.com/Yonokid/YataiDON)** & **[OpenTaiko](https://github.com/0auBSQ/OpenTaiko)** — Gameplay and chart parsing references; the 3D Don-chan is ported from YataiDON.
- Authors and contributors of BASS, [unity-sqlite-net](https://github.com/gilzoide/unity-sqlite-net), [Material Symbols](Documentation/ThirdParty/MaterialSymbols/README.md), and community art/audio assets (see [NOTICE](NOTICE) and [ImportedAssets.json](Documentation/ImportedAssets.json)).

## License

Project code is licensed under the [GNU GPL v3](LICENSE). Third-party libraries, fonts, artwork, and audio assets retain their respective licenses and attribution (see [NOTICE](NOTICE)).

## Contributing

To run from source, build the game or contribute code, see [CONTRIBUTING.md](CONTRIBUTING.md) (Chinese).
