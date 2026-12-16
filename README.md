<h1 align="center"><img src="docs/images/logo.svg" alt="" width="40" height="40" align="absmiddle"> SaveVault</h1>

<p align="center"><b>Every version of every game save, guarded and encrypted.</b><br>
Deduplicated history, a check against damaged saves, profiles and end-to-end encrypted sync to the cloud you already have. Windows, Linux and the Steam Deck.</p>

<p align="center">
  <a href="https://github.com/DamTchorzewski/game-save-backup/actions/workflows/build.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/DamTchorzewski/game-save-backup/build.yml?branch=main&style=flat&label=CI"></a>
  <a href="https://github.com/DamTchorzewski/game-save-backup/releases"><img alt="Latest release" src="https://img.shields.io/github/v/release/DamTchorzewski/game-save-backup?style=flat&color=4f7a00&include_prereleases"></a>
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-4f7a00?style=flat"></a>
  <a href="https://dotnet.microsoft.com"><img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-4f7a00?style=flat"></a>
  <a href="https://avaloniaui.net"><img alt="Avalonia 12" src="https://img.shields.io/badge/Avalonia-12-4f7a00?style=flat"></a>
  <img alt="Windows, Linux, Steam Deck" src="https://img.shields.io/badge/Windows%20%7C%20Linux%20%7C%20Steam%20Deck-4f7a00?style=flat">
</p>

<p align="center"><img src="docs/images/boards/hero.png" alt="SaveVault: the library on the left, a game's hero and its save history as a timeline, deduplication and changes on the right" width="100%"></p>

> **Status:** `v1.0.0` is released. What works is in [docs/status.md](docs/status.md); the scope is in
> [docs/plan.md](docs/plan.md).

## Features

- **Every version, little disk**: content-defined chunks (FastCDC), BLAKE3 ids and Zstandard. 100 versions of a 2 MiB
  save take 3.4 MiB on disk ([benchmarks](docs/benchmarks.md)).
- **Restores that cannot half-happen**: files are staged and verified, then swapped in one journaled transaction that is
  rolled back after a crash. A safety snapshot is taken first ([ADR 0004](docs/adr/0004-journaled-restore-transactions.md)).
- **Corruption Guard**: every backup is checked against the last good one (size drops, truncated, zero-filled or
  damaged files, and broken Unreal, SQLite, JSON, XML and zip saves). A damaged save is kept but flagged, never
  counted as good.
- **Backs up when you stop playing**: a light background watcher sees games close (Proton included) and backs them up.
  It uses 0.012 % CPU and writes nothing to disk while you play ([watcher](docs/watcher.md)).
- **End-to-end encrypted cloud sync**: your own NAS, Google Drive, OneDrive, Dropbox, S3 and 40+ more, through
  rclone. Files are sealed with AES-256-GCM under a key that only your passphrase unlocks ([cloud sync](docs/cloud-sync.md)).
- **Profiles**: separate lines of saves per game (a modded run, a new game plus), each with its own retention.
  Switching swaps the save on disk in one step that a crash cannot leave half done ([profiles](docs/profiles.md)).
- **Finds your games and their saves**:
  - Steam (every library, Proton prefixes), Epic, GOG, Heroic, Legendary, Lutris, Ubisoft Connect, the EA app,
    Xbox / Game Pass and your own entries;
  - saves of uninstalled games too, saves in the Windows registry (also inside Proton prefixes) and the Xbox app's
    save containers, shown under the game's own file names;
  - the whole 52,000-game manifest in about 2 s ([game detection](docs/game-detection.md)).
- **Desktop app and CLI**:
  - a timeline per game, a restore preview, storage health and cleanup;
  - dark and light themes, a Steam Deck layout, controllers through SDL2 or XInput;
  - notifications when a background backup looks damaged;
  - `savevault-cli` for scripts: `backup --game`, profiles, retention, Xbox containers.

## How it compares

