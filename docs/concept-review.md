# Concept review

The app on `develop` after the first redesign (2026-12-16, "library and game page in the look of the concept") compared
with the owner's two concept images: the desktop concept (one window: rail, library, game page with a branching
timeline and side cards) and the phone concept (three phone screens: Game Library Hub, Branching Timeline, Corruption
Guard & Storage, with a bottom tab bar Library / Timeline / Guard / Cloud / Settings). Written 2026-12-17 before the
second pass; the last column says what the pass does.

The concept's game names, cover art, version number ("v1.2.4"), checkpoint names and numbers are illustrations. The app
keeps the name SaveVault, its real version, fictional demo games with generated covers, and numbers from the store.

## Desktop

| Area          | Concept                                                                                                                                                               | App before this pass                                                               | This pass                                                                                                                                       |
| ------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------- |
| Rail          | Library (with the game count), Version Tree, Sync Matrix, Corruption Guard, Storage Hub; Settings at the foot                                                         | Library, Storage, Guard; Settings at the foot; no counts                           | Library (count), Version tree, Sync matrix, Guard, Storage, Settings                                                                            |
| Top bar       | Logo, name and version on the left; pills "games monitored · guarded" and "Cloud: synced (E2E encrypted)"; search on the right; lime "Register Game"                  | Search on the left; pills "games · backed up" and "Watcher on"; lime "Back up all" | Logo, name and version first; a guard pill and a cloud pill with the real state; search; "Back up all" stays the one primary action (see below) |
| Library list  | Cards with cover, platform, size, a green dot and "Cloud"; a search box and a filter button above                                                                     | Cards with cover, source, last backup, size and a cloud mark; filter chips         | Unchanged, already matches                                                                                                                      |
| Page header   | Title and four actions: Time Travel / Restore, New Snapshot, Fork State, Sync Matrix                                                                                  | Title, status, Art…, Restore…, Back up now                                         | Art…, Restore…, Fork…, Sync matrix, Back up now                                                                                                 |
| Hero          | Art with a dark gradient, chips (platform, deduplicated, guard active), four numbers                                                                                  | Same                                                                               | Unchanged                                                                                                                                       |
| Timeline      | One vertical graph; forks drawn as branches from the snapshot they started at, a fork header ("Alternate Fork") with its own nodes; restore per row                   | One straight line; profiles are chips that filter the list, a chip per row         | Drawn version tree: one lane per profile, a curve from the snapshot a profile forked from, a fork header row, lane colours; chips still filter  |
| Fork          | "Fork State" starts a line from any snapshot                                                                                                                          | A new profile only from the save on disk                                           | "Fork from here" on any trusted snapshot: a new profile that starts at it, the save on disk untouched                                           |
| Side cards    | Corruption Guard Matrix (honeycomb, real-time integrity bar), Deduplication Engine (ring, raw / deduplicated), Cloud Destinations (several, with an encryption badge) | Deduplication ring, changes, guard honeycomb, one cloud card                       | Guard card gets the integrity bar; the cloud card lists every destination with its state and the E2E badge                                      |
| Sync matrix   | A page (rail + header button)                                                                                                                                         | None                                                                               | New page: games × destinations, each cell synced / waiting / failed / never, sync one or all                                                    |
| Cloud         | Local NAS, S3, Google Drive at once                                                                                                                                   | One folder or rclone remote                                                        | Several destinations at once, all holding the same encrypted vault                                                                              |
| Colours, type | Green-black, acid lime, teal for sync, Inter / mono                                                                                                                   | "Vault Lime" tokens, Inter, JetBrains Mono, Space Grotesk                          | Unchanged; lanes use Primary, Info, Success and Warning                                                                                         |

"Register Game" stays out: games come from launcher detection and `custom-games.yaml` (docs/game-detection.md), and a
form that writes that file is a feature of its own, not part of the three gaps this pass closes. The top bar keeps
"Back up all" as its primary action.

## Phone

SaveVault is a desktop app for Windows, Linux and the Steam Deck: the saves, the vault and the watcher live on the
computer that runs the games. A native Android or iOS app would have no saves to back up and no vault to read (the cloud
copy is end-to-end encrypted chunks, not files), so it is not a target. The phone concept is used as a **compact layout
of the same app**: when the window is 720 px wide or narrower it switches from the rail and columns to phone screens
with a bottom tab bar. That covers a window snapped to a third of an ultrawide screen, a handheld PC held upright, and
Linux phones and tablets that run the AppImage; the window's minimum width drops from 960 px to 360 px for it.

