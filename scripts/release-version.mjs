// The release tag must repeat the version of the release commit (standards/open-source.md): `v1.2.0` needs
// <Version>1.2.0</Version> in Directory.Build.props and "version": "1.2.0" in package.json. A pre-release tag
// (`v1.2.0-rc.1`) is a candidate built from the commit that will become 1.2.0, so it needs 1.2.0 there.
// Usage: node scripts/release-version.mjs v1.2.0
import { readFileSync } from "node:fs";

const tag = process.argv[2] ?? "";
if (!/^v\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$/.test(tag)) {
  console.error(`"${tag}" is not a version tag such as v1.2.0; run the release on a tag.`);
  process.exit(1);
}

const version = tag.slice(1).replace(/-.*$/, "");
const props = readFileSync("Directory.Build.props", "utf8").match(/<Version>([^<]+)<\/Version>/)?.[1];
const pkg = JSON.parse(readFileSync("package.json", "utf8")).version;
const wrong = [
  ["Directory.Build.props", props],
  ["package.json", pkg],
].filter(([, v]) => v !== version);
if (wrong.length > 0) {
  for (const [file, v] of wrong) console.error(`${file} has version ${v}, the tag says ${version}.`);
  process.exit(1);
}
console.log(`Version ${version} matches the tag.`);
