# Corruption Guard in the store, a polling watcher in its own process

Status: accepted
Date: 2026-12-15

## Context

Two M4 features need decisions ([plan.md](../plan.md)):

- The **Corruption Guard** must stop a damaged save from replacing a good backup. Games crash while saving, disks fill
  up, cloud clients sync half-written files.
- The **watcher** must notice games start and stop, back up after exit, and cost less than 1 % CPU with no disk work
  during play. It must run on Windows and on Linux, the Steam Deck included, where games run in Proton.

## Decision

### Guard

- The rules are a **pure function in the domain** (`CorruptionGuard.Evaluate`). It compares the new snapshot's file
  fingerprints with those of the game's **last trusted snapshot**. A fingerprint is a file's size, its first 8 bytes,
  and whether samples of it are all zero.
- Rules:
  - total size drop (50 %; 30 % or 70 % to choose);
  - one file truncated by 80 %;
  - a file emptied;
  - a file zero-filled;
  - a text signature turned binary;
  - most files gone;
  - unreadable files.
    Small files (< 4 KiB) are not judged by size. FsCheck properties pin the behaviour:
  - identical files are never flagged;
  - growth never trips a size rule;
  - file order does not matter;
  - looser thresholds never add findings.
- The **store runs the guard on every backup**. It records the verdict, the findings and the fingerprints in the
  snapshot's metadata, so the next backup has its baseline without reading packs. Snapshots from before the guard get
  a baseline from their file list (sizes only).
- A suspicious snapshot is **kept**: deleting data that might be the only copy is worse than keeping a bad one. It is
  never the baseline and never the "last good" one.
- Snapshots are immutable. "Mark as good" is therefore a list of accepted ids in `guard/accepted` inside the vault,
  which travels with the vault.
- Format-specific checks (parsing known save formats) are left for later; the header rule catches the common case.

### Watcher

- **Polling, not events.** Every 5 s the watcher reads the process table:
  - Windows: `Process.GetProcesses` plus `QueryFullProcessImageName`, once per new process;
  - Linux: `/proc`, with `exe` and `cmdline` read once per process.

  WMI or ETW event subscriptions would need elevation (ETW) or a COM-heavy dependency (WMI), and still miss short-lived
  processes or report them late. Measured: 0.012 % of the machine, 14 ms per poll for 481 processes
  ([benchmarks](../benchmarks.md#watcher)).

- A process belongs to a game when its executable path, or a path in its command line, lies inside the game's
  install folder. The command line matters for Proton (`wine64-preloader … Z:\…\common\Game\game.exe`).
- The timing rules are a pure, clock-free `PlayTracker`:
  - back up after exit, once the game has been gone for 20 s, because games keep writing after their window closes;
  - while playing only if the user asks (default off, so no disk work during play);
  - a schedule only for games that are not running.
- **Its own process** (`savevault-watcher`, a Generic Host worker), so backups happen with the window closed and on
  the Deck in Game Mode. One instance per user, held by a lock file.
  - Autostart on Windows: a value under the user's `Run` key.
  - Autostart on Linux: a systemd user service with idle I/O priority.
- **App ↔ watcher talk through files** instead of a pipe:
  - the watcher reads `settings.json` when it changes;
  - it writes `watcher.json` (status and activity) on events and every 5 minutes, never per poll;
  - the app reads it every 5 s and checks that the process is alive.

  The data is small, one-way and survives restarts. A pipe can come when the app needs to send commands.

- Notifications:
  - Linux: `notify-send`;
  - in the app: a notification for a flagged save, an activity list and the tray.
  - Windows toast notifications need a registered app identity, which comes with the installer (M7).

## Consequences

- The guard costs one extra read of at most 192 KiB per file per backup; no pack is read.
- A flagged save never silently becomes the baseline. A user who really wiped a save (new game) marks it good once.
- The watcher sees a game only if it was detected (install folder known); custom games without an install folder
  are backed up by schedule or by hand.
- Polling can miss a game that runs for under 5 s, which has nothing to back up anyway.

## Update 2026-12-15

Format-specific checks were added for 1.0: a file recognised as an Unreal Engine save (GVAS), SQLite, JSON, XML, zip,
gzip or PNG is checked whole (up to 32 MiB), and the rule `FormatBroken` flags a file that was intact in the last good
snapshot and is broken now. Its result travels in `guard.fp` ([storage-format.md](../storage-format.md)).
