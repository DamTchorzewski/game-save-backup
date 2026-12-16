// Raw frames for the README boards: renders every view with the headless UI test (SAVEVAULT_SCREENSHOTS=1 writes
// docs/images/screenshots) and copies the dark ones to .scratch/readme-shots. Then `pnpm readme:showcase`.
import { spawnSync } from "node:child_process";
import { copyFileSync, mkdirSync } from "node:fs";

const out = process.argv[2] ?? ".scratch/readme-shots";
const test = spawnSync(
  "dotnet",
  ["test", "--project", "tests/SaveVault.Desktop.Tests", "-c", "Release", "--filter-class", "*ScreenshotTests"],
  { stdio: "inherit", env: { ...process.env, SAVEVAULT_SCREENSHOTS: "1" } },
);
if (test.status !== 0) process.exit(test.status ?? 1);

mkdirSync(out, { recursive: true });
for (const view of ["library", "library-deck", "guard", "storage", "settings", "first-run"]) {
  copyFileSync(`docs/images/screenshots/${view}-dark.png`, `${out}/${view}.png`);
  console.log(view);
}
