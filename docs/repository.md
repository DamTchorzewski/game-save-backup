# Repository settings

What is set by hand on GitHub for `DamTchorzewski/game-save-backup`: the About box, the topics and the settings of
`reops/standards/github-settings.md` plus `open-source.md`. A setting cannot live in the repository's files, so this
is the owner's checklist; tick a line when it is done. Status as of 2026-12-15.

## About

| Field       | Value                                                                                                                                                                                                                          |
| ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Description | `Game save backup for Windows, Linux and Steam Deck with deduplicated version history, corruption guard, profiles and encrypted cloud sync. .NET 10 + Avalonia.`                                                               |
| Website     | the latest release (`https://github.com/DamTchorzewski/game-save-backup/releases/latest`)                                                                                                                                      |
| Topics      | `game-saves`, `save-manager`, `backup`, `gaming`, `steam`, `steam-deck`, `proton`, `linux`, `windows`, `cross-platform`, `deduplication`, `encryption`, `rclone`, `csharp`, `dotnet`, `avalonia`, `local-first`, `open-source` |
| Show        | Releases and Packages on, Deployments off                                                                                                                                                                                      |

Set on 2026-12-15 with:

```bash
gh repo edit DamTchorzewski/game-save-backup \
  --description "Game save backup for Windows, Linux and Steam Deck with deduplicated version history, corruption guard, profiles and encrypted cloud sync. .NET 10 + Avalonia." \
  --homepage "https://github.com/DamTchorzewski/game-save-backup/releases/latest" \
  --add-topic game-saves,save-manager,backup,gaming,steam,steam-deck,proton,linux,windows,cross-platform,deduplication,encryption,rclone,csharp,dotnet,avalonia,local-first,open-source
```

## Visibility

**Private** until the launch checklist of `open-source.md` is complete ([status.md](status.md)). Then: Settings →
General → Danger Zone → Change visibility → Public, and add the repository to the `DamTchorzewski` profile README.

## Checklist (owner)

Applied on 2026-12-15 with the owner's go. Two settings wait for the switch to public: GitHub refuses them on a
private repository.

- [x] **1. Pull requests**: _Allow merge commits_ (message: pull request title and description) and _Allow rebase
      merging_ on, _Allow squash merging_ off, _Automatically delete head branches_ off.
- [x] **2. Rulesets**, Enforcement _Active_:
  - `Protect history`: `main`, `develop`; no deletion, no force push; no bypass.
  - `Protect main`: _Require a pull request_ (merge method **Merge**), required checks; bypass: Repository admin,
    _pull requests only_.
  - `Protect develop`: _Require a pull request_ (merge method **Rebase**), required checks, branches up to date;
    bypass: Repository admin, _always_.
  - Required checks on both: `Format, lint, tests` and `Secrets in the history`. The Windows adapter job runs only
    when its paths change, so it is not required. A renamed CI job means updating the rulesets.
- [x] **3. Environments**: none needed (nothing is deployed; releases use the built-in `GITHUB_TOKEN`).
- [x] **4. Actions**: default workflow permissions read-only.
- [x] **5. Default branch** `main`.
- [x] **6. Code security**: Dependabot alerts and Dependabot security updates on.
- [x] **7. Pull request creation**: _Collaborators only_ while private.
- [x] **Features**: Issues on; Wiki, Projects and Discussions off for now.
- [x] **Labels**: `bug`, `enhancement`, `documentation`, `good first issue`, `help wanted`, `question`, `breaking`,
      `blocker`.

### At the launch (after the switch to public)

- [ ] **Fork pull requests**: approval needed to run workflows for first-time contributors (refused while private).
- [ ] **Secret scanning** and **push protection** (refused while private).
- [ ] **Pull request creation**: _All users_.
- [ ] **Discussions** on (categories Announcements, Q&A, Ideas, Show and tell).
- [ ] **Private vulnerability reporting** and **CodeQL default setup** (C#, GitHub Actions).
- [ ] **Social preview**: Settings → General → Social preview → `docs/images/social-preview.png` (1280 × 640).

## Required checks, by name

| Workflow    | Job name on a pull request | Job name when called from Build |
| ----------- | -------------------------- | ------------------------------- |
| `ci.yml`    | `Format, lint, tests`      | `CI / Format, lint, tests`      |
| `ci.yml`    | `Secrets in the history`   | `CI / Secrets in the history`   |
| `build.yml` | n/a                        | `Build (win-x64, linux-x64)`    |

A documentation-only pull request starts no CI (`paths-ignore`); the admin merges it with the bypass.
