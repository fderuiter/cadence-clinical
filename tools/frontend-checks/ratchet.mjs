import { execFileSync } from "node:child_process";
import { existsSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { relative } from "node:path";
import process from "node:process";
import { ESLint } from "eslint";
import { cruise } from "dependency-cruiser";
import extractTsConfig from "dependency-cruiser/config-utl/extract-ts-config";
import graph from "../../.dependency-cruiser.frontend.cjs";

const apps = ["web", "subject-portal"];
const baselinePath = "tools/frontend-checks/legacy-ratchet-baseline.json";
const extensions = "{js,mjs,cjs,jsx,ts,mts,cts,tsx,vue}";
const strictPaths = [
  "apps/web/src/modules/",
  "apps/web/src/shared/",
  "apps/web/src/app/",
  "packages/ui/src/clinical/",
  "packages/ui/src/workflows/",
  "tools/eslint-plugin-cadence/",
];
const offlineQueue = "apps/subject-portal/src/infrastructure/offline-queue.ts";
const appSources = apps.map((app) => `apps/${app}/src`);
const sourceGlobs = [
  ...appSources,
  ...strictPaths.map((path) => path.slice(0, -1)),
].map((path) => `${path}/**/*.${extensions}`);
const canonicalModule =
  /^(?:blueprint|folio|atlas|beacon-admin|assure|_reference)$/;
const forbiddenFolder =
  /^(?:edc|ctms|etmf|consent|quality|allocate|vigil|lens)$/i;
const canonicalShared = /^(?:ui|contracts|utilities|infrastructure)$/;
const canonicalApp = /^(?:routing|providers|configuration)$/;
const toRepoPath = (path) =>
  relative(process.cwd(), path).replaceAll("\\", "/");

function isStrict(path) {
  return (
    path === offlineQueue ||
    strictPaths.some((prefix) => path.startsWith(prefix))
  );
}

function pathViolations() {
  const directories = [
    "apps/web/src/modules",
    "apps/web/src/shared",
    "apps/web/src/app",
  ];
  const files = directories.filter(existsSync).flatMap((path) =>
    readdirSync(path, { recursive: true, withFileTypes: true })
      .filter((entry) => !entry.isDirectory())
      .map((entry) => toRepoPath(`${entry.parentPath}/${entry.name}`))
  );
  return files.flatMap((path) => {
    const segments = path.split("/");
    if (
      path.startsWith("apps/web/src/modules/") &&
      !canonicalModule.test(segments[4])
    ) {
      return [{ path, issue: "invalid Workspace module name" }];
    }
    if (
      segments.length > 5 &&
      segments[3] === "shared" &&
      !canonicalShared.test(segments[4])
    ) {
      return [{ path, issue: "invalid Workspace shared folder" }];
    }
    if (
      segments.length > 5 &&
      segments[3] === "app" &&
      !canonicalApp.test(segments[4])
    ) {
      return [{ path, issue: "invalid Workspace application folder" }];
    }
    if (
      isStrict(path) &&
      segments.slice(4, -1).some((folder) => forbiddenFolder.test(folder))
    ) {
      return [{ path, issue: "legacy or frozen product folder" }];
    }
    return [];
  });
}

function git(args) {
  return execFileSync("git", args, {
    encoding: "utf8",
    maxBuffer: 16 * 1024 * 1024,
  });
}

async function lintViolations() {
  const eslint = new ESLint({
    overrideConfigFile: "eslint.frontend.config.mjs",
    errorOnUnmatchedPattern: false,
  });
  return (await eslint.lintFiles(sourceGlobs)).flatMap((file) =>
    file.messages.map((message) => ({
      path: toRepoPath(file.filePath),
      key: message.ruleId ?? "parse-error",
      issue: `${message.line ?? 1}:${message.column ?? 1} ${message.ruleId ?? "parse-error"} ${message.message}`,
    }))
  );
}

async function graphViolations() {
  const { output } = await cruise(
    [...appSources, "packages/ui/src", "packages/ui/index.js"],
    { ...graph.options, ruleSet: graph, validate: true, outputType: "json" },
    {},
    { tsConfig: extractTsConfig(graph.options.tsConfig.fileName) }
  );
  const result = JSON.parse(output);
  return result.summary.violations.map(({ from, to, rule, cycle }) => ({
    path: from,
    affected: [to, ...(cycle ?? []).map((edge) => edge.name)],
    key: `${rule.name} -> ${to}${cycle ? ` via ${cycle.map((edge) => edge.name).join(" -> ")}` : ""}`,
    issue: `${rule.name} -> ${to}`,
  }));
}

function collect(violations, hardErrors) {
  const counts = new Map();
  for (const violation of violations) {
    const { path, key, issue, affected = [] } = violation;
    if (isStrict(path) || affected.some(isStrict)) {
      hardErrors.push(`${path}: ${issue}`);
      continue;
    }
    const fingerprint = `${path} | ${key}`;
    counts.set(fingerprint, (counts.get(fingerprint) ?? 0) + 1);
  }
  return Object.fromEntries(
    [...counts].sort(([a], [b]) => (a < b ? -1 : Number(a > b)))
  );
}

function compare(kind, current, allowed, failures) {
  for (const [entry, count] of Object.entries(current)) {
    const limit = allowed[entry] ?? 0;
    if (count > limit)
      failures.push(`${kind}: ${entry} (${count}, allowed ${limit})`);
  }
}

function currentBaseline() {
  try {
    return JSON.parse(readFileSync(baselinePath, "utf8"));
  } catch (error) {
    if (error.code === "ENOENT" && process.argv.includes("--write-baseline"))
      return null;
    throw error;
  }
}

function compareToBase(baseline, failures) {
  const baseSha = process.env.CADENCE_FRONTEND_BASE;
  if (!baseSha) return;
  if (!/^[0-9a-f]{40}$/.test(baseSha))
    throw new Error("Expected a full frontend base commit SHA.");
  git(["rev-parse", "--verify", `${baseSha}^{commit}`]);
  if (!git(["ls-tree", baseSha, "--", baselinePath]).trim()) return;
  const previous = JSON.parse(git(["show", `${baseSha}:${baselinePath}`]));
  for (const kind of ["eslint", "dependencies"])
    compare(`${kind} baseline`, baseline[kind], previous[kind], failures);
}

const hardErrors = pathViolations().map(
  ({ path, issue }) => `${path}: ${issue}`
);
const [eslint, dependencies] = await Promise.all([
  lintViolations(),
  graphViolations(),
]);
const observed = {
  eslint: collect(eslint, hardErrors),
  dependencies: collect(dependencies, hardErrors),
};
const baseline = currentBaseline();
if (baseline) {
  for (const kind of ["eslint", "dependencies"])
    compare(kind, observed[kind], baseline[kind], hardErrors);
  compareToBase(baseline, hardErrors);
}
if (hardErrors.length > 0) {
  console.error(hardErrors.join("\n"));
  process.exitCode = 1;
} else if (process.argv.includes("--write-baseline")) {
  writeFileSync(baselinePath, `${JSON.stringify(observed, null, 2)}\n`);
}

const sum = (counts, prefix = "") =>
  Object.entries(counts)
    .filter(([key]) => key.startsWith(prefix))
    .reduce((total, [, count]) => total + count, 0);
for (const [kind, counts] of Object.entries(observed)) {
  const breakdown = [...appSources, "packages/ui"]
    .map((prefix) => `${prefix}: ${sum(counts, prefix)}`)
    .join(", ");
  console.log(`${kind} legacy violations: ${sum(counts)} (${breakdown}).`);
}
console.log(
  `Frontend policy and ratchet: ${hardErrors.length === 0 ? "pass (strict paths: 0)" : "failed"}.`
);
