# Privacy

SaveVault is local-first: your saves, the catalog and the settings stay on your machine. This page lists every network
call the app makes and what it sends. There is **no telemetry, analytics or crash reporting**, and none is planned to be
on by default.

| Call                                                      | When                                        | Sends                                                                                    |
| --------------------------------------------------------- | ------------------------------------------- | ---------------------------------------------------------------------------------------- |
| GitHub (raw.githubusercontent.com): the Ludusavi manifest | first use, then at most once a day          | an HTTP GET with the last `ETag` and the User-Agent `SaveVault/<version>`; no identifier |
| downloads.rclone.org: the rclone 1.76.1 zip               | once, when an rclone remote is first chosen | an HTTP GET for the file; checked against its pinned SHA-256 before use                  |
| your own cloud, through rclone or a folder                | after backups, when you set up cloud sync   | your vault, each file encrypted with your key (docs/cloud-sync.md); nothing else         |

Game detection reads the launchers' files on this machine only (docs/game-detection.md); nothing about your games leaves
it. Cloud sync sends only to the place you chose, only after you set it up, and only ciphertext: the cloud learns how
many files there are and their sizes, not what they hold. rclone runs on 127.0.0.1 with a random login for the length of
a sync.

The installers (Velopack, [ADR 0010](adr/0010-velopack-installers-without-an-update-check.md)) add no network call:
there is no automatic update check. A new version is installed by downloading it from the Releases page. A call added
later is listed here in the same pull request.
