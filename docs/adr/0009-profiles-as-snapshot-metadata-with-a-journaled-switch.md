# Profiles as snapshot metadata, with a journaled switch

Status: accepted
Date: 2026-12-15

## Context

M6 adds profiles: several lines of saves for one game, and a switch between them that can never lose a save
([plan.md](../plan.md)). The vault is synced between machines ([ADR 0008](0008-encrypted-sync-of-the-vault-through-rclone.md)).
Its files are immutable and content-addressed, except `config` and `guard/accepted`.

## Decision

- **A profile is a label in each snapshot's metadata** (`profile`, "Main" when missing). It is not a folder, a branch
  object or a separate vault. Snapshots are immutable, so the label syncs like everything else and needs no merge.
  Old vaults are "Main" as they are.
- **The active profile is local** (`profiles/active`), because it describes this machine's disk. Two machines may be on
  different profiles of the same game.
- **History, the "unchanged" check and the Corruption Guard baseline are per profile.** Without that, the first
  backup after a switch would be compared with the other profile's save and could be flagged, or skipped as
  unchanged.
- **The switch reuses the journaled restore**, with a safety backup before it and an intent file around it. After a
  crash, the intent file is resolved by comparing the disk with the target snapshot's hashes, not by trusting how far
  the process got.

## Consequences

- A profile cannot be renamed without writing new snapshots, and deleting one means forgetting its snapshots. Both are
  left for later.
- Retention (`prune`) keeps snapshots by age and count across all profiles of a game. Per-profile retention can come
  later without a format change.
- Profiles need no new file kinds in the vault and no change to the storage format.
