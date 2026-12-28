# PvP launcher

Double-click **PvP Test.exe** after building the mod. Pin that executable from File Explorer if you want a taskbar shortcut. Leave it in this folder so it can find the project build.

## What it does

1. Locates Steam app 2868840 across Steam libraries (or reads **game-path.txt** next to the launcher: the absolute path of the folder containing **SlayTheSpire2.exe**).
2. Mirrors the game into **.runtime/game**. Each file is a hardlink of Steam's file, so it takes no extra space and follows Steam updates; files Steam replaced are relinked on the next launch. On a drive without hardlinks it copies instead. The launcher never writes into a mirrored file.
3. Stages the mod in **.runtime/game/mods/StsPvpTest**. The game loads mods only from the folder next to the running exe, so a Steam launch never sees the mod.
4. Starts the game with a private profile (**.runtime/userdata**).
   - With Steam running and logged in, the game starts **with Steam** (needed for online play). The mod detaches Steam Cloud before the game's cloud sync, so the private profile is never uploaded or synced.
   - Mod consent: the game asks to allow mods once. That first run is offline; the launcher then copies the consent into the Steam account's private profile folder and relaunches with Steam.
   - Without Steam, or with **--offline**, it starts offline.

## Installed layout

When a **mod** folder with **StsPvpTest.dll** sits next to the launcher (the release layout, `<Steam game>\StsPvp\`), the launcher uses those mod files and keeps its runtime in **runtime** next to itself. Otherwise it uses the repository layout above.

## Release and installer

`Build-Release.ps1` (project root) builds and verifies, then writes **release/StsPvp-v<version>.zip** (version from `Mod/StsPvpTest.json`):

- **Install Slay the Spire 2 PvP.exe**: the installer (`Installer.cs`). It finds the game with the shared `SteamGameLocator.cs`, copies **files** into `<game>\StsPvp\` (the launcher becomes **Slay the Spire 2 PvP.exe**), removes the downloaded-file mark, and creates Desktop and Start menu shortcuts. Update replaces the launcher and mod and keeps the runtime and profile. Uninstall deletes the folder (the runtime's hardlinks only lose their names; Steam's files stay) and the shortcuts.
- Scripted: `--install|--uninstall [--game <dir>] [--no-shortcuts] --quiet`; the result goes to `%TEMP%\StsPvp-installer.log` and the exit code.
- `app.manifest` keeps both exes at normal user rights. Without it, Windows elevates any exe whose name contains "Install".
- Both exes target .NET Framework 4.8 so `\\?\` long paths work (the game's shader cache exceeds 260 characters).
- Unsigned exes trigger SmartScreen on download and antivirus reputation scans (Avast: about a minute) on first run.

## Rebuilding

From the project root, after building the Release mod, run:

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\launcher\Build-Launcher.ps1
~~~

The launcher uses the Windows .NET Framework compiler. In the repository layout it reads the mod from **Mod/bin/Release/net9.0/StsPvpTest.dll** and **Mod/StsPvpTest.json**.

## Options and diagnostics

**--prepare-only** builds the runtime game folder without opening the game. **--offline** starts without Steam (the test scripts use it). **--headless** starts without a window, offline, with a separate profile and **game-headless.log**. Additional game arguments go after **--**.

**launcher.log** shows discovery, linking counts, the Steam decision and the exit code. **game.log** is the game's log; with Steam it should contain `Steam Cloud detached`. Older **game-<hash>** folders from the copy-based launcher can be deleted when the game is closed.
