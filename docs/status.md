# Status

What works, what waits and what is missing, milestone by milestone ([plan.md](plan.md)). As of 2026-12-15.

| #   | Milestone                                               | State                         |
| --- | ------------------------------------------------------- | ----------------------------- |
| M0  | bootstrap: solution, tooling, CI, community files, ADRs | done                          |
| M1  | chunk store                                             | done                          |
| M2  | game detection                                          | done                          |
| M3  | desktop UI                                              | done                          |
| M4  | Corruption Guard, watcher, schedules, tray              | done                          |
| M5  | encryption and cloud sync                               | done                          |
| M6  | profiles, more launchers                                | done                          |
| M7  | installers, README, `v1.0.0`                            | prepared; waits for the owner |

## Works

- The solution builds on .NET 10 with warnings as errors; the dependency rule is tested.
- The chunk store (`SaveVault.Storage`, format 1, [storage-format.md](storage-format.md)): FastCDC + BLAKE3 + Zstandard,
  packs, index, snapshots, journaled restore with rollback, forget, prune with repacking, check, index repair. Property,
  crash-point and corruption tests; 100 versions of a 2 MiB save take 3.4 MiB ([benchmarks.md](benchmarks.md)).
- Game detection ([game-detection.md](game-detection.md)): the Ludusavi manifest downloaded and cached (ETag, once a
  day, offline fallback); Steam (all libraries, Proton prefixes), Epic, GOG (registry), Heroic (Epic and GOG, prefixes),
  Legendary, Lutris (Wine prefixes), Ubisoft Connect, the EA app, Xbox / Game Pass and custom games in `custom-games.yaml`; saves of uninstalled games; a full scan of
  the 52,542-game manifest in about 2 s. Fixture tests per launcher run on Linux and, for the adapters, on Windows.
- The desktop app (`SaveVault`, [DESIGN.md](../DESIGN.md), [ADR 0006](adr/0006-desktop-ui-stack-and-design-tokens.md)):
  first run (what was found, where the vault goes), the library with search and filters, a game page with a hero, four
  numbers from the store, the history as a timeline (latest, automatic and safety snapshots) with restore per row, the
  changes of a snapshot and its deduplication; restore shows what will change and keeps a safety snapshot; storage
  (size, deduplication, quick and full check, cleanup); settings (theme, folders, credits); dark and light themes with
  tested contrast; keyboard shortcuts and arrow-key navigation for controllers. Headless UI tests and screenshots.
- Corruption Guard ([ADR 0007](adr/0007-corruption-guard-and-polling-watcher.md)):
  - every backup is compared with the game's last trusted snapshot (size drop, truncated, emptied or zero-filled
    files, damaged headers, missing or unreadable files);
  - a flagged snapshot is kept and marked, and is never used as the baseline;
  - "Mark as good" lets the user accept it;
  - the Guard page in the app, flags in the timeline and in the restore dialog.
- The watcher ([watcher.md](watcher.md)): `savevault-watcher` sees games start and stop (Windows process table,
  Linux `/proc`, Proton by command line) and backs up 20 s after exit, optionally while playing and on a schedule.
  Autostart uses the `Run` key on Windows and a systemd user service on Linux. Measured at 0.012 % CPU with no disk
  writes during play. The app shows its state and alerts, and has a tray icon (open, back up all, quit) and close to
  tray.
- Encrypted cloud sync ([cloud-sync.md](cloud-sync.md), [ADR 0008](adr/0008-encrypted-sync-of-the-vault-through-rclone.md)):
  - AES-256-GCM per file and Argon2id from the passphrase, plus a recovery key;
  - a folder or any rclone remote, with rclone 1.76.1 downloaded and checked against its pinned SHA-256;
  - two-way sync as a union of immutable files, prunes followed safely, and a stop when the cloud looks emptied;
  - sync after every backup (the app and the watcher) with retries;
  - a setup wizard, a settings card, the game page's cloud card, and `savevault-cli cloud`.
- Profiles ([profiles.md](profiles.md), [ADR 0009](adr/0009-profiles-as-snapshot-metadata-with-a-journaled-switch.md)):
  several lines of saves per game, each with its own history and guard baseline; a new profile starts from the save on
  disk; switching keeps the current save, then restores the other profile in one journaled step, tested by cutting it
  at every write point; chips and profile labels in the timeline.
- Embedded fonts: Inter, JetBrains Mono 2.304 and Space Grotesk 2.0.0 (SIL OFL 1.1, licenses next to the files).
- Installers ([installation.md](installation.md), [ADR 0010](adr/0010-velopack-installers-without-an-update-check.md)):
  Velopack `Setup.exe` and a portable zip for Windows, an AppImage and a tar.gz for Linux, built by `release.yml` on a
  `v*` tag with git-cliff notes and `SHA256SUMS.txt`; the AppImage is also built and smoke-tested on every push to
  `develop`. No update check.
- Game art ([game-art.md](game-art.md), [ADR 0011](adr/0011-game-art-from-local-caches-first.md)): covers, hero
  art and logos from Steam's library cache, Lutris, GOG Galaxy and the exe's icon, then, with "Download cover art"
  on, Heroic's URLs, Steam's image server and SteamGridDB with the user's own key; resized and cached; "Art…" picks
  another image or a file.
- `savevault-cli`: `vault init|stats|repair`, `games`, `backup`, `snapshots`, `show`, `diff`, `restore` (with a safety
  snapshot), `forget`, `prune`, `check [--read-data]`.

## Not yet

- Saves kept in the Windows registry (the manifest's `registry` rules) are found by the manifest but not backed up.
- Xbox app save containers are backed up as files but not opened or renamed ([game-detection.md](game-detection.md)).
- `backup --game` in the CLI: the desktop app backs up detected games; the CLI still takes folders.
- Profiles in the CLI; renaming or deleting a profile; retention per profile.
- In the app: a Deck layout below 1280 px wide and an SDL2 controller layer.
- Windows toast notifications (with the installer, M7); format-specific save checks in the guard.

## Launch checklist

From `standards/open-source.md`, as of 2026-12-15.

- [ ] `v1.0.0` released through `release.yml`; CI green on `main`; no open `blocker` issue. The release PR is
      prepared; it is merged and tagged after the owner's go.
- [x] README with banner, badges, hero GIF, features, a comparison table and a quick start; the downloads it points to
      appear with the release.
- [x] `docs/`: architecture, ADRs 0001–0010, installation, privacy, status, configuration (in the app's settings).
- [x] community files and issue forms in `.github/`. Labels `breaking` and `blocker` are owner steps
      ([repository.md](repository.md)).
- [ ] social preview (`docs/images/social-preview.png` is ready), About, Discussions on, Wiki off: owner steps.
- [ ] security: Private vulnerability reporting and CodeQL at the launch (owner). `dotnet list package --vulnerable`
      and `pnpm audit --prod` are clean. Dependabot is configured. CI runs gitleaks over the whole history on every
      pull request.
- [x] release binaries with checksums (`release.yml`). There is no package registry: a desktop app has no image.
- [ ] the owner switches the repository to Public, then adds it to the profile README.

## Waits for the owner

- GitHub settings from [repository.md](repository.md).
- Testing on a real Steam Deck before `v1.0.0`.
- Switching the repository to public at the launch.
