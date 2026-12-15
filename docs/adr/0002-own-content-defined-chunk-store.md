# Keep saves in an own content-defined, deduplicated chunk store

Status: accepted
Date: 2026-12-14

## Context

The promise is "every version of every save, without wasting disk". Save files are usually small (kilobytes to a few
hundred megabytes), change in place between sessions, and are backed up often (after every session, sometimes every
few minutes while playing). A copy per backup grows without bound; a diff against the previous copy breaks on the
first insertion into a file. The store must survive a crash at any point without losing a good save, and its files
must be safe to upload as opaque objects (ADR for encryption comes with M5).

## Decision

An own store in `SaveVault.Storage`, format documented in [storage-format.md](../storage-format.md) and versioned:

- **Content-defined chunking** with FastCDC (normalized chunking, gear hash), so an insertion only changes the chunks
  around it.
- Chunks addressed by **BLAKE3** (fast, 256-bit, tree hash) and compressed with **Zstandard**.
- Chunks packed into immutable **pack files** written atomically (temporary file, flush, rename); an index maps chunk
  ids to packs; a **snapshot** is a list of files, each a list of chunk ids. Pack and snapshot names are the hash of
  their content, so a file is either complete and correct or detectably wrong.
- Writes are append-only: a snapshot is written last, after every chunk it references is durable. Pruning writes the
  new index before deleting anything.

## Consequences

- 100 snapshots of a campaign cost little more than one; measured on fixtures in `docs/benchmarks.md`.
- The catalog (SQLite) is a cache that can be rebuilt from the store; the store is the source of truth.
- A format change is a breaking change (a new major version after 1.0).

## Alternatives considered

- **restic / borg / kopia as the engine**: proven, but external binaries with their own repository lock, CLI parsing
  and passphrase flow; no per-game snapshot model; borg has no Windows build.
- **Git (libgit2)**: snapshots as commits are natural, but large binary saves bloat it without LFS, and garbage
  collection and packing are slow and memory hungry on binary data.
- **Fixed-size blocks**: simple, but one inserted byte shifts every later block and kills deduplication.
- **Copy per backup with hard links for unchanged files**: no dedup inside a changed file, and hard links do not
  survive a copy to the cloud.
