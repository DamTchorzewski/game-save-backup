# Velopack installers, without an update check

Status: accepted
Date: 2026-12-15

## Context

M7 ships SaveVault to people who do not build it: Windows users expect an installer, and Linux and Steam Deck users an
AppImage ([plan.md](../plan.md)). The release must be built by CI from a tag
(the shared `open-source.md` standard), with checksums, and without a code-signing certificate
for now. The privacy promise is that SaveVault makes no network call the user did not set up
([privacy.md](../privacy.md)).

## Decision

- **Velopack** (`vpk` 1.2.161, pinned in `.config/dotnet-tools.json`) packs the self-contained build of `pnpm build`:
  - `Setup.exe`, for one user with no administrator rights, plus a portable zip on Windows;
  - an AppImage on Linux;
  - a tar.gz of the three executables for terminal use.

  `scripts/package.mjs` is the one place that knows how. `release.yml` calls it on a tag, and `build.yml` calls it for
  the AppImage on every push to `develop`.

- **The app runs Velopack's hooks** at start (`VelopackApp.Build().Run()`). Before an uninstall on Windows, the
  watcher's autostart entry is removed.
- **No update check.** Velopack can update from GitHub Releases, but asking for updates is a network call every user
  would make. Updates are manual until an opt-in check is designed and listed in `privacy.md`. The update feed files
  are not attached to releases yet.
- **The vault is outside the install folder.** Velopack owns `%LOCALAPPDATA%\SaveVault`, where only the manifest cache
  lives. Uninstalling removes the program and that cache, never the vault or the settings in `%APPDATA%\SaveVault`.

## Consequences

- Unsigned installers trigger SmartScreen; [installation.md](../installation.md) says what to click, and
  `SHA256SUMS.txt` lets users check the files.
- Windows toast notifications need the app identity an installed app has; that comes after 1.0.
- Turning on updates later is a settings switch plus `UpdateManager` with `GithubSource`, with no change to the
  packaging.

## Alternatives considered

- **MSIX**: needs a signing certificate to install outside the Store, and limits where the watcher may run from.
- **Inno Setup or WiX**: Windows-only scripts, a second tool for Linux, and no shared code path.
- **Flatpak**: a better Linux citizen, but its sandbox would need wide file permissions to read launcher folders and
  Proton prefixes, which defeats the sandbox. It may come after 1.0 through Flathub.
