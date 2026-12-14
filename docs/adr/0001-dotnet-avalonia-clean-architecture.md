# Build SaveVault on .NET 10 and Avalonia with a clean architecture

Status: accepted
Date: 2026-12-14

## Context

SaveVault must run on Windows and Linux (including the Steam Deck in Desktop Mode), look like a modern app rather than
a WinForms tool, run a light background watcher, and offer the same operations from a terminal. Its core, the chunk
store, must be testable on any OS without touching the real file system of a user's games.

## Decision

- **.NET 10 LTS** (C# latest), pinned in `global.json`; one solution, `SaveVault.slnx`.
- **Avalonia 12** with **FluentAvalonia** (Fluent design, light and dark following the system) and
  `CommunityToolkit.Mvvm` source generators for the UI.
- Projects with one reason to change each, and the dependency rule tested by `SaveVault.Architecture.Tests`:

  | Project                    | Depends on                  | Holds                                                     |
  | -------------------------- | --------------------------- | --------------------------------------------------------- |
  | `SaveVault.Domain`         | the BCL only                | games, save locations, profiles, guard verdicts           |
  | `SaveVault.Application`    | Domain                      | use cases and the ports they need                         |
  | `SaveVault.Storage`        | the BCL + BLAKE3, Zstandard | the chunk store, a library of its own (ADR 0002)          |
  | `SaveVault.Infrastructure` | Application, Storage        | adapters: store, launchers, manifest, rclone, catalog, OS |
  | `SaveVault.Desktop`        | Infrastructure              | Avalonia UI and its composition root                      |
  | `SaveVault.Watcher`        | Infrastructure              | the background worker (Generic Host)                      |
  | `SaveVault.Cli`            | Infrastructure              | the terminal front end, `savevault-cli`                   |

- The three executables are published **side by side in one self-contained folder per runtime** (`win-x64`,
  `linux-x64`), sharing one copy of the runtime, instead of three single-file executables (each would carry its own
  runtime, about three times the download). The CLI is called `savevault-cli` because Windows file names are not
  case-sensitive and `savevault.exe` would collide with the desktop app's `SaveVault.exe`.

## Consequences

- The store and the use cases are tested on Linux in CI; Windows-only adapters (process events, registry) get their
  own Windows job only when they change.
- Departure from `standards/dotnet.md` (single-file publish): recorded here and in the README; proposed to the owner as
  an addition to the standard for apps with more than one executable.

## Alternatives considered

- **Electron / Tauri with a web UI**: a second language and runtime for a desktop tool whose core is file I/O; larger
  memory footprint for a tray app.
- **WinUI 3 / MAUI**: no Linux desktop, so no Steam Deck.
- **Uno Platform**: viable, but Avalonia has the larger desktop community and FluentAvalonia gives the Windows 11 look
  on Linux too.
- **Single-file executables**: simpler to describe, three times the size with three executables.
