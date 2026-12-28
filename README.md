# Mega Man: Rush Marine on PC

**Mega Man: Rush Marine** is a 2009 phone game by Capcom: an underwater shooter in which Mega Man rides Rush as a
submarine. This project plays it on a PC by running the game's own code: it stands in for the phone (its processor,
its screen, its keys, its sound) and the game runs inside, unchanged. It adds what a phone lacked: pads, a wide
screen, speeds, and a few options in the game's own menu.

You need your own copy of the game: **none of its files are here, nor in the download**. This is a fan project, not
affiliated with or endorsed by Capcom.

## What you must supply

Your own backup of the game's **BREW** build (BREW was Qualcomm's system for phone applications), **version 1.0.7**,
made for the LG AX8600's 176 x 220 screen. Two files of it are used, in one folder:

| file | what it is | size | SHA-256 |
|---|---|---|---|
| `mmassault.mod` | the program | 506,032 bytes | `682fdc7608fdc9846a95119e9ede4ce3d33227384b6e59908deb713d17496302` |
| `mmassaultqcif.bar` | its pictures, songs, sounds and text | 215,704 bytes | `d91026640c939dac6fa3d02e40dd56845729c01c8f14f0c569e6322f0c5df844` |

Any other build (1.1.11, or a Java one) is refused, with a message. Your folder is only read, never changed. Please
do not ask here where to find the game.

## Install

For Windows 10 or 11, 64-bit. Nothing else has to be installed first.

1. On this repository's page, open [**Releases**](../../releases/latest) and download
   `mme-classic-brew-windows-<date>.zip`.
2. Unzip it into a folder where it can stay: the Start menu shortcut will point there.
3. Double-click **`install.cmd`** in that folder. Nothing is signed, so Windows may warn you first: *More info*, then
   *Run anyway*.
4. A window asks for **the folder of your copy of the game**: pick the one that holds `mmassault.mod` and
   `mmassaultqcif.bar`.
