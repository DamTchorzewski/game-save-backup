# Read the launchers' own files and resolve Windows rules inside Wine prefixes

Status: accepted
Date: 2026-12-14

## Context

SaveVault must know which games are installed, where, and from which store, because the manifest's rules depend on it
(`<base>`, `<storeGameId>`, `when.store`). On Linux and the Steam Deck most games are Windows games running in Proton
or Wine, and their saves live inside a prefix, not in the user's home. The core is tested on Linux without real games
(ADR 0001), so detection has to work from files that can be reproduced as fixtures.

## Decision

- Each launcher has a detector that **reads the launcher's own files** (Steam's VDF/ACF, Epic's `.item` JSON, Heroic's
  and Legendary's JSON, Lutris' SQLite database and YAML) and, for GOG on Windows, the registry through a small port.
  No launcher is started, no launcher API or network call is used.
- Where each launcher keeps its files is one value (`LauncherLocations`); tests point it at copies of hand-written
  fixtures, so every detector runs on Linux and Windows CI.
- A game in a prefix carries the prefix (`InstalledGame.WinePrefix`). Its Windows rules are resolved a second time with
  the Windows folders **inside the prefix** (`SystemFolders.ForWinePrefix`): Proton's user is `steamuser`, Wine's the
  OS user, `C:/` is `drive_c`. Linux rules of the same game are resolved natively as well.
- Paths are handled as text with `/` on every OS, so one resolver serves Windows, Linux and prefixes, and its tests
  need no file system.
- Matching ignores case on every OS; results use the on-disk spelling.

## Consequences

- A launcher update that changes its file format breaks only that detector; the scan reports it and goes on.
- Prefix saves are found without the user configuring anything, which is what makes the Steam Deck work.
- `<storeUserId>` becomes `*` (every account on the machine), which can back up the saves of another local Steam
  account too; that is the safe direction for a backup tool.

## Alternatives considered

- **Launcher APIs or command-line tools** (`steamcmd`, `legendary list`, Galaxy's database through its service): need
  the launcher running or installed, are slower, and cannot be tested from fixtures.
- **Ask the user for every game's folder**: the manual work SaveVault exists to remove.
- **Resolve Windows rules only on Windows**: would miss every Proton save, the main case on the Steam Deck.
