# Storage format

The on-disk format of a SaveVault vault, version **1**, as written by `src/SaveVault.Storage`. It is the contract
between versions of SaveVault and the basis of the cloud copy; a change of it is a new format version and, after
`1.0.0`, a new major version of the app. The decision behind the store is
[ADR 0002](adr/0002-own-content-defined-chunk-store.md), the restore transaction is
[ADR 0004](adr/0004-journaled-restore-transactions.md), and the measured numbers are in [benchmarks.md](benchmarks.md).

## Layout

```
<vault>/
  config                    JSON: format, id, creation time, chunker sizes (written once)
  lock                      held open (no sharing) by the one process that uses the vault
  packs/<xx>/<id>           pack files; <xx> = first two hex characters of <id>
  index/<id>                index files: which pack holds which chunk
  snapshots/<id>            snapshot files
  transactions/<guid>.json  journals of restores in progress (normally empty)
```

`<id>` is a **content id**: the BLAKE3-256 hash of the file's own bytes, in lower-case hex (64 characters). A pack,
index or snapshot file whose bytes do not hash to its name is damaged and is never trusted. Files are written
atomically: to `.tmp-<guid>` in the same folder, flushed to disk, then renamed. A leftover `.tmp-*` file is the trace
of an interrupted write and is deleted when the vault is opened.

Integers are little-endian. Every file of the store starts with an 8-byte magic whose last byte is the version:

| File     | Magic (ASCII + bytes) |
| -------- | --------------------- |
| pack     | `SVPACK` `00` `01`    |
| pack end | `SVPEND` `00` `01`    |
| index    | `SVINDX` `00` `01`    |
| snapshot | `SVSNAP` `00` `01`    |

## Chunks

A file is cut into chunks by **FastCDC** with normalized chunking:

- sizes from `config` (default: minimum 4 KiB, average 16 KiB, maximum 128 KiB);
- the gear table is 256 little-endian `u64` values taken from the BLAKE3 extendable output (2048 bytes) of the ASCII
  string `SaveVault FastCDC gear table v1`;
- the rolling hash is `h = (h << 1) + gear[byte]`, starting at the minimum size; up to the average size a cut is made
  where `h & maskHard == 0`, after it where `h & maskEasy == 0`, and at the maximum size at the latest. With
  `b = log2(average)`, `maskHard` is the top `b + 2` bits of a `u64` set and `maskEasy` the top `b − 2` bits.

The chunk id is the BLAKE3-256 hash of the chunk's bytes. The cut points only affect deduplication, never
correctness: a reader needs nothing but the chunk ids in the snapshot.

## Pack files

```
magic "SVPACK\0\1"
blob*                       each chunk, encoded (below), one after another
trailer:
  count        u32
  entry*       count × 45 bytes: id[32] offset u32 length u32 rawLength u32 encoding u8
  bodyLength   u32          bytes of count + entries
  magic "SVPEND\0\1"
```

- `offset` is from the start of the pack file, `length` is the stored size, `rawLength` the chunk's size.
- `encoding`: `0` raw (the chunk as it is), `1` one Zstandard frame (level 3). A chunk is stored raw when
  compression does not make it smaller.
- A pack is closed at about 8 MiB. Packs are immutable; the trailer makes each one self-describing, so the index can
  be rebuilt from the packs alone (`savevault-cli vault repair`).

## Index files

```
magic "SVINDX\0\1"
one Zstandard frame of:
  packCount u32
  pack*     id[32] count u32 entry* (45 bytes each, as in the pack trailer)
```

The vault's index is the union of its index files. A backup adds one index file for the packs it wrote; a prune
replaces them all with one. When two index files name the same chunk, either location is valid.

## Snapshot files

```
magic "SVSNAP\0\1"
one Zstandard frame of UTF-8 JSON:
{
  "version": 1,
  "time": "2026-12-14T17:19:14.123+00:00",
  "host": "DESKTOP-1",
  "parent": "<id>",                      optional: the snapshot this one followed
  "tags": ["safety"],
  "meta": { "game": "hollow-knight" },   caller data, strings only
  "roots": [
    { "name": "saves",
      "files": [
        { "path": "profile/slot1.sav",   relative, '/' separators, no '.', '..' or empty segment
          "size": 30000,
          "modified": "2026-12-14T17:00:00+00:00",
          "hash": "<BLAKE3 of the whole file>",
          "chunks": ["<id>", "<id>"] } ] } ],
  "warnings": ["saves/locked.sav: The process cannot access the file ..."]
}
```

