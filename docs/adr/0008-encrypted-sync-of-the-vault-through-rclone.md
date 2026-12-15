# Encrypted file-level sync of the vault, through rclone

Status: accepted
Date: 2026-12-15

## Context

M5 adds the cloud ([plan.md](../plan.md)). The requirements:

- the cloud only ever sees ciphertext;
- any storage the user already has works (a NAS, Google Drive, OneDrive, Dropbox, S3);
- a second machine (a Steam Deck) can get the saves;
- a damaged save never replaces the last good one in the cloud;
- nothing is lost when two machines sync in any order.

## Decision

### What is encrypted

- The local vault stays plain; files are encrypted on the way out. The same packs, index files and snapshots go up,
  each sealed whole with **AES-256-GCM** (.NET's `AesGcm`) under a random 96-bit nonce. The file's cloud path is
  authenticated data, so a swapped or renamed file is refused.
- After decryption, a downloaded file must still hash to its name (content ids, [storage-format.md](../storage-format.md)).
- File names in the cloud are the content ids: hashes of the plaintext. They reveal how many files there are and their
  sizes, nothing of their content, game names or paths. Those are inside the encrypted snapshots.
- One random 256-bit **vault key** encrypts everything. `keys.json`, the one plain file in the cloud, holds it wrapped
  twice:
  - with a key derived from the passphrase by **Argon2id**: 64 MiB, 3 passes, a random salt. The cost is stored, so it
    can rise later.
  - with a random **recovery key**, shown once as 52 base32 characters.

  Changing the passphrase rewrites `keys.json` only.

- Argon2id comes from **NSec** (libsodium), since .NET has none. AES-GCM is built in.
- On each machine the vault key is kept so that automatic syncs need no passphrase:
  - Windows: DPAPI for the current user.
  - Linux: a file only the owner can read, as with ssh keys. Game Mode on the Deck has no keyring to ask.

### How it syncs

- **A union of immutable files.** Packs, index files and snapshots never change once written, and their names are
  their hashes. So a sync is: download what the other side has and this one lacks, upload the reverse. Two machines
  that back up in parallel simply both keep both snapshots; there are no conflicts to resolve.
  - The order is packs, then index files, then snapshots, so a snapshot never arrives before its data.
  - A per-cloud state file lists what was in sync last time. A file in that list and now missing on one side was
    deleted there by a prune. The deletion is followed for snapshots only. A pack or index file gone from the cloud
    is uploaded again, because a newer snapshot on this machine may still need it. Prune then frees it where it is
    really unused.
  - If the cloud loses the config it had (a wrong or emptied folder, an expired login), sync stops before changing
    anything.
- **Mutable files** (`guard/accepted`) are merged as sets of lines.
- **Corruption Guard.** A snapshot's verdict is inside the snapshot, so a flagged snapshot reaches the cloud flagged.
  Every machine computes "last good" from the verdicts, so a flagged snapshot is never the last good one anywhere.
  It is uploaded rather than held back, because it may be the only copy of the latest play session.
- **Transport.** The `IRemoteStore` port has two adapters:
  - a **folder**, for a second disk, a NAS share or a folder another client syncs;
  - **rclone**, run as `rclone rcd` on a random loopback port with a random login, for the length of a sync. It uses
    the user's own rclone config, so every rclone backend works as the user set it up.
- **The rclone binary** (pinned 1.76.1) is downloaded from rclone.org on first use. Its SHA-256 must match the sums
  published with that release, which are compiled into SaveVault (`RcloneTool`). A new rclone comes with a SaveVault
  release, never on its own. CI downloads it and syncs through it to a local folder, which also checks the pinned sum.

## Consequences

- No new storage format: the cloud holds the vault's files, sealed. Recovery is possible with the recovery key and any
  copy of the cloud folder.
- The cloud learns the number and sizes of packs and when they change. Padding packs is a later option.
- A forgotten passphrase and a lost recovery key mean the cloud copy cannot be read; the app says so when both are
  set up.
- Sync holds the vault lock for its duration. A backup that starts meanwhile waits, for up to two minutes for the
  sync's own open.
- Many small uploads go one by one through rcd. Packs are large (about 16 MiB), so a first sync is dominated by bytes,
  not calls.