[Ludusavi](https://github.com/mtkennerly/ludusavi) is the popular open-source save backup tool, and SaveVault uses its
manifest. Facts are from Ludusavi's README and help pages, checked on 2026-12-15.

|                         | SaveVault                                            | Ludusavi                                                              |
| ----------------------- | ---------------------------------------------------- | --------------------------------------------------------------------- |
| License, platforms      | MIT; Windows, Linux, Steam Deck                      | MIT; Windows, Linux, macOS, Steam Deck                                |
| Versions kept           | every snapshot, deduplicated by chunks               | full and differential backups, with retention per kind                |
| Backup when a game ends | a background watcher, no launcher set-up             | `wrap` command, set up per launcher (Steam, Heroic, Lutris, Playnite) |
| Damaged saves           | every backup checked; flagged, never "last good"     | a validate button checks backup files against the backup's mapping    |
| Cloud                   | through rclone, encrypted by SaveVault (AES-256-GCM) | through rclone or a synced folder; the docs describe no encryption    |
| Save profiles per game  | yes, with a crash-safe switch                        | not described                                                         |
| macOS                   | no                                                   | yes                                                                   |

## About

SaveVault (repository: `game-save-backup`) finds your games (Steam, Epic, GOG, Heroic, Lutris and more), backs up their saves automatically and keeps
every version without wasting disk: saves are split into content-defined chunks, so a hundred snapshots of a campaign
cost little more than one.

- **Local-first**: no account, no telemetry ([docs/privacy.md](docs/privacy.md)).
- **Save locations** come from the community [Ludusavi manifest](https://github.com/mtkennerly/ludusavi-manifest)
  (compiled from [PCGamingWiki](https://www.pcgamingwiki.com)), downloaded at run time and credited in the app.

## Tech stack

|         |                                                                                                            |
| ------- | ---------------------------------------------------------------------------------------------------------- |
| Stack   | .NET 10 (C#), clean architecture ([ADR 0001](docs/adr/0001-dotnet-avalonia-clean-architecture.md))         |
| UI      | Avalonia 12, FluentAvalonia, CommunityToolkit.Mvvm                                                         |
| Storage | own chunk store: FastCDC, BLAKE3, Zstandard ([ADR 0002](docs/adr/0002-own-content-defined-chunk-store.md)) |
| Tests   | xUnit v3, FsCheck, NSubstitute, NetArchTest                                                                |
| Tooling | pnpm scripts around `dotnet`, husky, commitlint, Prettier, git-cliff                                       |

Code, comments, documentation and commits are in English.

## Screenshots

<p align="center"><img src="docs/images/hero.gif" alt="A tour of SaveVault: the library and a game's history, the Corruption Guard, storage and settings" width="100%"></p>

<p align="center"><img src="docs/images/boards/guard.png" alt="The Corruption Guard: a save filled with zero bytes kept but flagged, with the recent activity" width="100%"></p>

<p align="center"><img src="docs/images/boards/deck.png" alt="SaveVault in the Deck layout at 1280 by 800: narrower columns and larger controls" width="100%"></p>

<p align="center"><img src="docs/images/boards/storage.png" alt="Storage: 75% saved by deduplication and compression, with health checks and cleanup" width="100%"></p>

<p align="center"><img src="docs/images/boards/settings.png" alt="Settings: automatic backups after a game closes, encrypted cloud sync and the Corruption Guard threshold" width="100%"></p>

<p align="center"><img src="docs/images/boards/first-run.png" alt="The first run: saves of five games found across Epic Games, GOG Galaxy, Heroic, Lutris and Steam" width="100%"></p>

The games and their art are fictional. `pnpm readme:shots` renders the frames with the headless UI test and
`pnpm readme:boards` frames them; every view in both themes is in [docs/images/screenshots](docs/images/screenshots).

## Quick start

Download the installer for your system from the [latest release](https://github.com/DamTchorzewski/game-save-backup/releases/latest):

- **Windows:** `…-win-x64-Setup.exe`.
- **Linux and the Steam Deck:** `…-linux-x64.AppImage`.

Then open SaveVault: its first run finds your games. Details, checksums and the Steam Deck steps:
[docs/installation.md](docs/installation.md).

From source:

```bash
git clone https://github.com/DamTchorzewski/game-save-backup && cd game-save-backup
pnpm install && dotnet run --project src/SaveVault.Desktop
```

Requirements: .NET 10 SDK (`global.json`), Node 22 (`.nvmrc`) and pnpm 11 (`packageManager`) for the scripts and hooks.

## Scripts

| Script              | Does                                                                        |
| ------------------- | --------------------------------------------------------------------------- |
| `pnpm format`       | `dotnet format` and Prettier                                                |
| `pnpm format:check` | the same, verify only                                                       |
| `pnpm lint`         | Release build, warnings as errors (the analyzers are the linter)            |
| `pnpm test`         | every test project                                                          |
| `pnpm check`        | `format:check`, `lint`, `test`                                              |
| `pnpm build`        | self-contained builds for `win-x64` and `linux-x64` in `artifacts/publish/` |
| `pnpm package`      | the installers from those builds in `artifacts/release/` (`--rid <rid>`)    |
| `pnpm changelog`    | `CHANGELOG.md` from the commits (git-cliff)                                 |

## Configuration

SaveVault reads no environment variables; everything is in the app's settings ([docs/architecture.md](docs/architecture.md#data-locations)).

## Structure

```
src/
  SaveVault.Domain/          entities, value objects
  SaveVault.Application/     use cases and ports
  SaveVault.Storage/         ★ the chunk store (docs/storage-format.md)
  SaveVault.Infrastructure/  adapters: store, launchers, manifest, rclone, catalog, OS
  SaveVault.Desktop/         Avalonia app
  SaveVault.Watcher/         background worker
  SaveVault.Cli/             savevault-cli
tests/                       one test project per layer + architecture tests
benchmarks/                  dedup and throughput of the store (docs/benchmarks.md)
docs/                        documentation, ADRs in docs/adr/
scripts/                     pnpm build and package, the release version check, the hero GIF
```

## Branches and workflows

Work happens on `<type>/<topic>` branches merged into `develop` and released into `main`, with Conventional Commits,
as in the shared `reops/standards` (`git.md`, `workflows.md`, `dotnet.md`, `open-source.md`). CI is
[ci.yml](.github/workflows/ci.yml), builds are [build.yml](.github/workflows/build.yml), and a `v*` tag publishes a
release through [release.yml](.github/workflows/release.yml).

**Departures from the standards (and why)**

- No `deploy.yml` and no `weekly.yml`: nothing is hosted; releases are built from tags.
- The release's Windows job runs on Windows, because Velopack builds `Setup.exe` with Windows tools.
- No Docker image: a desktop app ships as installers ([installation.md](docs/installation.md)).
- The three executables share one self-contained folder instead of being single files
  ([ADR 0001](docs/adr/0001-dotnet-avalonia-clean-architecture.md)).

## Documentation

| Document                                         | Covers                                     |
| ------------------------------------------------ | ------------------------------------------ |
| [DESIGN.md](DESIGN.md)                           | the visual direction and palette           |
| [docs/plan.md](docs/plan.md)                     | scope of 1.0, milestones, risks            |
| [docs/status.md](docs/status.md)                 | what works now                             |
| [docs/architecture.md](docs/architecture.md)     | layers, principles, data locations         |
| [docs/storage-format.md](docs/storage-format.md) | the on-disk format of the store            |
| [docs/decisions.md](docs/decisions.md)           | index of the ADRs and other decisions      |
| [docs/testing.md](docs/testing.md)               | test projects and how to run them          |
| [docs/watcher.md](docs/watcher.md)               | the background watcher and autostart       |
| [docs/cloud-sync.md](docs/cloud-sync.md)         | encrypted cloud sync, set up and limits    |
| [docs/profiles.md](docs/profiles.md)             | profiles, the crash-safe switch, retention |
| [docs/game-detection.md](docs/game-detection.md) | launchers, the manifest, save paths        |
| [docs/registry-saves.md](docs/registry-saves.md) | saves kept in the Windows registry         |
| [docs/xbox-saves.md](docs/xbox-saves.md)         | Xbox app / Game Pass save containers       |
| [docs/game-art.md](docs/game-art.md)             | covers, heroes and logos                   |
| [docs/controllers.md](docs/controllers.md)       | controllers and the Deck layout            |
| [docs/installation.md](docs/installation.md)     | downloads, Windows, Linux, Steam Deck      |
| [docs/privacy.md](docs/privacy.md)               | every network call and what it sends       |
| [docs/repository.md](docs/repository.md)         | GitHub settings (owner checklist)          |

## Contributing

See [.github/CONTRIBUTING.md](.github/CONTRIBUTING.md). Issues labelled `good first issue` are a good start.

## License

[MIT](LICENSE) © 2026 DamReboot IT Damian Chabracki.

---

<p align="center"><a href="https://damreboot.pl"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/damreboot/company-dark.svg"><img src="docs/images/damreboot/company-light.svg" alt="damreboot.pl: company website" height="36"></picture></a><a href="https://www.linkedin.com/in/damian-tchorzewski-3b2388275/"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/damreboot/linkedin-dark.svg"><img src="docs/images/damreboot/linkedin-light.svg" alt="LinkedIn: let's connect" height="36"></picture></a><a href="mailto:damianchabracki@gmail.com"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/damreboot/email-dark.svg"><img src="docs/images/damreboot/email-light.svg" alt="E-mail: write to me" height="36"></picture></a><a href="https://github.com/DamTchorzewski/game-save-backup/releases"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/damreboot/release-dark.svg"><img src="docs/images/damreboot/release-light.svg" alt="MIT licence and the latest release" height="36"></picture></a></p>

<p align="center">
  <picture><source media="(prefers-color-scheme: dark)" srcset="docs/images/damreboot/engineered-dark.svg"><img src="docs/images/damreboot/engineered-light.svg" alt="" height="33" align="middle"></picture> Engineered by <b>Damian Chabracki</b> (DamReboot IT)
</p>