5. The installer then works by itself:
   - it downloads a free sound bank (32 MB, once), [GeneralUser GS](https://github.com/mrbumpy409/GeneralUser-GS) 2.0.3
     by S. Christian Collins, under its own licence, saved beside it. The songs name instruments whose sounds were in the
     phone, not in the game; this bank plays them. Without internet the game is installed all the same, without music:
     run `install.cmd` again later to add it;
   - it checks your two files and copies them to the app's own folder;
   - it adds **Mega Man Rush Marine** to the Start menu, and says it is finished.
6. Start **Mega Man Rush Marine** from the Start menu.

If something fails, the window says what, and names its log. To update, unzip the newer download and run its
`install.cmd`: your progress is kept. From a command line, `install.cmd -Game "D:\Games\RushMarine"` skips the question.

## Controls

| pad (PlayStation / Xbox) | keyboard | in the game | in the menus |
|---|---|---|---|
| d-pad, left stick | arrows | move; the stick's tilt sets the speed | move |
| Square / X | Z | fire the buster | choose |
| Triangle / Y | S | fire the special weapon selected (the buster if none) | |
| Cross / A | X | auto-fire on, off | choose |
| Circle / B | C | | go back |
| right stick | | open the weapon wheel; let go to take the weapon pointed at | |
| right stick pressed (R3) | | back to the buster | |
| Start | Enter | pause | choose |
| Select / Back | Shift | pause | go back |
| | Esc | close the app | close the app |

On a keyboard, change weapon in the pause menu: WEAPON SELECT.

## The options

In the game's own OPTIONS, from the title or the pause menu; left and right change a row.

| row | values | at the start |
|---|---|---|
| SOUND | ON, OFF (music and effects) | ON |
| ORIENTATION | STANDARD (the phone upright), ROTATED (the phone on its side), FULL SCREEN (upright, but as wide as your screen, up to 16:9) | FULL SCREEN |
| SPEED | 1.0 (the phone's), 1.5, 2.0, 2.5, 3.0; the music keeps its tempo | 1.5 |
| DAMAGE | 1, 2, 3, INSTANT DEATH: what a hit takes from Mega Man, multiplied | 1 |
| DEATH ON COLLISION | OFF, ON: touching solid terrain kills at once | OFF |

SOUND, ORIENTATION's first two values and the title's Clear Data (which erases the progress) are the game's; the rest is added.
**The app opens full screen.** For a window, of the phone's shape (FULL SCREEN then looks like STANDARD), add
`-- --windowed` after the program's name in the shortcut's *Target* (right-click it, *Properties*), or from source run
`scripts/run.sh -- --windowed`.

## Saves, files and removal

The game saves its progress itself, after a level and when it closes: leave by its EXIT, Esc or the window's cross. The options above
are not saved: each start has the values of the last column.

| what | Windows | macOS (built from source) |
|---|---|---|
| your save | `%APPDATA%\mme-classic-brew\saves\rushmarine\progress.bin` | the same under `~/Library/Application Support/mme-classic-brew/` |
| the copy of your two files, and the sound bank | `%APPDATA%\mme-classic-brew\packs\rushmarine\` | the same |
| the installer's logs | `%APPDATA%\mme-classic-brew\logs\` | |
| the downloaded sound bank | `%LOCALAPPDATA%\mme-classic-brew\downloads\` | `.deps/soundbank/` in the clone |

To remove everything, delete the unzipped folder, those two `mme-classic-brew` folders and the Start menu shortcut.

## Known limits

- Only build 1.0.7 plays.
- The music is the game's notes on other instruments than the phone's. The game's seven sound effects are in its
  files, but this build never plays them: when each is heard was chosen here, by ear.
- The phone is rebuilt as far as this game is known to use it. Should it ask for something else, the app stops and
  shows a message.
- The weapon wheel needs a pad, and the keys and buttons cannot be changed.
- The download is for Windows. On a Mac, build from source (below).

## Build from source

### Requirements

- **.NET SDK 10.0** (10.0.100 or a later 10.0; `global.json`): <https://dotnet.microsoft.com/download>
- **Godot 4.7.2, the .NET edition**: <https://godotengine.org/download>. To make the Windows app, also its export
  templates, of the same version (in Godot: *Editor > Manage Export Templates*).
- git, bash, curl, and an internet connection for the first build (NuGet packages) and the sound bank.

**macOS** is where this is built and run, the Windows app included. The scripts also know **Linux**'s and Windows' **Git Bash**'s
folders, but have not been tried there. Godot is looked for in `/Applications/Godot_mono.app`, in
`~/Applications/Godot_mono.app`, then as `godot` on the PATH; anywhere else, name its program first:
`export GODOT=/path/to/godot`.

### Running alone

From nothing to the game running, in a terminal:

```sh
git clone <this repository's address> rush-marine
cd rush-marine
scripts/fetch-soundbank.sh
scripts/extract.sh "<the folder of your copy of the game>" --soundbank "$(scripts/fetch-soundbank.sh --where)"
scripts/run.sh
```

The second script fetches the sound bank (32 MB), the third checks and copies your two files, the last builds the app
(a minute or two the first time) and starts it. Afterwards `scripts/run.sh` alone is enough; `scripts/run.sh -- --mute`
plays without sound. To build without starting anything: `dotnet build MmeClassicBrew.sln`.

### The Windows download

```sh
scripts/export.sh windows
```

makes the app in `build/windows/mme-classic-brew/`: `mme-classic-brew.exe`, `install.cmd`, `install.ps1`, the
installer's `extract\`, and Godot's and .NET's licences (`NOTICES.txt`, `licences\`). Copy that whole folder to a Windows PC and go on from step 3 of *Install*. To make the zip
itself, commit your changes, then `scripts/release.sh --public --dry-run` (it also needs `zip`, and GitHub's `gh` signed in): it
lands in `build/release/` and nothing is published; without `--dry-run` it becomes a release of your repository.

## What is in this repository

| folder | holds |
|---|---|
| `src/` | the phone's system, BREW (`src/Shared/Hardware/`), the game's run, pad and added options (`src/RushMarine/`), its picture (`src/Shell/`) |
| `standalone/` | the app, a Godot project: its window, its input (`src/Host/`) and its loop |
| `tools/extract/` | the program that checks and copies your files, and its command (`Run/`) |
| `scripts/`, `install.cmd`, `install.ps1` | the commands above, and the Windows installer |
| `vendor/` | the few shared files taken from megaman-engine, the larger private project this one comes from, among them the ARM processor |

Comments in the code sometimes cite `docs/...` or megaman-engine's files: working notes that are not published. Nothing
here needs them.


## Copyright

Mega Man and Mega Man: Rush Marine are Capcom's. None of the game's files are in this repository or its downloads; a few
small routines of its program are rewritten here in C#, for speed. The app is made with [Godot](https://godotengine.org/license/) and
[.NET](https://dotnet.microsoft.com/), whose licences are in the download; the sound bank is S. Christian Collins's, fetched from his own repository.
