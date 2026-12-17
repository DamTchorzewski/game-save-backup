# Profiles

A profile is a separate line of saves for one game, for example "Main", "Modded" or "Before the boss". Each one has
its own history and its own Corruption Guard baseline. Switching profiles swaps the save on disk in one step that a
crash cannot leave half done. [ADR 0009](adr/0009-profiles-as-snapshot-metadata-with-a-journaled-switch.md) records
the design.

## What the user sees

- The profile actions are in the timeline's **Quick Actions** menu. With more than one profile it has **Switch to**,
  **Show** (all profiles, or one), **Rename**, **Snapshots to keep** and **Delete**, each with a submenu per profile.
- **New profile from the save on disk…** asks for a name. The new profile starts as a copy of the save on disk, and later backups go to it.
  The profile you were on keeps a snapshot of the same save, so nothing moves out from under it.
- **Fork State** in the header, or **Fork from here** in a row's Quick Actions, starts a new profile from that
  snapshot (an older one too) without touching the save on disk. Switch to it to play it.
- The timeline is a version tree: the profile on disk runs down the left, and every other profile is an "(Alternate
  Fork)" node with its snapshots indented under it, drawn where it left the line. The **Version Tree** page on the rail
  shows it for the selected game.
- **Show** filters the timeline to one profile. **Switch to** asks to confirm, and puts that profile's save in place.
- With more than one profile, each timeline row names its profile. Restoring a snapshot of another profile also
  switches to that profile, so the next backups go to the right line.
- **Rename** renames a profile. **Delete** lists the profiles that are not on disk, asks to confirm, and forgets all
  the snapshots of the one chosen; Storage → Clean up frees the space.
- **Snapshots to keep** sets the profile's retention: how many of the newest snapshots to keep (`20`), how many days (`90d`), or
  both (`20, 90d`). Empty keeps every snapshot, which is the default.

## How it is stored

- Each snapshot has `profile` in its metadata. A snapshot without it belongs to "Main", so vaults from before M6 need
  no change.
- Which profile is on disk is this machine's state: `profiles/active` in the vault, one `game key<TAB>profile` line per
  game that is not on "Main". Sync never copies it, because another machine has its own save on disk.
- Names are 1 to 40 characters with no control characters. Two names that differ only in case are the same profile.
- A rename writes each snapshot of the profile again with the new name (`Vault.Rewrite`): the same content, time and
  chunks under a new id; the old snapshot files are forgotten. Sync carries this over like any forget, so every machine
  sees the new name. Snapshots marked as good keep their mark, and the active profile and retention follow the name.
- A fork is a copy of the source snapshot (`Vault.CopySnapshot`: the same chunks, no new data) with `profile`,
  `profile-from` (the profile it came from) and `fork-of` (the snapshot id) in its metadata. **+ New profile** records
  the same two keys. A rename rewrites `profile-from` and `fork-of` of the forks too, so the tree stays connected; a
  fork whose source was forgotten is drawn as a line of its own.
- A delete forgets the profile's snapshots. The profile on disk cannot be deleted: switch away first.

## Retention

`profiles/retention` in the vault holds one `game key<TAB>profile<TAB>keep last<TAB>keep days` line per profile with a
limit; it is this machine's choice, like `profiles/active`. A profile keeps its newest _keep last_ snapshots and every
snapshot younger than _keep days_ (either may be empty). The newest snapshot and the newest one the guard trusts are
always kept, whatever the limits, so retention can never leave a profile without a good save. It is applied when it is
set and after every backup of that profile; forgotten snapshots free their space at the next cleanup (`prune`).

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

## In the CLI

```text
savevault-cli profiles <game>                               list, the active one marked with *
savevault-cli profiles create <game> <name>                 a new profile from the save on disk
savevault-cli profiles switch <game> <name>
savevault-cli profiles rename <game> <name> <new-name>
savevault-cli profiles delete <game> <name>
savevault-cli profiles retention <game> <name> [--keep-last N] [--keep-days D]
savevault-cli backup --game <game>                          as the app does: guard, profile, retention
```

`<game>` is a detected game's title or a unique part of it.
