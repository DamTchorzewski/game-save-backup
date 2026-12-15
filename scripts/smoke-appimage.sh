#!/usr/bin/env bash
# Smoke test of a built AppImage: unpack it (no FUSE needed on CI runners) and run the CLI it carries.
# Usage: scripts/smoke-appimage.sh path/to/SaveVault-x.y.z-linux-x64.AppImage
set -euo pipefail
appimage="$(realpath "$1")"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
chmod +x "$appimage"
cd "$work"
"$appimage" --appimage-extract > /dev/null
cli="$(find squashfs-root -name savevault-cli -type f | head -n 1)"
test -n "$cli" || { echo "savevault-cli is not in the AppImage" >&2; exit 1; }
test -x "$(dirname "$cli")/savevault-watcher" || { echo "savevault-watcher is not next to the CLI" >&2; exit 1; }
"$cli" --version
"$cli" vault init --vault "$work/vault"
"$cli" vault stats --vault "$work/vault"
