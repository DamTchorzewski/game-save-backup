# SaveVault plan

Roadmap from an empty repository to the public `v1.0.0`, written on 2026-12-14 before any code. Each architecture
choice becomes an ADR in `docs/adr/` when it is built. Standards: `reops/standards/` (above all `open-source.md`,
`dotnet.md`, `git.md`, `workflows.md`).

## Product

**SaveVault** is a cross-platform game save manager: it finds your games, backs up their saves automatically, keeps
every version without wasting disk (Git-like, deduplicated), refuses to overwrite a good backup with a corrupted save,
and syncs encrypted to the cloud you already have. Windows and Linux, including the Steam Deck.

- Repository: `game-save-backup`, MIT, holder DamReboot IT Damian Chabracki, private until `v1.0.0`.
- About: `Cross-platform game save manager with Git-like deduplicated versioning, corruption guard, and E2E encrypted cloud sync.`
- Topics: `csharp`, `dotnet`, `avalonia`, `gaming`, `save-manager`, `backup`, `steam-deck`, `windows`, `linux`,
  `rclone`, `sqlite`, `cross-platform`, `deduplication`.
- Competes with: Ludusavi (excellent coverage, utilitarian UI, no dedup history), GameSave Manager (Windows only,
  dated), Steam Cloud (Steam only, conflicts). The edge: versions with dedup, corruption guard, modern UI, profiles.
- Website: the documentation in `docs/` (and GitHub Pages for it later if needed).

## Scope of v1.0

**Must-have**

1. Game detection: Steam (all library folders, Proton prefixes), Epic, GOG (Galaxy and offline installers), Xbox /
   Game Pass (where saves are readable), Ubisoft Connect, EA app, Heroic and Lutris on Linux, plus custom games.
2. Save locations from the **Ludusavi manifest** (community data from PCGamingWiki), downloaded and cached at runtime,
   with attribution; never bundled (its data has its own license; ADR records it). Custom paths per game.
3. Backup and restore with one click, per game or all; scheduled backups.
4. Cloud sync through **rclone** (Google Drive, OneDrive, Dropbox, S3/B2, WebDAV, SMB/NAS and 40+ more), driven over
   its remote-control API (`rclone rcd`), the binary downloaded and verified by checksum on first use.

**Killer features**

1. **Versioned, deduplicated store**: content-defined chunking (FastCDC), chunks addressed by BLAKE3, compressed with
   Zstandard, packed into pack files; each backup is a snapshot (a tree of files → chunks). 100 snapshots of a campaign
   cost little more than one. Snapshot browser with diff (files added/changed/removed, size).
2. **Corruption Guard**: before a snapshot becomes "good" and before it is uploaded, rules check it (size drop > N %,
   zero-filled or truncated files, failed format-specific checks where known, read errors); a suspicious snapshot is
   kept but flagged, never replaces the last good one in the cloud, and the user is warned.
3. **Silent Process Watcher**: a light background service sees a game start and stop (Windows: process events via
   WMI/ETW with polling fallback; Linux: `/proc` polling at low frequency) and snapshots after exit, and optionally
   every N minutes while playing; measured to cost < 1 % CPU and no I/O during play.
4. **Profiles / save switcher**: named slots per game ("Main", "Modded", "Before the boss"); switching swaps the live
   save with a snapshot atomically, after taking a safety snapshot.
5. **End-to-end encryption**: the store is encrypted before it leaves the machine (AES-256-GCM per pack, keys derived
   from a passphrase with Argon2id, a recovery key shown once); the cloud only sees opaque packs.
6. **Steam Deck**: AppImage that works in Desktop Mode, a gamepad-friendly layout, and the watcher as a systemd user
   service (Game Mode integration through a Decky plugin is a `1.x` idea).

**Not in v1.0**: macOS, cloud accounts of our own, sharing saves between users, mobile.

## Architecture (Clean Architecture, `standards/dotnet.md`)

