# Registry saves and Xbox containers as files in the snapshot

Status: accepted
Date: 2026-12-15

## Context

The chunk store backs up files. Two kinds of saves are not plain files: registry keys (the manifest's `registry`
rules, on Windows and inside Wine prefixes) and the Xbox app's containers, whose files are named after GUIDs and listed
in a binary index. Both had to be backed up and restored with the same guarantees as files: deduplication, the
Corruption Guard, sync, safety snapshots and profiles.

## Decision

- **A registry key is exported to a file** (`registry.reg`) in a temporary folder and backed up as one more root of the
  snapshot, marked `kind = reg` with the key and the prefix in the metadata ([registry-saves.md](../registry-saves.md)).
  The store format does not change; everything that works on files works on keys.
- **The export is stable text**: regedit's format on Windows (sorted, UTF-8, every type kept as raw bytes when it is
  not plain text) and the prefix's own `user.reg` sections in Wine. An unchanged key gives the same bytes.
- **A restore writes keys after files**, because the registry has no transactions; a failure stops the restore and the
  safety snapshot, taken first as always, undoes it.
- **Xbox containers stay as they are.** They are backed up and restored byte for byte; SaveVault reads
  `containers.index` and `container.<n>` only to show and export files under the game's names
  ([xbox-saves.md](../xbox-saves.md)). It never writes a container, because the format of the Xbox app's own sync
  metadata is not documented.
- **Controllers and toasts add no package**: SDL2 is loaded from the system when present, XInput and the WinRT toast
  API are called directly ([controllers.md](../controllers.md), [watcher.md](../watcher.md)).

## Consequences

- Registry saves work on Windows and in Proton and Wine prefixes, tested with fixture `user.reg` files on every OS and
  against the real registry on Windows.
- An export made on Windows is not restored into a prefix, or the reverse.
- Moving an Xbox save to another account stays a manual step (export, then copy in through the game).
