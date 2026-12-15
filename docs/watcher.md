# The watcher

`savevault-watcher` is a small background program that backs up a game's saves after you close it. The desktop app
starts and stops it (Settings → Automatic backups) and can make it start with your computer. Design and measurements:
[ADR 0007](adr/0007-corruption-guard-and-polling-watcher.md), [benchmarks](benchmarks.md#watcher).

## What it does

1. At start, and every hour while nothing is played, it scans for installed games with saves (the same scan as the app).
2. Every 5 seconds it reads the list of running processes. A process whose executable, or a path in its command
   line, lies inside a game's install folder means the game runs. Proton and Wine games are found by the command line.
3. When the game has been closed for 20 seconds, it backs the game up. Optionally it also backs up while playing
   (every 15, 30 or 60 minutes) and on a schedule (every 6, 12 or 24 hours) for games that are not running.
4. Every backup passes the Corruption Guard. A save that looks damaged is kept but flagged. It is never treated as
   the last good one, the app shows it under Corruption Guard, and a desktop notification is sent (a toast on Windows,
   `notify-send` on Linux). A failed backup is notified too. **Notifications** in Settings turns them off.

While you play, it does nothing on disk unless you asked for backups during play. It reads the process table and
nothing else.

## Files

| File (data folder)   | Written by  | Contents                                                                   |
| -------------------- | ----------- | -------------------------------------------------------------------------- |
| `settings.json`      | the app     | when to back up, guard thresholds; the watcher re-reads it when it changes |
| `watcher.json`       | the watcher | process id, heartbeat, games in play, the last 50 events                   |
| `watcher.lock`       | the watcher | held open while it runs, so only one watcher runs per user                 |
| `logs/watcher-*.log` | the watcher | a week of logs                                                             |

`watcher.json` is written when something happens and every 5 minutes. The app treats the watcher as running while
that process exists and the file is younger than 12 minutes.

## Starting with the computer

- **Windows**: a `SaveVault Watcher` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. No admin
  rights; switching the option off removes it.
- **Linux and the Steam Deck**: a systemd user service, `~/.config/systemd/user/savevault-watcher.service`, enabled
  with `systemctl --user enable --now`. It runs at idle I/O priority. It runs in Desktop Mode and in Game Mode.

## Measuring it

```bash
savevault-watcher --measure 120
```

This polls exactly like the watcher for the given number of seconds, without backing anything up, and prints the CPU
time, the time per poll and the memory.

## Limits

- A game must be detected with its install folder. Custom games without one are backed up on schedule or by hand.
- Toasts on Windows go through the WinRT notification API, called directly. The app id `SaveVault.SaveVault` is
  registered under `HKCU\Software\Classes\AppUserModelId` the first time one is shown, and the uninstaller removes it.
  Focus Assist can hold toasts back; the app's activity list always has the event.
