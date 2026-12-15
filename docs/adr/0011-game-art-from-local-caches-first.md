# Game art from local caches first, downloads opt-in

Status: accepted
Date: 2026-12-15

## Context

A library of generated covers works but looks unlike every launcher the user knows. The art already sits on most
machines: Steam, Lutris and GOG Galaxy cache it, and Heroic stores its URLs. Steam's image server has art for any app
id, and SteamGridDB has community art for games Steam does not know, behind a free personal API key. Every download is
a network call that tells a server which games the user has, and the privacy promise is that SaveVault makes no call
the user did not choose ([privacy.md](../privacy.md)). Art also belongs to publishers.

## Decision

- **One port, one service.** `IGameArt` (Application) gives a game's cover, hero, logo and icon as files; `GameArtService`
  (Infrastructure) is the only place that knows the sources ([game-art.md](../game-art.md)).
- **Local first.** Steam's library cache, Lutris, GOG Galaxy's web cache and the exe's own icon are read before
  anything is downloaded.
- **Downloads are opt-in**, asked in the first run ("Download cover art", on by default there so the user sees the
  choice) and in Settings. Only the game's Steam id or title is sent; the hosts are listed in `privacy.md`.
- **SteamGridDB only with the user's own key**, stored protected (DPAPI / an owner-only file), never in settings.json.
  SaveVault ships no key.
- **Resized copies are cached** with a record of misses, retried after 7 days, so a library of hundreds of games
  costs one request per image once.
- **The user's choice wins** and is kept with the data, not the cache.
- **Art is never redistributed:** not in the vault, the cloud copy, the repository or the screenshots, which use
  fictional games with drawn art.
- **SkiaSharp** (already in the app through Avalonia, same version) decodes and resizes; the exe icon is read by a
  small PE resource parser, so the same code works on Linux for Windows games in Wine prefixes.

## Consequences

- Covers appear with no network at all for Steam, Lutris and Galaxy games; Epic and other stores need downloads on.
- A game without a Steam id, a launcher cache or a SteamGridDB match keeps its generated cover or its exe icon.
- The art cache can grow to a few MB per hundred games; it lives in the cache folder and can be deleted.
- SteamGridDB's API can change; a failure only means no choices in the picker and the automatic art stays.
