# Restore as a journaled transaction next to the live files

Status: accepted
Date: 2026-12-14

## Context

Restoring overwrites the live save, the one thing SaveVault must never damage. A restore can fail half way (a game
still holds a file, the disk fills up, the power goes) and a save is often several files that only make sense
together (a slot and its index, a world and its player data).

## Decision

- Every file is first **staged** next to its target (`<file>.svrestore-<id>`) and verified against the BLAKE3 hash in
  the snapshot. A failure up to this point changes nothing.
- Then a **journal** in the vault (`transactions/`) moves to `Prepared`, and each target is swapped by renames on the
  same volume: old file to `<file>.svbackup-<id>`, staged file to the target. The journal then moves to `Committed`
  and the backups are deleted.
- An error during the swap rolls every target back at once; a crash is rolled back (or, if `Committed`, finished)
  the next time the vault is opened. Every crash point is tested (`CrashTests`).
- Files already equal to the snapshot are not touched. Files of the save that are not in the snapshot are removed in
  the same transaction when the caller lists them.
- The callers (CLI, app, watcher) take a **safety snapshot** of the live files before any restore.

## Consequences

- A restore needs free space for one more copy of the changed files, on the save's own volume.
- A game that holds its save open makes the swap fail cleanly; the user is told to close the game.

## Alternatives considered

- **Write in place**: a failure leaves a mix of old and new files.
- **Swap the whole folder**: one rename, but save folders often also hold files that are not saves (logs, configs,
  shader caches), and a folder cannot be renamed while any file in it is open on Windows.
- **Rely on the safety snapshot only**: it makes a manual repair possible, but the user would have to notice first.
