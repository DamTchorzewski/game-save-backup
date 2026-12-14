# Privacy

SaveVault is local-first: your saves, the catalog and the settings stay on your machine. This page lists every network
call the app makes and what it sends. There is **no telemetry, analytics or crash reporting**, and none is planned to be
on by default.

| Call                                                      | When                               | Sends                                                                                    |
| --------------------------------------------------------- | ---------------------------------- | ---------------------------------------------------------------------------------------- |
| GitHub (raw.githubusercontent.com): the Ludusavi manifest | first use, then at most once a day | an HTTP GET with the last `ETag` and the User-Agent `SaveVault/<version>`; no identifier |

Game detection reads the launchers' files on this machine only (docs/game-detection.md); nothing about your games leaves
it. Calls that come with later milestones are added here in the same pull request (the rclone download, the user's own
cloud remote, the update check).
