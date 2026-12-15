# Contributing to SaveVault

Thank you for helping. This page is the short version; the details live in [docs/](../docs).

## Set up

Requirements: the .NET 10 SDK (see `global.json`), Node 22 and pnpm 11 (only for the commit hooks and Prettier).

```bash
pnpm install          # installs the git hooks (husky, commitlint, lint-staged)
dotnet build          # or open SaveVault.slnx in your IDE
dotnet run --project src/SaveVault.Desktop
```

## Checks

Run before you open a pull request; CI runs the same scripts:

| Command       | Does                                                          |
| ------------- | ------------------------------------------------------------- |
| `pnpm format` | `dotnet format` + Prettier (Markdown, YAML, JSON)             |
| `pnpm lint`   | Release build with warnings as errors (the analyzers)         |
| `pnpm test`   | every test project, including the property tests of the store |
| `pnpm check`  | all of the above, as CI does                                  |

A change to the chunk store (`src/SaveVault.Storage`) needs a test that would fail without it, and a change to the
on-disk format needs a new format version and an update of [docs/storage-format.md](../docs/storage-format.md).

## Branches and commits

- Branch from `develop`: `<type>/<topic>`, for example `feat/heroic-detector` or `fix/proton-path`.
- [Conventional Commits](https://www.conventionalcommits.org) in English, checked by commitlint:
  `feat(detect): find GOG games installed offline`.
- One pull request per piece of work, into `develop`. Fill in the template (What / Why / Checked / Heads-up).
- Architecture decisions are recorded in [docs/adr/](../docs/adr); a change of one is a new record.

Good first issues are labelled [`good first issue`](https://github.com/DamTchorzewski/game-save-backup/labels/good%20first%20issue).
By contributing you agree that your contribution is licensed under the [MIT License](../LICENSE).
