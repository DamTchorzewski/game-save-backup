# SaveVault design

The visual direction of SaveVault, written on 2026-12-15 from the owner's concept (`.scratch/design/concept.jpg`, local
only). The concept is the target: a gamer-grade but trustworthy vault, near-black with an acid-lime signature, where a
game's save history reads like a Git graph. Bring every view (library, game, version tree, guard, sync, storage,
settings, first run) to this level, and make it work with a gamepad on the Steam Deck (1280 × 800).

## What to take from the concept

- **Rail + library + detail**: an icon rail (Library, Version tree, Sync, Corruption Guard, Storage, Settings), a
  searchable game list with cover art, platform, size and cloud state, and the game detail.
- **Game hero**: cover/hero art with a dark gradient, title, chips (platform, deduplicated, guard active) and four stats
  (last backup, snapshots, deduplicated footprint with % saved, integrity).
- **Branching save timeline**: snapshots as nodes on a vertical graph, the active one highlighted, forks for profiles
  ("Modded"), each row with time, size, short hash and actions (Restore, quick actions).
- **Side cards**: Corruption Guard honeycomb (one cell per verified snapshot), deduplication ring (raw vs stored), cloud
  destinations with an encryption badge.
- Top bar: status pills (games monitored, cloud synced), global search, one lime primary action.

## How the library looks now (2026-12-16)

- The rail has a label under each icon (Library, Storage, Guard, Settings).
- Game rows are cards with a 60 px cover, the source and last backup, the size of the latest snapshot and a cloud mark.
- The game page opens with a header (title, status, Art, Restore, Back up now); the hero holds the chips (with
  "Guard on" once the latest snapshot is checked) and the four numbers, split by hairlines.
- The Corruption Guard card draws one hexagon per snapshot in the history, flagged ones in amber, above its verdict.
- The Deck layout keeps the same order with smaller hero numbers.

## The second pass (2026-12-17)

[docs/concept-review.md](docs/concept-review.md) lists what differed from the desktop and phone concepts and what was
done about it.

- A top bar spans the window: logo, name and version, pills (games, cloud, watcher), search and **Back up all**.
- The rail: Library, Version tree, Sync matrix, Guard, Storage, and Settings at the bottom (Ctrl+1…6, LB/RB).
- The timeline is drawn as a version tree (`Controls/TreeGutter`): a lane per profile in lime, cyan, green and muted,
  forks as curves, the latest node with a halo.
- The Sync matrix: a column per place of the cloud copy, a cell per game with its state (synced, waiting, failed).
- Below 720 px the window is the phone layout: a compact header with a status pill, one screen per tab (Library as
  cards, Timeline, Guard with the honeycomb and the dedup ring, Cloud per place, Settings) and a bottom tab bar with
  44 px targets. It is the same app, not a separate mobile app.

## The third pass (2026-12-17)

The owner found the app still far from the concepts; this pass follows them screen by screen (the "Third pass" table in
[docs/concept-review.md](docs/concept-review.md)).

- **Density**: 13 px body text, 14 px card padding, 32 px buttons, 30 px small and 24 px tiny buttons in the desktop
  window. Hit targets stay 48 px in the Deck layout and 44 px in the phone layout.
- **Library column**: a search box and a filter button (All, Installed, Backed up, Look for games again); one bordered
  card per game with its cover, source, size, a status dot (green backed up, amber not yet, red damaged) and "✓ Cloud".
  The chosen card has a lime border and glow. The rail reads "Library (N)".
- **Game header**: "<game> - Active Session" and small outlined actions: Time Travel / Restore, New Snapshot, Fork
  State, Sync Matrix, and a ⋯ menu with Change art and Rescan. "Back up all" in the top bar is the primary action.
- **Hero**: a lime-edged band 164 px high, the title in white, chips under it, four numbers split by hairlines; the art
  fades in from the right.
- **Timeline** (`VersionTree`, `TreeGutter`): the line of the profile on disk runs down the left; every other profile is
  an "(Alternate Fork)" node with its snapshots indented under it, hung where it left the line. Rows are compact cards:
  "Snapshot #N • name", then age, a chip (Active State, Synced, Safety, Suspicious), size and hash. The newest row has
  Restore; the others a Quick Actions menu (Restore, Fork from here). The panel's Quick Actions menu holds the profile
  actions (new, fork, switch, show, rename, snapshots to keep, delete).
- **Side column**: Corruption Guard Matrix (`Honeycomb`: three rows of hexes, unused ones dim), Deduplication Engine
  (ring, Raw, Deduplicated, "−N% Storage Saved"), Cloud Destinations (an Encryption badge, a cloud or storage icon per
  place). The Changes card moved under the timeline.
