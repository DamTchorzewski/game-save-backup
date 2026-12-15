# Benchmarks

What the chunk store costs on disk and how fast it is, measured with `benchmarks/SaveVault.Storage.Benchmarks`. The
data is synthetic and seeded, so the stored sizes are reproducible; the speeds depend on the machine. The format is in
[storage-format.md](storage-format.md).

```bash
dotnet run -c Release --project benchmarks/SaveVault.Storage.Benchmarks
```

## Results (2026-12-14)

Machine: AMD Ryzen 9 5900X, 32 GB RAM, Windows 11, NVMe storage space; .NET 10.0, default chunker (4 / 16 / 128 KiB).

| Scenario                                                              | Versions | Data backed up |   Stored |  Ratio |    Backup | Restore (last) |
| --------------------------------------------------------------------- | -------: | -------------: | -------: | -----: | --------: | -------------: |
| RPG campaign: one 2 MiB save, 3 small edits per session               |      100 |      200.0 MiB |  3.4 MiB |  59.5× |  68 MiB/s |       20 MiB/s |
| Open world: 40 MiB of incompressible saves, 1 % rewritten per session |       30 |     1200.0 MiB | 69.0 MiB |  17.4× | 291 MiB/s |      178 MiB/s |
| Many slots: 400 × 4 KiB files, 5 % of them change                     |       50 |       78.1 MiB |  2.0 MiB |  38.3× |  15 MiB/s |        1 MiB/s |
| Growing log: a text journal appended to each session                  |       60 |       10.1 MiB |   16 KiB | 649.9× |  10 MiB/s |       14 MiB/s |

FastCDC alone cuts 1.2–2.1 GiB/s; the average chunk on random data is 18.2 KiB.

## Reading the numbers

- **Ratio** = bytes of all versions as they would be restored ÷ bytes on disk. A hundred versions of the campaign cost
  less than two copies of the save. `PruneTests.Hundred_versions_of_a_slowly_changing_save_cost_little_more_than_one`
  keeps this from regressing (under 12 copies for 100 versions, under a fifth of the save per new version).
- **Backup speed** is dominated by hashing and compression for large files and by opening files for small ones; a
  typical save set (a few MiB) takes well under a second.
- **Restore of many small files** is slow per byte on purpose: every file is flushed to disk before the swap and the
  swap is journaled ([ADR 0004](adr/0004-journaled-restore-transactions.md)); 400 files take about 1.5 s.
- Saves that the game already compresses or encrypts (the open-world row) deduplicate only by the parts that did not
  change; they still gain from versions sharing unchanged regions.

## Game detection

Measured on 2026-12-14 on the same machine with `savevault-cli games` against the live Ludusavi manifest (17.0 MB,
52,542 games, 45,211 path rules), Windows host:

| Step                                                      |   Time |
| --------------------------------------------------------- | -----: |
| parse the manifest (streamed YAML)                        | 1.73 s |
| resolve the rules for this machine (23,187 patterns)      | 0.08 s |
| expand the patterns on disk (folder listings cached)      | 0.21 s |
| whole scan with every launcher, 21 games with saves found |  2.2 s |

Peak memory of the CLI during the scan: 120 MB. Before the folder listings were cached, expanding the patterns took
33 s, because a missing name made the globber list a large folder (Documents, AppData) again for every pattern.

## Watcher

Measured on 2026-12-15 on the same machine with `savevault-watcher --measure 120`: a real process list and the real
game matcher, polling every 5 s, no backups.

| Measure                                 |                         Value |
| --------------------------------------- | ----------------------------: |
| processes read per poll                 |                           481 |
| CPU over 120 s                          |                        344 ms |
| share of the machine (24 logical cores) | 0.012 % (≈ 0.3 % of one core) |
| CPU per poll (average / slowest)        |                 14 ms / 30 ms |
| disk writes while polling               |                          none |
| live managed memory after the scan      |                        < 1 MB |
| private memory of the process           |                         73 MB |

The manifest (tens of MB once parsed) is dropped after each scan; most of the private memory is the .NET runtime
and the native libraries. Windows reads each new process's path once; Linux reads `/proc`, which is in memory.
