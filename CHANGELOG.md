# Changelog

All notable changes to SaveVault. The format follows [Keep a Changelog](https://keepachangelog.com) and the project
uses [Semantic Versioning](https://semver.org).

## [1.0.0] - 2026-12-15

### Features

- **store:** Cut files into content-defined chunks with FastCDC and BLAKE3
- **cli:** Back up, restore and maintain a vault from the terminal
- **games:** Resolve manifest save paths for installed and removed games
- **games:** Detect Steam, Epic, GOG, Heroic and Lutris games and fetch the manifest
- **cli:** List detected games and their save paths
- **saves:** Back up and restore a detected game as one history
- **saves:** Measure what a game's history costs and maintain the vault
- **desktop:** Wear the Vault Lime palette with own icons and controls
- **desktop:** Browse games, their history, restore and the vault
- **guard:** Flag backups that look like damaged saves
- **watcher:** Back up games after they close
- **desktop:** Show the guard, control the watcher, live in the tray
- **storage:** Encrypt vault files and sync them both ways
- **cloud:** Sync through rclone or a folder, from the CLI and the watcher
- **desktop:** Set up encrypted cloud sync and show where it stands
- **saves:** Add profiles with a crash-safe switch
- **games:** Detect Ubisoft Connect, EA app and Xbox games
- **desktop:** Add profile chips and switching on the game page
- **desktop:** Embed JetBrains Mono and Space Grotesk
- **desktop:** Add the app icon and the installer hooks
- **art:** Show launcher cover art, hero images and logos
- **saves:** Back up registry saves and read Xbox app containers
- **guard:** Check known save formats whole
- **profiles:** Rename, delete and keep snapshots per profile
- **cli:** Back up games by title and manage profiles and Xbox containers
- **desktop:** Add the Deck layout, controllers, profile actions and notifications

### Fixes

- **store:** Refuse drive-letter paths in snapshots on every OS
- **storage:** Do not upload an empty merged file
- **desktop:** Ship the icon the Windows toast shows

### Documentation

- Add the plan from bootstrap to v1.0
- Add the MIT license and the community files
- Add the readme, architecture, ADRs 0001-0003 and the repository checklist
- **status:** Mark the bootstrap done
- Document the storage format, the restore transaction and the benchmarks
- Describe game detection and record ADR 0005
- Add the visual direction of the app
- Record the UI stack and mark the desktop app done
- Record the guard and the watcher and mark M4 done
- Record encrypted cloud sync and mark M5 done
- Record profiles, the new launchers and the fonts; mark M6 done
- Add the installation guide and the launch README
- **readme:** Follow the layout of the other open-source apps
- **images:** Redraw the social preview like the other open-source apps
- Document registry saves, Xbox containers, controllers and retention

