# Registry saves

Some games, mostly older Windows games, keep their saves or settings in the Windows registry instead of in files. The
Ludusavi manifest lists those keys in each game's `registry` section. SaveVault backs them up and restores them with
the files, in the same snapshot. [ADR 0012](adr/0012-registry-saves-and-xbox-containers-as-files.md) records the design.

## Which keys

- **Windows**: the manifest's keys under `HKEY_CURRENT_USER` and `HKEY_LOCAL_MACHINE`, read from this machine's
  registry. A key that does not exist is left out, so a game shows only keys it really has.
- **Linux**: the same keys inside the game's Wine or Proton prefix, read from the prefix's `user.reg`
  (`HKEY_CURRENT_USER`) or `system.reg` (`HKEY_LOCAL_MACHINE`). A game without a known prefix has no registry saves.
- A key always comes with every value and subkey below it.

## How a key is stored

At backup time each key is exported to a file, `registry.reg`, in a temporary folder, and that file is backed up like
any save file: chunked, deduplicated, checked by the Corruption Guard and synced. The temporary folder is deleted
afterwards. In the snapshot, the key is one root with `kind.<name>` = `reg`, `root.<name>` = the key
(`HKEY_CURRENT_USER/Software/Studio/Game`) and, for a prefix, `regprefix.<name>` = the prefix folder
([storage-format.md](storage-format.md)).

| Where          | Export format                                                                                                       |
| -------------- | ------------------------------------------------------------------------------------------------------------------- |
| Windows        | regedit's format ("Windows Registry Editor Version 5.00") in UTF-8, keys and values sorted, no wrapping             |
| Wine or Proton | the key's sections of `user.reg` / `system.reg`, copied as they are under a `SaveVault Wine registry export 1` line |

Both are sorted and stable, so an unchanged key gives the same bytes and costs nothing in the vault. Every value type
survives the round trip: strings that hold one string are written as text, DWORDs as `dword:`, the rest as raw
`hex(type):` bytes.

## Restore

1. A safety snapshot takes the files and the keys as they are now, as for any restore.
2. The files are restored in one journaled transaction ([ADR 0004](adr/0004-journaled-restore-transactions.md)).
3. Each key whose export differs from the snapshot's is replaced: on Windows the key is deleted with everything below
   it and written again from the export; in a prefix the key's sections in `user.reg` are replaced and the file is
   written atomically.

The registry has no transactions, so the keys are written after the files. If writing a key fails, the restore stops
with the error and the safety snapshot puts everything back. Wine rewrites `user.reg` when it exits: restore with the
game closed (the app says so before any restore).

## Limits

- An export made on Windows is restored on Windows, and one made in a prefix into a prefix; the two formats are not
  converted into each other.
- A key under `HKEY_LOCAL_MACHINE` needs administrator rights to be written on Windows; SaveVault runs as the user, so
  such a restore fails with "access denied" and changes nothing.
