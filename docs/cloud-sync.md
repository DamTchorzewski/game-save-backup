# Cloud sync

SaveVault can keep an encrypted copy of the vault somewhere else and sync it after backups: on another disk, on a NAS,
or in a cloud drive through [rclone](https://rclone.org). Another computer or a Steam Deck that knows the passphrase
gets every snapshot. Design: [ADR 0008](adr/0008-encrypted-sync-of-the-vault-through-rclone.md).

## Setting it up

In the app: **Settings → Encrypted cloud sync → Set up**.

1. **Where.** Pick one of:
   - **A folder**: another disk, a NAS share, or a folder that the OneDrive or Dropbox app already syncs.
   - **A cloud drive through rclone**: choose one of your rclone remotes and a folder on it (default `SaveVault`).
     SaveVault downloads rclone 1.76.1 the first time and checks it against its published checksum. To add a remote
     (Google Drive, OneDrive, Dropbox, S3, B2, WebDAV, SFTP…), run `rclone config` once. The browser opens to sign in.
2. **Passphrase.** At least 10 characters; a few unrelated words are strong and easy to type. If the place already
   holds a SaveVault cloud copy, you unlock it instead, with its passphrase or its recovery key.
3. **Recovery key.** Shown once. Write it down or keep it in a password manager. It unlocks the cloud copy if the
   passphrase is forgotten.
4. The first sync runs.

From a terminal:

```bash
export SAVEVAULT_PASSPHRASE='…'                  # or type it on standard input
savevault-cli cloud setup /mnt/nas/SaveVault     # a folder
savevault-cli cloud setup --rclone gdrive:SaveVault
savevault-cli cloud sync
savevault-cli cloud status
```

## What is synced, and when

- After every backup, by the app or by the watcher, unless **Sync after every backup** is off. **Sync now** syncs at
  once. A failed sync is retried every 15 minutes while no game runs.
- Everything in the vault: every snapshot of every game, the data they need, and the snapshots you marked as good.
- Two computers can back up at the same time. Each keeps both sets of snapshots, so nothing conflicts.
- Pruning old snapshots on one computer removes them from the cloud and then from the other computers.
- A snapshot the Corruption Guard flagged is synced still flagged, and never counts as the last good one on any
  machine.

## What the cloud sees

| Visible                              | Not visible                                     |
| ------------------------------------ | ----------------------------------------------- |
| how many files and their sizes       | file contents, game names, paths, file names    |
| when files are added or removed      | the passphrase, the recovery key, the vault key |
| `keys.json` (the key, wrapped twice) | anything from a file without the key            |

Each file is sealed with AES-256-GCM. The key is unlocked from the passphrase by Argon2id (64 MiB, 3 passes). A file
changed, swapped or replaced in the cloud is refused, and nothing is written locally.

## Turning it off

**Settings → Turn off**, or `savevault-cli cloud disconnect`. This computer stops syncing and forgets the key; the
cloud copy stays, and any computer with the passphrase can still open it. To delete the cloud copy, delete its folder.

## If something goes wrong

- **"no longer holds the vault synced before"**: the folder or remote now points somewhere else, or was emptied.
  Nothing was changed. Check the path; to start over, turn sync off and set it up again.
- **"does not unlock"**: wrong passphrase. The recovery key works in the same field.
- **The sync failed**: the settings card and the game page show the error. Backups go on locally, and the next sync
  catches up.