| Screen          | Concept                                                                                                     | This pass                                                                                                                              |
| --------------- | ----------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------- |
| Tab bar         | Library, Timeline, Guard, Cloud, Settings; lime icon and label for the active tab, a bar above it           | The same five tabs; a controller's LB/RB move between them                                                                             |
| Library hub     | Logo, name, version, pill "guarded · cloud synced", lime "Add"; search with a filter button; big game cards | Header with logo, version and a pill from the store; lime "Back up all"; search and filter; big cards; a tap opens the game's timeline |
| Timeline        | Back arrow, game title, art banner with chips, Restore / Snapshot / Fork State, the drawn tree              | The same, with the same tree control as the desktop                                                                                    |
| Guard & storage | Corruption Guard Matrix, Deduplication Engine ring, Cloud Destinations with "E2E Encryption"                | The same three cards for the vault: every snapshot's verdict, the vault's footprint, every destination                                 |
| Cloud           | Tab only                                                                                                    | The sync matrix as one card per destination with each game's state, Sync now                                                           |
| Settings        | Tab only                                                                                                    | The settings page in one column                                                                                                        |

## Left out, and why

- Register Game / Add: see above.
- The status bar clock, notch and home indicator of the phone mock-ups: the compact layout runs in a window.
- Copyrighted game art and the concept's game names: never in the repository; screenshots use fictional games.

## Third pass (2026-12-17)

After the second pass the owner found the app still far from the concepts: oversized everywhere, with chips and rows
the concepts do not have. This pass compares each screen side by side with the concepts and follows them closely.

| Area           | Concept                                                                                        | Before                                                         | Now                                                                                                                |
| -------------- | ---------------------------------------------------------------------------------------------- | -------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------ |
| Density        | Small text, tight cards, small outlined buttons                                                | 14 px text, 40 px buttons, a 236 px hero, tall rows            | 13 px text, 32 / 30 / 24 px buttons, a 164 px hero, compact rows                                                   |
| Rail, top bar  | "Library (24)", Version Tree, Sync Matrix, Corruption Guard, Storage Hub; outlined logo        | "Library", short labels; logo in a lime tile                   | The concept's labels with the real game count; outlined logo; pills "N Games Monitored • N% Guarded" and the cloud |
| Library        | "Search…" with a filter button; bordered cards with a status dot, size and "✓ Cloud"           | A "Library" heading and All / Installed / Backed up chips      | Search and a filter menu; bordered cards; the chosen one lime with a glow                                          |
| Page header    | "<game> - Active Session"; Time Travel / Restore, New Snapshot, Fork State, Sync Matrix        | Big Back up now and Art… buttons                               | The concept's title and four small actions; Change art and Rescan in a ⋯ menu                                      |
| Hero           | White title, chips under it, four numbers split by hairlines, art fading in on the right       | Uppercase pink title, taller                                   | As in the concept                                                                                                  |
| Timeline       | "Branching Save Timeline" with Quick Actions; compact cards; a fork as a nested group          | Profile chips and buttons in the panel; full-width rows; lanes | As in the concept; profile actions in the Quick Actions menu; each row has Restore (newest) or Quick Actions       |
| Side column    | Guard (three rows of hexes), Deduplication Engine, Cloud Destinations with an Encryption badge | A Changes card in the column; one row of hexes                 | The concept's order and cards; Changes moved under the timeline                                                    |
| Phone library  | "SaveVault vX", a pill, a small "+ Add"; "Search games or saves…"; an "Active Session" chip    | A big "Back up" button, big cards                              | As in the concept; "+ Add" backs up every game or looks for new ones                                               |
| Phone timeline | Restore / Snapshot / Fork State inside the hero, then the tree                                 | Buttons under the banner, a panel header with chips            | As in the concept                                                                                                  |
| Phone guard    | Three rows of hexes; the cloud card ends with "Cloud: Synced (E2E Encrypted)"                  | A wrap of hexes                                                | As in the concept; the damaged snapshot shows only when there is one                                               |
| Tab bar        | A thin lime line above the active tab                                                          | A 3 px mark                                                    | A 2 px line, 62 px bar                                                                                             |

Still different on purpose: the top bar's primary action is "Back up all", not "Register Game" (see above); snapshot
names appear only where the user gave one (the demo vault has none); and the numbers come from the store.