- **Phone**: "SaveVault vX" with a "N Guarded • Cloud Synced" pill and a small "+ Add" menu (back up every game, look
  for new games); "Search games or saves…"; compact cards with an "Active Session" chip on the open game. The timeline
  screen puts Restore, Snapshot and Fork State inside the hero and the tree right under it. The Guard screen uses the
  same honeycomb and ends the cloud card with "Cloud: Synced (E2E Encrypted)".
- A `Violet` token (`#B59CFF` dark, `#6A3FCB` light) colours the Deduplicated chip.
- **Title bar**: the top bar is the window's title bar. The window draws into it (`ExtendClientAreaToDecorationsHint`,
  64 px); dragging the bar moves the window, the search and "Back up all" stay clickable, and the minimise, maximise
  and close buttons sit at its right end. Avalonia's own title text and full screen button are hidden, since the bar
  already names the app. The phone layout and the first run keep the system title bar.

## What not to copy

- Copyrighted game art in the repository, README or screenshots: the app shows art from the user's own launchers at
  runtime (Steam library cache, SteamGridDB only if the user adds a key); demo screenshots use generated placeholder
  covers and fictional game names.
- "Git" wording in the UI: users see "history", "snapshot", "branch/profile"; the Git analogy stays in the README.
- Numbers that do not add up ("Checkpoint #55, 512 MB" for every row): every value comes from the store.

## Palette: "Vault Lime"

Unique to SaveVault: green-tinted black with acid lime. Defined once in `Themes/Tokens.axaml` as Avalonia resources
(dark and light `ThemeDictionaries`); check contrast (text ≥ 4.5:1, UI ≥ 3:1). Lime text on lime fills is never used:
the primary button is lime with near-black text.

| Token           | Dark      | Light     | Use                                |
| --------------- | --------- | --------- | ---------------------------------- |
| `Bg`            | `#090C0A` | `#F5F7F3` | window                             |
| `Surface`       | `#101511` | `#FFFFFF` | panels                             |
| `SurfaceRaised` | `#161D18` | `#EDF1EA` | cards, selected row                |
| `Border`        | `#233026` | `#D6DED2` | hairlines                          |
| `Text`          | `#E8F0E9` | `#0D140F` | body                               |
| `TextMuted`     | `#93A396` | `#4F5E52` | labels                             |
| `Primary`       | `#C6F432` | `#4F7A00` | primary action, active node, focus |
| `OnPrimary`     | `#0B0F05` | `#FFFFFF` | text on primary                    |
| `Info`          | `#5CC8FF` | `#0B6FA8` | cloud, sync                        |
| `Violet`        | `#B59CFF` | `#6A3FCB` | the Deduplicated chip              |
| `Success`       | `#3BE38E` | `#0E7A45` | verified, synced                   |
| `Warning`       | `#FFC247` | `#9A5B00` | guard: suspicious                  |
| `Danger`        | `#FF5D5D` | `#B42318` | guard: blocked, restore conflicts  |

## Type, space, shape

- **Inter** (UI) and **JetBrains Mono** (hashes, sizes), embedded as Avalonia font resources; the title in the hero may
  use **Space Grotesk**. JetBrains Mono 2.304 (Regular, Medium, SemiBold) and Space Grotesk 2.0.0 (Medium, Bold) are
  in `src/SaveVault.Desktop/Assets/Fonts`, each with its `OFL.txt`; they come from the official GitHub releases.
- 4 px grid; radius 6 / 12 / 16; focus visuals thick (2 px lime) for gamepad and keyboard; hit targets ≥ 32 px in the
  desktop window, ≥ 48 px in the Deck layout and ≥ 44 px in the phone layout.
- Motion: Avalonia transitions 150–200 ms; timeline nodes ease in; no motion while a game is running.

## Libraries

Avalonia + **FluentAvalonia** as the control base restyled with these tokens (or **ShadUI**/SukiUI if they fit better:
decide in an ADR before finishing M3); **CommunityToolkit.Mvvm**; **Lucide.Avalonia** (or Material.Icons.Avalonia) icons;
**LiveCharts2** (SkiaSharp) for the dedup ring and storage charts; the version graph as an own `Control` drawn with
Skia (virtualised); `Avalonia.Xaml.Behaviors` for interactions; gamepad navigation through XY focus and an input layer
for SDL2 controllers on Linux.

## Views to bring to this level

First run (detect launchers, choose vault location, set passphrase), Library (concept), Game detail and history (concept),
Restore dialog with diff and safety snapshot notice, Profiles, Corruption Guard (events and rules), Sync (destinations
via rclone, status), Storage (dedup, prune), Settings, tray menu; light theme of equal quality; Deck layout.
