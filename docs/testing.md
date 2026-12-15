# Testing

How the tests are organised and run. The scripts are in the root `package.json`; CI runs them on Linux
([workflows](../.github/workflows)).

| Project                          | Covers                                                                          |
| -------------------------------- | ------------------------------------------------------------------------------- |
| `SaveVault.Domain.Tests`         | entities and value objects                                                      |
| `SaveVault.Application.Tests`    | use cases against fakes of the ports (NSubstitute)                              |
| `SaveVault.Storage.Tests`        | the chunk store: unit tests, FsCheck property tests, crash and corruption tests |
| `SaveVault.Cli.Tests`            | `savevault-cli` end to end in a temp folder                                     |
| `SaveVault.Infrastructure.Tests` | adapters against fixtures (launcher files, manifest samples, a temp directory)  |
| `SaveVault.Desktop.Tests`        | view models and the real window headless (Avalonia.Headless), token contrast    |
| `SaveVault.Architecture.Tests`   | the dependency rule (NetArchTest)                                               |

- xUnit v3 on Microsoft.Testing.Platform (`global.json` selects it for `dotnet test`); plain `Assert`.
- No network, no clock, no randomness without a seed: they are ports or injected.
- A bug fix comes with the test that would have caught it.

```bash
pnpm test                                         # every project, Release
dotnet test --project tests/SaveVault.Storage.Tests   # one project
```

## The chunk store

The store is where a bug loses saves, so its tests go further than examples:

| Test class           | Proves                                                                                                                                                                                                                             |
| -------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `FastCdcTests`       | chunks join back to the input; sizes within limits; stream reads cut like in-memory reads; an insertion changes only nearby chunks; the gear table is fixed                                                                        |
| `VaultPropertyTests` | any folder restores byte for byte; restoring over any other folder gives exactly the snapshot; after any random sequence of writes, backups, forgets and prunes every remaining snapshot restores and `check --read-data` is clean |
| `CrashTests`         | the process is stopped at **every** write point of a backup, a restore and a prune (the `FaultInjector` throws there); after reopening, earlier snapshots restore exactly and the live save is either untouched or fully restored  |
| `CorruptionTests`    | a flipped byte, a tampered snapshot, a lost or damaged index, paths that escape the target folder                                                                                                                                  |
| `PruneTests`         | space is freed; 100 versions of a slowly changing save cost little more than one                                                                                                                                                   |

Throughput and deduplication ratios: [benchmarks.md](benchmarks.md).

## The desktop app

`SaveVault.Desktop.Tests` starts the real `App` (styles, tokens, templates) on Avalonia's headless platform, drawn with
Skia. The tests open the window over a real vault in a temp folder filled with fictional games, then press keys and
check the view models: the first run, the library, arrow keys and search, Ctrl+B, the theme switch, restore with its
preview and safety snapshot, the storage page, the Corruption Guard page and the watcher's alerts and settings. `TokenContrastTests` checks the palette's contrast in both themes.

The same tests render the library, storage, settings and first run at 1280 × 800 in both themes. To refresh the
screenshots in `docs/images/screenshots`:

```bash
SAVEVAULT_SCREENSHOTS=1 dotnet test --project tests/SaveVault.Desktop.Tests -c Release
```

Avalonia.Headless.XUnit 12.2 is built against xUnit v3 3.2, so this one project pins `xunit.v3.mtp-v2` to 3.2.2.
