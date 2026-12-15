# Decisions

The index of the architecture decision records in [adr/](adr) and the decisions that are not about the architecture.
A changed decision is a new record; the old one gets the status "superseded".

## Architecture decision records

| #                                                                         | Decision                                                    | Status   |
| ------------------------------------------------------------------------- | ----------------------------------------------------------- | -------- |
| [0001](adr/0001-dotnet-avalonia-clean-architecture.md)                    | .NET 10 and Avalonia with a clean architecture              | accepted |
| [0002](adr/0002-own-content-defined-chunk-store.md)                       | own content-defined, deduplicated chunk store               | accepted |
| [0003](adr/0003-ludusavi-manifest-at-runtime.md)                          | download the Ludusavi manifest at run time, never ship it   | accepted |
| [0004](adr/0004-journaled-restore-transactions.md)                        | journaled restore transactions                              | accepted |
| [0005](adr/0005-read-launcher-files-and-map-wine-prefixes.md)             | read launcher files, resolve Windows rules in Wine prefixes | accepted |
| [0006](adr/0006-desktop-ui-stack-and-design-tokens.md)                    | FluentAvalonia restyled with own tokens, icons and charts   | accepted |
| [0007](adr/0007-corruption-guard-and-polling-watcher.md)                  | Corruption Guard in the store, a polling watcher process    | accepted |
| [0008](adr/0008-encrypted-sync-of-the-vault-through-rclone.md)            | Encrypted file-level sync of the vault, through rclone      | accepted |
| [0009](adr/0009-profiles-as-snapshot-metadata-with-a-journaled-switch.md) | Profiles as snapshot metadata, with a journaled switch      | accepted |
| [0010](adr/0010-velopack-installers-without-an-update-check.md)           | Velopack installers, without an update check                | accepted |
| [0011](adr/0011-game-art-from-local-caches-first.md)                      | Game art from local caches first, downloads opt-in          | accepted |

## Other decisions

| Date       | Decision                                                                                                    |
| ---------- | ----------------------------------------------------------------------------------------------------------- |
| 2026-12-14 | MIT, holder DamReboot IT Damian Chabracki; private repository until the `v1.0.0` launch checklist is done.  |
| 2026-12-14 | Windows and Linux (Steam Deck included) for 1.0; macOS, own cloud accounts and save sharing are out of 1.0. |
| 2026-12-14 | No telemetry; the only network calls are the manifest download, the rclone download and the user's remote.  |
| 2026-12-15 | JetBrains Mono 2.304 and Space Grotesk 2.0.0 are embedded from their official releases (owner's go); OFL.   |
| 2026-12-15 | Registry saves and Xbox containers are backed up as files in the snapshot (ADR 0012).                       |
| 2026-12-15 | Controllers through the system's SDL2 or XInput, toasts through WinRT called directly: no new packages.     |
| 2026-12-14 | A root `package.json` wraps the dotnet commands in the standard script names (`standards/dotnet.md`).       |
