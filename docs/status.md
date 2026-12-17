# Status

What works, what waits and what is missing, milestone by milestone ([plan.md](plan.md)). As of 2026-12-17.

**Released 1.0.0** on 2026-12-15: tag `v1.0.0` on `main`, installers on the Releases page, repository public.

| #   | Milestone                                               | State                |
| --- | ------------------------------------------------------- | -------------------- |
| M0  | bootstrap: solution, tooling, CI, community files, ADRs | done                 |
| M1  | chunk store                                             | done                 |
| M2  | game detection                                          | done                 |
| M3  | desktop UI                                              | done                 |
| M4  | Corruption Guard, watcher, schedules, tray              | done                 |
| M5  | encryption and cloud sync                               | done                 |
| M6  | profiles, more launchers                                | done                 |
| M7  | installers, README, `v1.0.0`                            | done; released 1.0.0 |
| M8  | complete 1.0: art, registry, Xbox, CLI, Deck, gamepad   | done                 |

## Works

- The solution builds on .NET 10 with warnings as errors; the dependency rule is tested.
- The chunk store (`SaveVault.Storage`, format 1, [storage-format.md](storage-format.md)): FastCDC + BLAKE3 + Zstandard,
  packs, index, snapshots, journaled restore with rollback, forget, prune with repacking, check, index repair. Property,
  crash-point and corruption tests; 100 versions of a 2 MiB save take 3.4 MiB ([benchmarks.md](benchmarks.md)).
- Game detection ([game-detection.md](game-detection.md)): the Ludusavi manifest downloaded and cached (ETag, once a
  day, offline fallback); Steam (all libraries, Proton prefixes), Epic, GOG (registry), Heroic (Epic and GOG, prefixes),
  Legendary, Lutris (Wine prefixes), Ubisoft Connect, the EA app, Xbox / Game Pass and custom games in
  `custom-games.yaml`; saves of uninstalled games; a full scan of the 52,542-game manifest in about 2 s. Fixture tests
  per launcher run on Linux and, for the adapters, on Windows.
- Registry saves ([registry-saves.md](registry-saves.md), [ADR 0012](adr/0012-registry-saves-and-xbox-containers-as-files.md)):
  the manifest's `registry` keys, in this machine's registry on Windows and in `user.reg` / `system.reg` of Wine and
  Proton prefixes, exported to a stable text file in each snapshot and written back on restore after the files.
- Xbox app saves ([xbox-saves.md](xbox-saves.md)): the `wgs` container folder of every Xbox app game; `containers.index`
  and `container.<n>` are read, so changes show the game's own file names, and `savevault-cli xbox list|export` lists
  them or copies them out under those names.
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
  - the Guard page in the app, flags in the timeline and in the restore dialog;
  - format checks for Unreal Engine saves (GVAS), SQLite, JSON, XML, zip, gzip and PNG: a file that was intact and is
    broken now is flagged (`FormatBroken`).
- The watcher ([watcher.md](watcher.md)): `savevault-watcher` sees games start and stop (Windows process table,
  Linux `/proc`, Proton by command line) and backs up 20 s after exit, optionally while playing and on a schedule.
  Autostart uses the `Run` key on Windows and a systemd user service on Linux. Measured at 0.012 % CPU with no disk
  writes during play. The app shows its state and alerts, and has a tray icon (open, back up all, quit) and close to
  tray. A flagged or failed background backup raises a desktop notification: a Windows toast or `notify-send`
  (Notifications in Settings).
- Encrypted cloud sync ([cloud-sync.md](cloud-sync.md), [ADR 0008](adr/0008-encrypted-sync-of-the-vault-through-rclone.md)):
  - AES-256-GCM per file and Argon2id from the passphrase, plus a recovery key;
  - a folder or any rclone remote, with rclone 1.76.1 downloaded and checked against its pinned SHA-256;
  - two-way sync as a union of immutable files, prunes followed safely, and a stop when the cloud looks emptied;
  - sync after every backup (the app and the watcher) with retries;
  - a setup wizard, a settings card, the game page's cloud card, and `savevault-cli cloud`;
  - several places for one cloud copy (a NAS and a cloud drive at once), each with its own sync record, and the Sync
    matrix page (games × places).
