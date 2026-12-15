# Architecture

How SaveVault is built and why. The decisions behind it are in [adr/](adr) (index: [decisions.md](decisions.md)); the
on-disk format of the store is in [storage-format.md](storage-format.md).

## Layers

```
                ┌────────────────────┐ ┌───────────────────┐ ┌────────────────┐
  hosts         │ SaveVault.Desktop  │ │ SaveVault.Watcher │ │ SaveVault.Cli  │
                │ Avalonia, MVVM     │ │ Generic Host      │ │ savevault-cli  │
                └─────────┬──────────┘ └─────────┬─────────┘ └───────┬────────┘
                          └──────────────┬───────┴───────────────────┘
                               ┌─────────▼──────────────┐
  adapters                     │ SaveVault.Infrastructure│──────────┐
                               └─────────┬──────────────┘          │
                               ┌─────────▼──────────────┐ ┌────────▼─────────┐
  use cases                    │ SaveVault.Application  │ │ SaveVault.Storage│  chunk store library
                               └─────────┬──────────────┘ └──────────────────┘
                               ┌─────────▼──────────────┐
  model                        │ SaveVault.Domain       │
                               └────────────────────────┘
```

- **Domain**: games, save locations, snapshots as the app sees them, profiles, guard verdicts. The BCL only.
- **Application**: the use cases (scan games, back up, restore, sync, switch profile, prune) and the ports they need
  (`IGameDetector`, `ISaveStore`, `IClock`, `IFileSystem`, ...). Depends on Domain only.
- **Storage**: the chunk store, a library with no knowledge of games: chunking, hashing, compression, packs, index,
  snapshots, restore, prune. Its own tests, including property tests.
- **Infrastructure**: implements the ports: the store adapter, the launcher detectors, the manifest client, the rclone
  client, the SQLite catalog, the process watcher, the OS paths.
  How a scan finds games and saves (detectors, manifest, Wine/Proton prefixes, globbing) is in
  [game-detection.md](game-detection.md).
- **Hosts**: the composition roots. Each wires the same use cases into a UI, a background service or a terminal.

The dependency rule is enforced by `tests/SaveVault.Architecture.Tests`.

## Principles

- **Never lose a save.** Writes to the store are append-only and atomic; a restore always takes a safety snapshot first
  and swaps files in only after every byte is written and verified.
- **The store is the source of truth.** The SQLite catalog is a cache of it and can be rebuilt.
- **Everything that touches the OS is behind a port**, so the core is tested on Linux without real games.
- **Quiet while you play.** The watcher only looks at process start and stop at a low frequency; it reads no save while
  a game runs unless the user asked for periodic snapshots.

## The desktop app

`SaveVault.Desktop` is MVVM (CommunityToolkit.Mvvm). `App.Compose` is the composition root: it reads `settings.json`,
builds the scanner (`IGameScanner`) and, per vault folder, the save store (`ISaveStore`), and hands them to the view
models; questions to the user go through `IDialogs`. The view models therefore run in tests with fakes or a temp vault,
and the headless tests use the same `Compose` as the real app. Views are found by view model type (`App.axaml`); the
look is in `Themes/Tokens.axaml`, `Themes/Icons.axaml` and `Styles/SaveVault.axaml` ([ADR 0006](adr/0006-desktop-ui-stack-and-design-tokens.md)).

## Data locations

| What                    | Windows                          | Linux                                                   |
| ----------------------- | -------------------------------- | ------------------------------------------------------- |
| settings, catalog, logs | `%APPDATA%\SaveVault`            | `$XDG_DATA_HOME/savevault` (`~/.local/share/savevault`) |
| the store (default)     | `%APPDATA%\SaveVault\vault`      | `$XDG_DATA_HOME/savevault/vault`                        |
| manifest cache          | `%LOCALAPPDATA%\SaveVault\cache` | `$XDG_CACHE_HOME/savevault` (`~/.cache/savevault`)      |

The store's location can be changed in the settings (another disk, a NAS).