```
src/
  SaveVault.Domain/          Game, SaveLocation, Snapshot, Chunk, Profile, GuardVerdict
  SaveVault.Application/     use cases: ScanGames, Backup, Restore, Sync, SwitchProfile, Prune; ports
  SaveVault.Storage/         the chunk store: FastCDC, BLAKE3, Zstd, packs, index, encryption, GC (own library, own tests)
  SaveVault.Infrastructure/  launcher detectors, manifest client, rclone client, SQLite (EF Core), OS process watcher
  SaveVault.Desktop/         Avalonia UI (FluentAvalonia, CommunityToolkit.Mvvm), tray, composition root
  SaveVault.Watcher/         background worker (Generic Host), talks to the UI over a named pipe / Unix socket
  SaveVault.Cli/             the same use cases from the terminal (scripts, headless)
tests/                       unit per project, property tests for the store (FsCheck), architecture test, fixtures of launcher files
```

- The store format is versioned and documented in `docs/storage-format.md`; a format change is a major version.
- Restore writes to a temp folder and swaps atomically; it always takes a safety snapshot first.
- SQLite holds the catalog (games, locations, snapshot metadata); the chunk store is the source of truth and the
  catalog can be rebuilt from it.

## Stack (check the current versions when bootstrapping)

.NET 10 LTS, C# latest, Avalonia 11.3+ (12 if stable), FluentAvalonia, CommunityToolkit.Mvvm,
Microsoft.Extensions.Hosting/DI/Logging + Serilog, EF Core + SQLite, ZstdSharp, Blake3 (.NET binding), System.IO.Hashing
(XxHash3 for quick change detection), Konscious Argon2 or libsodium binding, YamlDotNet (manifest), Velopack (installers
and updates), xUnit v3, FsCheck, NSubstitute, NetArchTest.

## Milestones

| #   | Branch                | Delivers                                                                                                             | Done when                                                                       |
| --- | --------------------- | -------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------- |
| M0  | `chore/bootstrap`     | solution per `dotnet.md`, package.json wrapper, CI, `.github/` community files, docs skeleton, ADR 0001-0003         | `pnpm check` and CI green                                                       |
| M1  | `feat/chunk-store`    | FastCDC + BLAKE3 + Zstd + packs + snapshots + restore + prune/GC, CLI commands                                       | property tests (restore = original, dedup ratio on fixtures), benchmark in docs |
| M2  | `feat/game-detection` | manifest client and cache, launcher detectors (Steam, Epic, GOG, Heroic, Lutris first), path resolution incl. Proton | fixture-based tests per launcher on both OSes                                   |
| M3  | `feat/desktop-ui`     | Avalonia app: library, game page with snapshot timeline and diff, backup/restore, settings, light/dark               | UI smoke test (Avalonia.Headless), keyboard and gamepad navigation              |
| M4  | `feat/guard-watcher`  | Corruption Guard rules, process watcher service, scheduled backups, tray, notifications                              | guard rules unit-tested; watcher CPU measured and documented                    |
| M5  | `feat/cloud-sync`     | encryption, rclone integration, remote setup wizard, upload/download, conflict handling                              | e2e against a local rclone remote (folder, MinIO-compatible) in CI              |
| M6  | `feat/profiles`       | profiles/slots, atomic switch, more launchers (Xbox, Ubisoft, EA)                                                    | switch tested with a crash-in-the-middle fixture                                |
| M7  | `chore/launch`        | Velopack installers, AppImage, Steam Deck check, README with hero GIF, docs, `v1.0.0`                                | `open-source.md` launch checklist complete                                      |

## Risks

| Risk                                     | Answer                                                                    |
| ---------------------------------------- | ------------------------------------------------------------------------- |
| Xbox/Game Pass saves live in containers  | read-only support where the format is known; documented as limited        |
| anti-cheat or launchers dislike watchers | no injection, no handles to the game process; only process start/stop     |
| restoring the wrong save                 | safety snapshot before every restore and switch; undo in the UI           |
| manifest license                         | downloaded at runtime with attribution, not shipped in the repo or binary |
| no code signing certificate              | checksums, SmartScreen note in the README; signing later                  |

## Owner steps

GitHub settings from `docs/repository.md`; switching to public at the launch; testing on a real Steam Deck before
`v1.0.0`.
