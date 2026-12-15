# Privacy

SaveVault is local-first: your saves, the catalog and the settings stay on your machine. This page lists every network
call the app makes and what it sends. There is **no telemetry, analytics or crash reporting**, and none is planned to be
on by default.

| Call                                                      | When                                        | Sends                                                                                    |
| --------------------------------------------------------- | ------------------------------------------- | ---------------------------------------------------------------------------------------- |
| GitHub (raw.githubusercontent.com): the Ludusavi manifest | first use, then at most once a day          | an HTTP GET with the last `ETag` and the User-Agent `SaveVault/<version>`; no identifier |
| downloads.rclone.org: the rclone 1.76.1 zip               | once, when an rclone remote is first chosen | an HTTP GET for the file; checked against its pinned SHA-256 before use                  |
| your own cloud, through rclone or a folder                | after backups, when you set up cloud sync   | your vault, each file encrypted with your key (docs/cloud-sync.md); nothing else         |
| cdn.cloudflare.steamstatic.com: a game's cover art        | only with "Download cover art" on           | an HTTP GET for the Steam app id's images; no identifier of yours                        |
| the art URLs Heroic stored for a game                     | only with "Download cover art" on           | an HTTP GET to the store's image server Heroic recorded (Epic, GOG, Amazon)              |
| www.steamgriddb.com: art for games Steam does not know    | only with "Download cover art" on and a key | the game's Steam id or title, with your own API key; nothing else                        |

Game detection reads the launchers' files on this machine only (docs/game-detection.md); nothing about your games leaves
it. Cloud sync sends only to the place you chose, only after you set it up, and only ciphertext: the cloud learns how
many files there are and their sizes, not what they hold. rclone runs on 127.0.0.1 with a random login for the length of
a sync.

The installers (Velopack, [ADR 0010](adr/0010-velopack-installers-without-an-update-check.md)) add no network call:
there is no automatic update check. A new version is installed by downloading it from the Releases page. A call added
later is listed here in the same pull request.

Cover art comes first from the launchers' own caches on this machine (docs/game-art.md). "Download cover art" is
asked in the first run and can be changed in Settings; with it off, no art request leaves the machine. A missing image
is asked for again after 7 days at most. Art stays in the cache folder and is never synced or backed up. The
SteamGridDB key is stored protected for your user account (DPAPI on Windows, a file only you can read on Linux), never
in settings.json.
