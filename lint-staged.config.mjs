// Staged C# goes through `dotnet format` (the analyzers and .editorconfig), the rest through Prettier.
const config = {
  "*.cs": (files) => `dotnet format SaveVault.slnx --include ${files.map((f) => `"${f}"`).join(" ")}`,
  "*.{md,json,yml,yaml,mjs}": "prettier --write",
};

export default config;
