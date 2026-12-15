# Download the Ludusavi manifest at run time instead of shipping it

Status: accepted
Date: 2026-12-14

## Context

Where a game keeps its saves is the hardest data to collect. The community
[Ludusavi manifest](https://github.com/mtkennerly/ludusavi-manifest) covers tens of thousands of games: it is compiled
from [PCGamingWiki](https://www.pcgamingwiki.com) and the Steam API. The repository's code is MIT; the data comes from
PCGamingWiki, whose content is published under its own Creative Commons licence (attribution, non-commercial,
share-alike, per PCGamingWiki's copyright page; to be re-checked by the owner before the launch because the site refuses
scripted requests). Bundling the data in an MIT repository or binary would mix licences.

## Decision

- SaveVault **never ships the manifest**, neither in the repository nor in a build. On first use, and then at most once
  a day, it downloads the primary manifest from the URL the manifest's README names
  (`https://raw.githubusercontent.com/mtkennerly/ludusavi-manifest/refs/heads/data/data/manifest.yaml`), with
  `If-None-Match` and the stored `ETag`, and caches it in the user's data folder.
- The UI (About and the first-run screen) and the README credit the Ludusavi manifest and PCGamingWiki, with links.
- Without a manifest (offline first start) SaveVault still works for custom games and for launchers' own save paths.
- The parser follows the manifest's `schema.yaml` (not the strict schema), so new fields do not break older versions.
- Tests use a small hand-written fixture in the manifest's format, not a copy of the real data.

## Consequences

- One network call to GitHub per day at most, listed in [privacy.md](../privacy.md).
- SaveVault benefits from every PCGamingWiki edit without a release.

## Alternatives considered

- **Bundle a snapshot of the manifest**: licence mixing, stale data, 17 MB more in every download.
- **Own database of save locations**: years of community work to redo.
- **Scrape PCGamingWiki directly**: duplicates the Ludusavi pipeline and loads the wiki.
