// `pnpm package`: the installers of a release, from the builds of `pnpm build` (docs/installation.md).
//
// win-x64   → SaveVault-<version>-win-x64-Setup.exe and -portable.zip (Velopack; run on Windows)
// linux-x64 → SaveVault-<version>-linux-x64.AppImage (Velopack; run on Linux) and a .tar.gz of the three executables
// Output: artifacts/release/. The version comes from Directory.Build.props unless --version is given.
// Usage: node scripts/package.mjs --rid linux-x64 [--version 1.0.0]
import { spawnSync } from "node:child_process";
import { mkdirSync, readFileSync, renameSync, rmSync } from "node:fs";
import { join } from "node:path";

const args = process.argv.slice(2);
const option = (name) => {
  const i = args.indexOf(name);
  return i >= 0 ? args[i + 1] : undefined;
};
const rid = option("--rid");
const version =
  option("--version") ?? readFileSync("Directory.Build.props", "utf8").match(/<Version>([^<]+)<\/Version>/)[1];

const targets = {
  "win-x64": { exe: "SaveVault.exe", icon: "savevault.ico", channel: "win", extra: [] },
  "linux-x64": { exe: "SaveVault", icon: "savevault.png", channel: "linux", extra: ["--categories", "Utility"] },
};
const target = targets[rid];
if (!target) {
  console.error(`Expected --rid ${Object.keys(targets).join(" or ")}`);
  process.exit(1);
}

const run = (command, commandArgs) => {
  console.log(`- ${command} ${commandArgs.join(" ")}`);
  const result = spawnSync(command, commandArgs, { stdio: "inherit", shell: process.platform === "win32" });
  if (result.status !== 0) process.exit(result.status ?? 1);
};

const input = join("artifacts", "publish", rid);
const velopack = join("artifacts", "velopack", rid);
const out = join("artifacts", "release");
rmSync(velopack, { recursive: true, force: true });
mkdirSync(out, { recursive: true });

run("dotnet", [
  "vpk",
  "pack",
  "--packId",
  "SaveVault",
  "--packVersion",
  version,
  "--packDir",
  input,
  "--mainExe",
  target.exe,
  "--packTitle",
  "SaveVault",
  "--packAuthors",
  // Through cmd on Windows the space needs quotes; without a shell it must not have them.
  process.platform === "win32" ? '"DamReboot IT"' : "DamReboot IT",
  "--icon",
  join("src", "SaveVault.Desktop", "Assets", "Icon", target.icon),
  "--channel",
  target.channel,
  "--outputDir",
  velopack,
  ...target.extra,
]);

const name = `SaveVault-${version}-${rid}`;
if (rid === "win-x64") {
  renameSync(join(velopack, "SaveVault-win-Setup.exe"), join(out, `${name}-Setup.exe`));
  renameSync(join(velopack, "SaveVault-win-Portable.zip"), join(out, `${name}-portable.zip`));
} else {
  renameSync(join(velopack, "SaveVault.AppImage"), join(out, `${name}.AppImage`));
  // The executables alone, for a server or a Deck set up from the terminal.
  run("tar", ["-czf", join(out, `${name}.tar.gz`), "-C", input, "."]);
}
console.log(`- ${rid}: ${out}`);
