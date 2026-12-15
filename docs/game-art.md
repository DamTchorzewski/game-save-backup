# Game art

SaveVault shows each game's cover in the library, its wide hero art behind the game page and its logo in place of the
title. Art is a nicety: a game with none gets a generated cover from its title, and nothing else depends on it.

## Where art comes from

`GameArtService` (Infrastructure) takes the first image it finds for each kind (cover, hero, logo, icon), in this
order. The first three sources read files on this machine; the others download, and only with **Download cover art**
on ([privacy.md](privacy.md)).

| #   | Source                         | Where                                                                                      | Gives                     |
| --- | ------------------------------ | ------------------------------------------------------------------------------------------ | ------------------------- |
| 1   | Steam's library cache          | `steam/appcache/librarycache/<appid>/` (and the older flat `<appid>_library_600x900.jpg`)  | cover, hero, logo, header |
| 2   | Lutris                         | `~/.local/share/lutris/coverart/<slug>.jpg`, `banners/<slug>.jpg`                          | cover, hero               |
| 3   | GOG Galaxy                     | `galaxy-2.0.db` (WebCache tables) → files under `ProgramData/GOG.com/Galaxy/webcache`      | cover, hero, logo         |
| 4   | The game's executable          | the largest icon in the PE resources of the main exe (`ExeIcon`)                           | icon                      |
| 5   | Heroic                         | `art_square`, `art_cover`, `art_background`, `art_logo` URLs from Heroic's `store_cache`   | cover, hero, logo         |
| 6   | Steam's image server           | `cdn.cloudflare.steamstatic.com/steam/apps/<appid>/` by the Steam id of the manifest entry | cover, hero, logo         |
| 7   | SteamGridDB, with your own key | `www.steamgriddb.com/api/v2` by Steam id, else by title                                    | cover, hero, logo, icon   |

The Steam id comes from the Steam install, or from the Ludusavi manifest's `steam.id` for the same game, so a GOG or
Epic copy of a game that is also on Steam gets art from source 6 too. Downloads are https only and at most 12 MB.

## Cache

Images are decoded and resized once (SkiaSharp): covers to 400×600 JPEG, heroes to 1600×700 JPEG, logos to fit
640×320 PNG (transparency kept), icons to 128 px PNG. They live in the cache folder (`Cache/art/<game>/`, see
[installation.md](installation.md)); deleting it is safe. `art.json` there remembers what was found and what was not:
a miss is asked for again after 7 days, or at once after downloads are turned on.

## Choosing art

**Art…** on a game page opens the picker: SteamGridDB's images for the kind (cover, hero or logo, with your key), an
image file of your own (PNG, JPEG, WebP, ICO), or back to the automatic art. A choice is kept with the data
(`Data/art/<game>/`), not the cache, so clearing the cache does not lose it.

## Rights

Art belongs to the game's publisher. SaveVault shows it on your machine the way your launcher does and never
redistributes it: it is not in the vault, the cloud copy or the repository. The README and screenshots use fictional
games with art drawn by the test suite (`tests/SaveVault.Desktop.Tests/FakeArt.cs`).
