# Desktop UI: FluentAvalonia restyled with own tokens, own icons and charts

Status: accepted
Date: 2026-12-15

## Context

[DESIGN.md](../../DESIGN.md) sets the look of SaveVault: the "Vault Lime" palette in a dark and a light theme, a rail,
a game hero, a save history drawn as a graph, a deduplication ring, and a layout that works with a gamepad on the Steam
Deck (1280 × 800). It names candidate libraries (FluentAvalonia or ShadUI/SukiUI, Lucide.Avalonia, LiveCharts2) and
asks for the choice to be recorded before M3 is finished. The app runs on Avalonia 12 (ADR 0001).

What the candidates target on 2026-12-15:

| Package                               | Version | Built for   |
| ------------------------------------- | ------- | ----------- |
| FluentAvaloniaUI                      | 3.1.0   | Avalonia 12 |
| ShadUI                                | 0.2.4   | Avalonia 12 |
| Lucide.Avalonia                       | 0.2.35  | Avalonia 11 |
| LiveChartsCore.SkiaSharpView.Avalonia | 2.2.0   | Avalonia 11 |

## Decision

- **FluentAvalonia stays as the control base**, restyled: every colour comes from `Themes/Tokens.axaml` (Sv\* tokens in
  `Dark` and `Light` theme dictionaries), and the Fluent resource keys are mapped onto them, so stock controls and
  dialogs wear the palette. The user's system accent is ignored; the palette is the brand. ShadUI fits Avalonia 12 but
  is 0.x and would replace dialogs and navigation the app already uses.
- **Own icons**: a small stroke icon set (`Themes/Icons.axaml`, 24-unit geometry drawn by `Controls/StrokeIcon`) in the
  style of Lucide. Lucide.Avalonia is built against Avalonia 11; a binary break would surface at run time, not at build.
- **Own charts**: the deduplication ring is `Controls/DedupRing`, a few lines of drawing. LiveCharts2 is built against
  Avalonia 11 and brings SkiaSharp views that the app does not otherwise need. Storage charts that need more than a ring
  reopen this decision.
- **The history graph** is drawn in the list rows (edge, node, halo); branches arrive with profiles (M6) as an own
  control drawn with Skia, as DESIGN.md says.
- **Placeholder covers** (`Controls/GameCover`): a gradient from a hash of the title, a grid and the initials. No game
  art is shipped, in screenshots either; launcher artwork can replace them at run time later.
- **Fonts**: Inter (Avalonia.Fonts.Inter) for the UI; hashes and sizes use a monospace chain (JetBrains Mono, Cascadia
  Mono, Consolas, DejaVu Sans Mono). Embedding JetBrains Mono and Space Grotesk (both OFL) waits for the owner's go to
  download the font files.
- **Contrast is tested**: `TokenContrastTests` reads the shipped `Tokens.axaml` and checks WCAG ratios in both themes
  (text 4.5:1, primary and UI parts 3:1).
- **Keyboard and gamepad**: every action is reachable with Tab, arrows, Enter and shortcuts; focus is a 2 px primary
  ring; hit targets are at least 40 px. On the Steam Deck, Steam Input maps the D-pad to arrow keys. A native SDL2
  controller layer is left for later.

## Consequences

- One file changes the palette; a token that fails contrast fails the build's tests.
- Updating FluentAvalonia may change templates the styles reach into (`PART_ContentPresenter`); the headless tests and
  screenshots show it.
- The icon set grows by hand; each icon is one path on a 24-unit grid.
