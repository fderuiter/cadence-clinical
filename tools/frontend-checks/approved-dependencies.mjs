import { readFileSync, writeFileSync } from "node:fs";
import process from "node:process";

const registryPath = "tools/approved-dependencies.json";
const sections = [
  "dependencies",
  "devDependencies",
  "peerDependencies",
  "optionalDependencies",
];
const manifests = [
  "package.json",
  "apps/web/package.json",
  "apps/subject-portal/package.json",
  "packages/ui/package.json",
  "packages/demo-fixtures/package.json",
  "packages/usdm-schemas/package.json",
];
const readJson = (path) => JSON.parse(readFileSync(path, "utf8"));
const installed = new Set();
for (const path of manifests) {
  const manifest = readJson(path);
  for (const section of sections) {
    for (const name of Object.keys(manifest[section] ?? {}))
      installed.add(name);
  }
}

if (process.argv.includes("--seed")) {
  writeFileSync(
    registryPath,
    `${JSON.stringify({ packages: [...installed].sort() }, null, 2)}\n`
  );
}

const { packages } = readJson(registryPath);
const approved = new Set(packages);
if (
  approved.size !== packages.length ||
  packages.some((name) => typeof name !== "string" || !name)
) {
  throw new Error(
    "The approved dependency registry must contain unique package names."
  );
}

const unapproved = [...installed].filter((name) => !approved.has(name));
if (unapproved.length > 0) {
  console.error(
    `Unapproved frontend dependencies: ${unapproved.sort().join(", ")}`
  );
  process.exitCode = 1;
} else {
  console.log(
    `${approved.size} approved frontend packages (${installed.size} declared).`
  );
}
