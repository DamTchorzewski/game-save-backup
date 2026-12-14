# Status

What works, what waits and what is missing, milestone by milestone ([plan.md](plan.md)). As of 2026-12-14.

| #   | Milestone                                               | State       |
| --- | ------------------------------------------------------- | ----------- |
| M0  | bootstrap: solution, tooling, CI, community files, ADRs | done        |
| M1  | chunk store                                             | done        |
| M2  | game detection                                          | done        |
| M3  | desktop UI                                              | not started |
| M4  | Corruption Guard, watcher, schedules, tray              | not started |
| M5  | encryption and cloud sync                               | not started |
| M6  | profiles, more launchers                                | not started |
| M7  | installers, README, `v1.0.0`                            | not started |

## Works

- The solution builds on .NET 10 with warnings as errors; the dependency rule is tested.
- The chunk store (`SaveVault.Storage`, format 1, [storage-format.md](storage-format.md)): FastCDC + BLAKE3 + Zstandard,
  packs, index, snapshots, journaled restore with rollback, forget, prune with repacking, check, index repair. Property,
  crash-point and corruption tests; 100 versions of a 2 MiB save take 3.4 MiB ([benchmarks.md](benchmarks.md)).
- Game detection ([game-detection.md](game-detection.md)): the Ludusavi manifest downloaded and cached (ETag, once a
  day, offline fallback); Steam (all libraries, Proton prefixes), Epic, GOG (registry), Heroic (Epic and GOG, prefixes),
  Legendary, Lutris (Wine prefixes) and custom games in `custom-games.yaml`; saves of uninstalled games; a full scan of
  the 52,542-game manifest in about 2 s. Fixture tests per launcher run on Linux and, for the adapters, on Windows.
- `savevault-cli`: `vault init|stats|repair`, `games`, `backup`, `snapshots`, `show`, `diff`, `restore` (with a safety
  snapshot), `forget`, `prune`, `check [--read-data]`.

## Not yet

- Saves kept in the Windows registry (the manifest's `registry` rules) are found by the manifest but not backed up.
- Xbox / Game Pass, Ubisoft Connect and the EA app detectors (M6).
- Backing up a detected game in one step (`backup --game`) comes with the desktop app (M3), which uses the same scan.

## Waits for the owner

- GitHub settings from [repository.md](repository.md).
- Testing on a real Steam Deck before `v1.0.0`.
- Switching the repository to public at the launch.
