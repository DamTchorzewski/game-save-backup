# Status

What works, what waits and what is missing, milestone by milestone ([plan.md](plan.md)). As of 2026-12-14.

| #   | Milestone                                               | State       |
| --- | ------------------------------------------------------- | ----------- |
| M0  | bootstrap: solution, tooling, CI, community files, ADRs | done        |
| M1  | chunk store                                             | not started |
| M2  | game detection                                          | not started |
| M3  | desktop UI                                              | not started |
| M4  | Corruption Guard, watcher, schedules, tray              | not started |
| M5  | encryption and cloud sync                               | not started |
| M6  | profiles, more launchers                                | not started |
| M7  | installers, README, `v1.0.0`                            | not started |

## Works

- The solution builds on .NET 10 with warnings as errors; the dependency rule is tested.

## Waits for the owner

- GitHub settings from [repository.md](repository.md).
- Testing on a real Steam Deck before `v1.0.0`.
- Switching the repository to public at the launch.
