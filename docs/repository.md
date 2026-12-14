# Repository settings

What is set by hand on GitHub for `DamTchorzewski/game-save-backup`: the About box, the topics and the settings of
`reops/standards/github-settings.md` plus `open-source.md`. A setting cannot live in the repository's files, so this
is the owner's checklist; tick a line when it is done. Status as of 2026-12-14.

## About

| Field       | Value                                                                                                                                                       |
| ----------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Description | `Cross-platform game save manager with Git-like deduplicated versioning, corruption guard, and E2E encrypted cloud sync.`                                   |
| Website     | the documentation (`https://github.com/DamTchorzewski/game-save-backup/tree/main/docs`) until a site exists                                                 |
| Topics      | `csharp`, `dotnet`, `avalonia`, `gaming`, `save-manager`, `backup`, `steam-deck`, `windows`, `linux`, `rclone`, `sqlite`, `cross-platform`, `deduplication` |
| Show        | Releases and Packages on, Deployments off                                                                                                                   |

The description was set when the repository was created (`gh repo create --description`). The rest in one command:

```bash
gh repo edit DamTchorzewski/game-save-backup \
  --homepage "https://github.com/DamTchorzewski/game-save-backup/tree/main/docs" \
  --add-topic csharp,dotnet,avalonia,gaming,save-manager,backup,steam-deck,windows,linux,rclone,sqlite,cross-platform,deduplication
```

## Visibility

**Private** until the launch checklist of `open-source.md` is complete ([status.md](status.md)). Then: Settings →
General → Danger Zone → Change visibility → Public, and add the repository to the `DamTchorzewski` profile README.

## Checklist (owner)

- [ ] **1. Pull requests**: Settings → General → Pull Requests: _Allow merge commits_ (message: "Pull request title and
      description") and _Allow rebase merging_ on, _Allow squash merging_ off, _Automatically delete head branches_ off.
- [ ] **2. Rulesets** (solo profile), Settings → Rules → Rulesets → New branch ruleset, Enforcement _Active_:
  - `Protect history`: branches `main`, `develop`; _Restrict deletions_, _Block force pushes_; no bypass.
  - `Protect main`: branch `main`; _Require a pull request_ (0 approvals, dismiss stale approvals, conversations
    resolved, allowed merge methods: **Merge**), _Require status checks_: `CI / Format, lint, tests` (as it is named
    when called from Build) and `Format, lint, tests` (on the pull request); bypass: Repository admin, _pull requests
    only_.
  - `Protect develop`: branch `develop`; _Require a pull request_ (0 approvals, merge method **Rebase**), _Require
    status checks_ `Format, lint, tests`, _Require branches to be up to date_; bypass: Repository admin, _always_.
  - Verify: `gh api repos/DamTchorzewski/game-save-backup/rules/branches/main` and `.../develop` list the rules.
- [ ] **3. Environments**: none needed (nothing is deployed; releases use the built-in `GITHUB_TOKEN`).
- [ ] **4. Actions**: Settings → Actions → General: _Require approval for all outside collaborators_; _Workflow
      permissions_: _Read repository contents and packages permissions_.
- [ ] **5. Default branch** `main` (already the default: the first push).
- [ ] **6. Code security**: Dependabot alerts, Dependabot security updates, Secret scanning, Push protection (what the
      Free plan offers on a private repository); at the launch also **Private vulnerability reporting** and **CodeQL
      default setup** (C#, GitHub Actions).
- [ ] **7. Pull request creation**: private → _Collaborators only_
      (`gh api -X PATCH repos/DamTchorzewski/game-save-backup -f pull_request_creation_policy=collaborators_only`); public →
      _All users_, and fork pull requests from first-time contributors need approval to run workflows.
- [ ] **Features**: Issues on, **Discussions on** at the launch (categories Announcements, Q&A, Ideas, Show and tell),
      **Wiki off**, Projects off, Sponsorships off.
- [ ] **Labels**: `bug`, `enhancement`, `documentation`, `good first issue`, `help wanted`, `question`, `breaking`,
      `blocker` (the missing ones: `gh label create breaking --color B60205 --description "Breaks a format, flag or setting"`,
      `gh label create blocker --color 000000 --description "Blocks the next release"`).
- [ ] **Social preview** at the launch: Settings → General → Social preview → `docs/images/social-preview.png`
      (1280 × 640).

## Required checks, by name

| Workflow    | Job name on a pull request | Job name when called from Build |
| ----------- | -------------------------- | ------------------------------- |
| `ci.yml`    | `Format, lint, tests`      | `CI / Format, lint, tests`      |
| `build.yml` | n/a                        | `Build (win-x64, linux-x64)`    |

A documentation-only pull request starts no CI (`paths-ignore`); the admin merges it with the bypass.
