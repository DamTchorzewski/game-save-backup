# Installation

Every release on the [Releases page](https://github.com/DamTchorzewski/game-save-backup/releases) has these files.

| File                                       | For                                                                       |
| ------------------------------------------ | ------------------------------------------------------------------------- |
| `SaveVault-<version>-win-x64-Setup.exe`    | Windows 10 and 11: installs for the current user, no administrator needed |
| `SaveVault-<version>-win-x64-portable.zip` | Windows without installing: unzip anywhere and run `SaveVault.exe`        |
| `SaveVault-<version>-linux-x64.AppImage`   | Linux desktops and the Steam Deck                                         |
| `SaveVault-<version>-linux-x64.tar.gz`     | Linux from the terminal: the app, `savevault-cli` and `savevault-watcher` |
| `SHA256SUMS.txt`                           | the checksums of the files above                                          |

Every build is self-contained: no .NET runtime to install.

A release candidate (`v1.0.0-rc.1`) is marked as a pre-release and has the same files. It is built from the commit
that becomes the release, so the app inside reports the release's version (`1.0.0`).

## Check the download

The builds are not code-signed yet ([plan.md](plan.md#risks)). The checksums show that a file is the one the release
workflow built.

```powershell
# Windows (PowerShell)
Get-FileHash .\SaveVault-1.0.0-win-x64-Setup.exe -Algorithm SHA256
```

```bash
# Linux
sha256sum -c SHA256SUMS.txt --ignore-missing
```

## Windows

1. Run `SaveVault-<version>-win-x64-Setup.exe`. SaveVault is installed in `%LOCALAPPDATA%\SaveVault`, and it gets a
   Start menu entry and a desktop shortcut.
2. Windows SmartScreen may say it protected your PC, because the installer is not signed. Choose **More info**, then
   **Run anyway**.
3. In the app's first run, check the games it found and choose where the vault goes.
4. To back up games when they close, turn on the watcher in **Settings → Automatic backups**. Its **Start with my
   computer** option adds it to the user's `Run` key.

**Uninstall** from Settings → Apps. It removes the program, the manifest cache next to it and the watcher's autostart.
Your vault and settings in `%APPDATA%\SaveVault` stay, so a reinstall finds every snapshot. Delete that folder
yourself to remove them.

## Linux

```bash
chmod +x SaveVault-1.0.0-linux-x64.AppImage
./SaveVault-1.0.0-linux-x64.AppImage
```

The AppImage needs FUSE 2 (`libfuse2` on Ubuntu and Debian, `fuse2` on Arch). Without it, run it with
`--appimage-extract-and-run`. The watcher's autostart is a systemd user service ([watcher.md](watcher.md)).

The tar.gz holds the same files unpacked. Use it for the CLI on a machine without a desktop:

```bash
mkdir -p ~/.local/opt/savevault && tar -xzf SaveVault-1.0.0-linux-x64.tar.gz -C ~/.local/opt/savevault
~/.local/opt/savevault/savevault-cli games
```

## Steam Deck

> These steps have not been tried on a Steam Deck yet. The owner tests them on the hardware before `v1.0.0`
> ([status.md](status.md#waits-for-the-owner)).

1. In Desktop Mode, download the AppImage into `~/Applications` (Dolphin or the browser), then open its properties →
   **Permissions** and tick **Is executable**.
2. Run it. SteamOS includes FUSE, and the AppImage runs as it is. It finds Steam games with their Proton prefixes,
   plus Heroic and Lutris games.
3. Turn on the watcher in Settings. The systemd user service keeps it running in Game Mode too, and games are backed up
   when they close.
4. Optional: add the AppImage to Steam (**Add a Non-Steam Game**) to open it from Game Mode. The layout targets
   1280 × 800, and the controller works through Steam Input.

To sync with a PC, set up encrypted cloud sync on both with the same cloud folder and passphrase ([cloud-sync.md](cloud-sync.md)).

## Data

Where SaveVault keeps its settings, vault and cache: [architecture.md](architecture.md#data-locations). Nothing is
sent anywhere unless you set up cloud sync ([privacy.md](privacy.md)).

## Build it yourself

```bash
pnpm install && dotnet tool restore
pnpm build                              # artifacts/publish/<rid>
node scripts/package.mjs --rid win-x64  # on Windows: Setup.exe and the portable zip
node scripts/package.mjs --rid linux-x64 # on Linux: the AppImage and the tar.gz
```
