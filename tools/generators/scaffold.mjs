import { mkdirSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import process from "node:process";
import { fileURLToPath } from "node:url";
import { templates } from "./templates.mjs";

const repo = fileURLToPath(new URL("../..", import.meta.url));
const moduleSlugs = ["blueprint", "folio", "atlas", "beacon-admin", "assure"];
const args = process.argv.slice(2).filter((arg) => arg !== "--dry-run");
const [kind, moduleName, name] = args;

if (
  !Object.hasOwn(templates, kind) ||
  !moduleSlugs.includes(moduleName) ||
  (kind === "module"
    ? args.length !== 2
    : args.length !== 3 || !/^[A-Z][A-Za-z0-9]*$/.test(name))
) {
  console.error(
    `Usage: pnpm gen:module <${moduleSlugs.join("|")}> [--dry-run]`
  );
  console.error(
    "       pnpm gen:<component|composable|workflow|form-field|api-adapter> <module> <PascalCaseName> [--dry-run]"
  );
  process.exit(1);
}

const { path, source } = templates[kind](name);
const output = `apps/web/src/modules/${moduleName}/${path}`;

if (!process.argv.includes("--dry-run")) {
  const target = resolve(repo, output);
  mkdirSync(dirname(target), { recursive: true });
  try {
    writeFileSync(target, `${source.trim()}\n`, { flag: "wx" });
  } catch (error) {
    if (error.code !== "EEXIST") throw error;
    console.error(`File already exists: ${output}`);
    process.exit(1);
  }
}

console.log(output);