SaveVault's own `meta` keys: `game`, `title`, `reason` (`manual`, `automatic`, `safety`), `profile`, `root.<name>` and
`kind.<name>` (where a root came from: `dir`, `file`, or `reg` for a registry key exported to `registry.reg`, with
`regprefix.<name>` naming its Wine prefix; [registry-saves.md](registry-saves.md)), and the Corruption Guard's `guard`
(`good`, `suspicious`), `guard.findings` (one finding per line: rule, file, message, tab-separated) and `guard.fp` (one
fingerprint per line: size, first 8 bytes in hex, flags, root/path). The flags are `1` or `0` (zero-filled), then
`:format` when the file is of a save format the guard checks whole (`gvas`, `sqlite`, `json`, `xml`, `zip`, `gzip`,
`png`), and `!` when the file is broken in that format. Snapshots the user marked as good are listed, one id per line,
in `guard/accepted` at the top of the vault; `profiles/active`, `profiles/switch.json` and `profiles/retention` hold
this machine's profile state ([profiles.md](profiles.md)). The store's own code never reads those folders.

## The cloud copy

`sync/<cloud vault id>.json` in the vault lists the files that were in sync with that cloud at the end of the last
sync (to tell a prune from a new file). The cloud folder holds:

```
keys.json                     plain JSON: version, id, created, kdf {algorithm, memoryKiB, iterations, salt},
                              passphrase {nonce, cipher, tag}, recovery {nonce, cipher, tag}  (byte arrays in base64)
config, packs/<xx>/<id>, index/<id>, snapshots/<id>, guard/accepted
                              each:  "SVCRYP" 00 01 | nonce (12) | AES-256-GCM ciphertext | tag (16)
                              associated data: the magic and the file's path in the cloud (UTF-8)
```

The vault key is 32 random bytes, wrapped (AES-256-GCM, associated data `savevault/passphrase` or
`savevault/recovery`) with the Argon2id output and with the recovery key. Design: ADR 0008.

A reader ignores unknown properties. A restore refuses any path that is rooted, has a `..` or empty segment, or would
resolve outside its target folder, whatever the snapshot says.

## Writing and deleting, in order

| Operation | Order on disk                                                                                                                                                                                                         | After a crash                                                                                           |
| --------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------- |
| backup    | packs → one index file for them → the snapshot                                                                                                                                                                        | at worst an unindexed pack (an orphan); every snapshot is complete                                      |
| forget    | delete the snapshot file                                                                                                                                                                                              | the snapshot is either there or not                                                                     |
| prune     | new packs (used chunks of half-empty packs) → one new index of everything kept → delete the old index files → delete unused and orphan packs                                                                          | the union of the index files always covers every snapshot                                               |
| restore   | journal `Staging` → staged files written, flushed and verified → journal `Prepared` → swap each target (old file to a backup name, staged file to the target) → journal `Committed` → delete backups → delete journal | `Staging`/`Prepared`: rolled back on the next open, the live files are as before; `Committed`: finished |

A pack is never deleted while it is named in an index file that is still on disk, and a prune never deletes a pack it
keeps, even when an orphan has the same name (same content).

## Restore journal

`transactions/<guid>.json`, JSON written atomically at each state change:

```json
{
  "id": "…",
  "state": "Prepared",
  "entries": [
    {
      "target": "C:\\…\\slot1.sav",
      "staged": "C:\\…\\slot1.sav.svrestore-1a2b3c4d5e6f",
      "backup": "C:\\…\\slot1.sav.svbackup-1a2b3c4d5e6f"
    }
  ]
}
```

`staged` null: the target is deleted. `backup` null: the target did not exist. Staged and backup files sit next to the
target, so every swap is a rename on the same volume. A backup skips files with `.svrestore-` or `.svbackup-` in the
name.

## Locking

One process uses a vault at a time: it holds `lock` open without sharing (`FileShare.None`, an `flock` on Linux). The
OS releases it when the process exits, so a crash leaves no stale lock. The app, the watcher and the CLI open the
vault for one operation and close it.
