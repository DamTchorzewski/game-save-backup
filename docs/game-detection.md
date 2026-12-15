# Game detection

How SaveVault finds your games and their saves. The decisions behind it are in
[ADR 0003](adr/0003-ludusavi-manifest-at-runtime.md) (the manifest) and
[ADR 0005](adr/0005-read-launcher-files-and-map-wine-prefixes.md) (launchers and prefixes).

```bash
savevault-cli games                  # every game with saves, installed or not
savevault-cli games --paths hollow   # the save files and folders of games whose title contains "hollow"
savevault-cli games --refresh        # download the manifest now
savevault-cli games --installed-only
```

## Steps of a scan

1. **Manifest.** The [Ludusavi manifest](https://github.com/mtkennerly/ludusavi-manifest) (save locations of over
   50,000 games, compiled from [PCGamingWiki](https://www.pcgamingwiki.com)) is downloaded on first use and then checked
   at most once a day with its `ETag`. It is cached in the cache folder ([architecture.md](architecture.md#data-locations))
   and replaced only by a download that parses; offline, the cached copy is used.
2. **Launchers.** Each detector reads the launcher's own files (table below). A launcher that is not installed finds
   nothing; one whose files are damaged is reported and the others still run.
3. **Matching.** Each installed game is matched to a manifest entry: by Steam or GOG id (including the manifest's
   `steamExtra` / `gogExtra`), by Lutris slug, by install folder name, then by title compared without case, spaces,
   punctuation or ™.
4. **Paths.** The entry's path rules whose `when` fits the game are filled in (placeholders below) and expanded on
   disk. A rule that needs a value this machine does not have (`<base>` of a game that is not installed,
   `<winAppData>` on Linux outside a prefix) is skipped.
5. **Games that are gone.** Every other manifest entry is checked too, so saves of uninstalled games are found
   (`--installed-only` leaves them out).

## Launchers

| Launcher             | OS            | Read from                                                                                                                          |
| -------------------- | ------------- | ---------------------------------------------------------------------------------------------------------------------------------- |
| Steam                | Windows/Linux | `steamapps/libraryfolders.vdf` (every library), `steamapps/appmanifest_<id>.acf`; Proton prefix `steamapps/compatdata/<id>/pfx`    |
| Epic Games Launcher  | Windows       | `%PROGRAMDATA%/Epic/EpicGamesLauncher/Data/Manifests/*.item`                                                                       |
| GOG Galaxy / offline | Windows       | registry `HKLM\SOFTWARE\WOW6432Node\GOG.com\Games\<id>` (`gameName`, `path`)                                                       |
| Heroic               | Windows/Linux | `legendaryConfig/legendary/installed.json` (Epic), `gog_store/installed.json` (GOG), `GamesConfig/<app>.json` (Wine/Proton prefix) |
| Legendary            | Windows/Linux | `~/.config/legendary/installed.json`                                                                                               |
| Lutris               | Linux         | `pga.db` table `games` (installed rows), `games/<configpath>.yml` (`game.prefix`)                                                  |
| Ubisoft Connect      | Windows       | registry `HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs\<id>` (`InstallDir`); the launcher folder is the root                |
| EA app               | Windows       | `__Installer/installerdata.xml` in each folder of `Program Files/EA Games` and the download folder set in the app                  |
| Xbox / Game Pass     | Windows       | `.GamingRoot` on each fixed drive (library folders), `<library>/<game>/Content/MicrosoftGame.config` (name, package)               |
| Custom               | both          | `custom-games.yaml` in the data folder (below)                                                                                     |

Steam is looked for in the registry (`SteamPath`) and `C:\Program Files (x86)\Steam` on Windows, and in
`~/.steam/steam`, `~/.local/share/Steam` and the Flatpak folder on Linux; Heroic and Lutris also in their Flatpak
folders. A folder reached through two links is read once. Proton, the Steam Linux Runtime and the Steamworks
redistributables are tools, not games, and are left out.

Many Xbox / Game Pass games keep their saves in the Xbox app's containers
(`%LOCALAPPDATA%/Packages/<package>/SystemAppData/wgs`). SaveVault adds that folder for every Xbox app game it finds,
backs the containers up as they are and reads their index, so files show under the game's own names
([xbox-saves.md](xbox-saves.md)). Saves kept in the Windows registry (the manifest's `registry` section) are found on
Windows and in Wine and Proton prefixes and backed up with the files ([registry-saves.md](registry-saves.md)).

## Placeholders

| Placeholder                                                                                                                  | Value                                                                                     |
| ---------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------- |
| `<base>`                                                                                                                     | the game's install folder                                                                 |
| `<root>`                                                                                                                     | the library it is installed in; for Steam the Steam folder itself (it holds `userdata`)   |
| `<game>`                                                                                                                     | the install folder's name (for a game that is not installed: the manifest's `installDir`) |
| `<storeGameId>`                                                                                                              | the store's id of the installed game (Steam app id, GOG id, Epic app name)                |
| `<storeUserId>`                                                                                                              | `*`: every user of the store on this machine                                              |
| `<home>`, `<osUserName>`                                                                                                     | the user's home folder and name                                                           |
| `<winAppData>`, `<winLocalAppData>`, `<winDocuments>`, `<winLocalAppDataLow>`, `<winPublic>`, `<winProgramData>`, `<winDir>` | the Windows folders                                                                       |
| `<xdgData>`, `<xdgConfig>`                                                                                                   | `$XDG_DATA_HOME` (`~/.local/share`), `$XDG_CONFIG_HOME` (`~/.config`) on Linux            |

## Wine and Proton

A Windows game on Linux keeps its saves inside its prefix. When a game runs in one (Steam with Proton, Heroic, Lutris
with Wine), its Windows rules are resolved a second time **inside the prefix**: `<home>` becomes
`<prefix>/drive_c/users/steamuser` (Proton) or `<prefix>/drive_c/users/<your user>` (Wine), `<winAppData>` its
`AppData/Roaming`, `<winDocuments>` its `Documents`, and `C:/...` becomes `<prefix>/drive_c/...`. Linux rules of the
same game are still resolved natively, so a game with a native and a Proton version is found either way.

## Glob syntax

After the placeholders are filled in, a path is a glob: `*` and `?` within one folder name, `[abc]`, `[a-z]` and
`[!abc]` classes, and `**` for any number of folders. Names match **without case on every OS**, because saves written
by Windows games in a prefix do not keep one spelling; results use the names as they are on disk. Values put in by a
placeholder are literal: a game folder called `Odd [Remaster]` is not read as a class. A matched folder is backed up
with everything in it, so a file inside a matched folder is not listed again.

## Custom games

`custom-games.yaml` in the data folder uses the manifest's own format, so a rule that works can be proposed upstream
unchanged. An entry with the title of a manifest game replaces that entry.

```yaml
My Homebrew RPG:
  files:
    <home>/Games/homebrew/saves:
      tags: [save]
    <xdgConfig>/homebrew/settings.ini:
      tags: [config]
      when:
        - os: linux
Hollow Depths: # replaces the manifest's rules for this game
  files:
    <base>/profiles/*.sav:
      tags: [save]
```

## Speed

Measured on the machine of [benchmarks.md](benchmarks.md#game-detection): a full scan of the 52,542-game manifest takes
about 2 s, of which parsing the 17 MB manifest is 1.7 s; expanding its 23,000 path patterns takes 0.2 s because every
folder is listed once per scan and the listing is reused.
