# Xbox app saves

Games from the Xbox app and Game Pass keep their saves in containers of the Xbox app, not in plain files. SaveVault
finds the containers, backs them up as they are, and reads their index so the game's own file names show in the app and
the CLI. [ADR 0012](adr/0012-registry-saves-and-xbox-containers-as-files.md) records the design.

## Where they are

```text
%LOCALAPPDATA%/Packages/<package>_<publisher id>/SystemAppData/wgs/
  <user id>_<title id>/
    containers.index            the list of containers
    <container GUID>/           one folder per container
      container.<n>             the list of the container's files
      <blob GUID>               each file, named after a GUID
```

The scan adds the `wgs` folder of every Xbox app game it finds (by the package name in `MicrosoftGame.config`), even
when the manifest does not name it.

## What SaveVault reads

`containers.index`: a version, the number of containers, the package name and a time; then per container its name, its
number `n`, its folder GUID and a time. `container.<n>`: a version, the number of files, then per file its name (64
UTF-16 characters) and its blob GUID. Strings are a 32-bit length and UTF-16 characters; GUIDs are written in .NET's byte
order and named in upper-case hex without dashes. An index or list that does not parse is skipped: the files are
backed up all the same.

With that:

- the changes of a snapshot show `user_title/Slot 1/save.dat` instead of `user_title/7A3F…/C01D…`;
- `savevault-cli xbox list <wgs folder>` lists the files with their names, sizes and blobs;
- `savevault-cli xbox export <wgs folder> <target>` copies them out under their names, for a look inside or to move a
  save to another copy of the game by hand.

## Limits

A restore puts the containers back exactly as they were. The Xbox app syncs them with the Xbox cloud: restore with the
game closed and the Xbox app's sync settled, or the app may bring its newer copy back. SaveVault does not write
containers of its own, so a save can be moved to another Xbox account only by hand (export, then copy into the other
account's container through the game).
