# Profiles

A profile is a separate line of saves for one game, for example "Main", "Modded" or "Before the boss". Each one has
its own history and its own Corruption Guard baseline. Switching profiles swaps the save on disk in one step that a
crash cannot leave half done. [ADR 0009](adr/0009-profiles-as-snapshot-metadata-with-a-journaled-switch.md) records
the design.

## What the user sees

- On the game page, chips above the timeline: "All" and one per profile, with a count. A dot marks the profile the
  save on disk belongs to. The chips appear once a game has a second profile.
- **+ New profile** asks for a name. The new profile starts as a copy of the save on disk, and later backups go to it.
  The profile you were on keeps a snapshot of the same save, so nothing moves out from under it.
- Choosing a chip filters the timeline. **Switch to …** then asks to confirm, and puts that profile's save in place.
- With more than one profile, each timeline row names its profile. Restoring a snapshot of another profile also
  switches to that profile, so the next backups go to the right line.

## How it is stored

- Each snapshot has `profile` in its metadata. A snapshot without it belongs to "Main", so vaults from before M6 need
  no change.
- Which profile is on disk is this machine's state: `profiles/active` in the vault, one `game key<TAB>profile` line per
  game that is not on "Main". Sync never copies it, because another machine has its own save on disk.
- Names are 1 to 40 characters with no control characters. Two names that differ only in case are the same profile.

## The switch

1. The save on disk is backed up into the active profile (a safety snapshot with `before-switch` in its metadata).
   Nothing is lost even if the user never switches back.
2. `profiles/switch.json` records the game, the two profiles and the target snapshot.
3. The target profile's newest snapshot that the guard did not flag is restored with the journaled restore
   ([ADR 0004](adr/0004-journaled-restore-transactions.md)). Files only the old profile had are removed; they are in
   the safety snapshot.
4. The target becomes active, and `switch.json` is deleted.

If the process stops at any point, the next use of the vault finishes the job. Opening the vault completes or rolls back
the file swap, as for any restore. If `switch.json` is still there, every file of the target snapshot is compared by
size and BLAKE3 hash with the disk. When they all match, the target is active; otherwise the old profile stays active.

`ProfileTests.A_switch_cut_anywhere_leaves_one_whole_profile_live_and_loses_nothing` cuts a switch at every fault
point it passes (`switch:intent-written`, every `restore:*` point, `switch:restored`). After each cut it checks that
the disk holds exactly one profile's save, that the active profile names it, and that both saves can still be
switched to.

## Not in the CLI

`savevault-cli` works on folders, not detected games (see [status.md](status.md)), so profiles are in the app only.