- Profiles ([profiles.md](profiles.md), [ADR 0009](adr/0009-profiles-as-snapshot-metadata-with-a-journaled-switch.md)):
  several lines of saves per game, each with its own history and guard baseline; a new profile starts from the save on
  disk; switching keeps the current save, then restores the other profile in one journaled step, tested by cutting it
  at every write point; chips and profile labels in the timeline; renaming (the snapshots are written again under the
  new name and sync follows), deleting a profile that is not on disk, and retention per profile (keep the newest N,
  keep D days; the newest good snapshot always stays); forks from any snapshot, drawn as a version tree with a lane
  per profile.
- The second concept pass ([concept-review.md](concept-review.md)): top bar with status pills, rail with Version tree
  and Sync matrix pages, and below 720 px a phone layout of its own (header, tabs: Library, Timeline, Guard, Cloud,
  Settings).
- Embedded fonts: Inter, JetBrains Mono 2.304 and Space Grotesk 2.0.0 (SIL OFL 1.1, licenses next to the files).
- Installers ([installation.md](installation.md), [ADR 0010](adr/0010-velopack-installers-without-an-update-check.md)):
  Velopack `Setup.exe` and a portable zip for Windows, an AppImage and a tar.gz for Linux, built by `release.yml` on a
  `v*` tag with git-cliff notes and `SHA256SUMS.txt`; the AppImage is also built and smoke-tested on every push to
  `develop`. No update check.
- Game art ([game-art.md](game-art.md), [ADR 0011](adr/0011-game-art-from-local-caches-first.md)): covers, hero
  art and logos from Steam's library cache, Lutris, GOG Galaxy and the exe's icon, then, with "Download cover art"
  on, Heroic's URLs, Steam's image server and SteamGridDB with the user's own key; resized and cached; "Art…" picks
  another image or a file.
- Controllers and the Steam Deck ([controllers.md](controllers.md)): SDL2's game controller API from the system's
  SDL2 (every Steam Deck), else XInput on Windows; D-pad and stick move the focus, A/B/X/Y/LB/RB act; only while the
  window is in front. A window 1280 px wide or less gets the Deck layout (narrow columns, 48 px controls).
- `savevault-cli`: `vault init|stats|repair`, `games`, `backup --game <title>` (as the app: guard, profile, retention)
  or `backup --source`, `snapshots`, `show`, `diff`, `restore` (with a safety snapshot), `forget`, `prune`,
  `check [--read-data]`, `profiles [create|switch|rename|delete|retention]`, `xbox list|export`, `cloud`.

## Not yet

Nothing planned for 1.0 is missing. Out of scope for 1.0 ([decisions.md](decisions.md)): macOS, accounts of our own,
sharing saves between people, moving an Xbox save to another account automatically.

## Launch checklist

From `standards/open-source.md`, as of 2026-12-16.

- [x] `v1.0.0` released through `release.yml` from the tag on `main` (release PR #10, merged with the owner's go).
- [x] README with banner, badges, hero GIF, features, a comparison table and a quick start; the downloads it points to
      appear with the release.
- [x] `docs/`: architecture, ADRs 0001–0012, installation, privacy, status, configuration (in the app's settings).
- [x] community files and issue forms in `.github/`; labels, rulesets and the other settings applied on 2026-12-15
      ([repository.md](repository.md)).
- [x] About, Wiki off, Discussions on.
- [ ] social preview upload (`docs/images/social-preview.png` is ready): the owner uploads it by hand.
- [x] security: Dependabot alerts and security updates, secret scanning, push protection, Private vulnerability
      reporting and CodeQL default setup are on. `dotnet list package --vulnerable`
      and `pnpm audit --prod` are clean. Dependabot is configured. CI runs gitleaks over the whole history on every
      pull request.
- [x] release binaries with checksums (`release.yml`). There is no package registry: a desktop app has no image.
- [x] the repository is public (2026-12-15).
- [ ] the owner adds it to the profile README.

## Waits for the owner

- The social preview upload and the profile README entry.
- A test on real Steam Deck hardware.
