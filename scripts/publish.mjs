// `pnpm build`: self-contained builds of the three executables for every runtime the release ships.
//
// Output: artifacts/publish/<rid>/ with SaveVault (desktop), savevault-cli and savevault-watcher side by side,
// sharing one copy of the .NET runtime (docs/adr/0002-dotnet-avalonia-clean-architecture.md).
// Usage: node scripts/publish.mjs [--rid win-x64] [--rid linux-x64]
import { spawnSync } from "node:child_process";
import { rmSync } from "node:fs";
import { join } from "node:path";

const ALL_RIDS = ["win-x64", "linux-x64"];
const PROJECTS = ["src/SaveVault.Desktop", "src/SaveVault.Cli", "src/SaveVault.Watcher"];

const args = process.argv.slice(2);
const rids = args.flatMap((a, i) => (a === "--rid" ? [args[i + 1]] : []));
const targets = rids.length > 0 ? rids : ALL_RIDS;

for (const rid of targets) {
  if (!ALL_RIDS.includes(rid)) {
    console.error(`Unknown runtime ${rid}; expected one of ${ALL_RIDS.join(", ")}`);
    process.exit(1);
  }
  const out = join("artifacts", "publish", rid);
  rmSync(out, { recursive: true, force: true });
  for (const project of PROJECTS) {
    console.log(`- publish ${project} for ${rid}`);
    const result = spawnSync(
      "dotnet",
      ["publish", project, "-c", "Release", "-r", rid, "--self-contained", "-o", out, "-p:DebugType=none"],
      { stdio: "inherit", shell: process.platform === "win32" },
    );
    if (result.status !== 0) process.exit(result.status ?? 1);
  }
  console.log(`- ${rid}: ${out}`);
}
