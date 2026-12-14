# Testing

How the tests are organised and run. The scripts are in the root `package.json`; CI runs them on Linux
([workflows](../.github/workflows)).

| Project                          | Covers                                                                         |
| -------------------------------- | ------------------------------------------------------------------------------ |
| `SaveVault.Domain.Tests`         | entities and value objects                                                     |
| `SaveVault.Application.Tests`    | use cases against fakes of the ports (NSubstitute)                             |
| `SaveVault.Storage.Tests`        | the chunk store: unit tests and FsCheck property tests                         |
| `SaveVault.Infrastructure.Tests` | adapters against fixtures (launcher files, manifest samples, a temp directory) |
| `SaveVault.Architecture.Tests`   | the dependency rule (NetArchTest)                                              |

- xUnit v3 on Microsoft.Testing.Platform (`global.json` selects it for `dotnet test`); plain `Assert`.
- No network, no clock, no randomness without a seed: they are ports or injected.
- A bug fix comes with the test that would have caught it.

```bash
pnpm test                                         # every project, Release
dotnet test --project tests/SaveVault.Storage.Tests   # one project
```
