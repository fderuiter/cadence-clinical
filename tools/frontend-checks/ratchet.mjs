import { execFileSync } from "node:child_process";
import { existsSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { relative, resolve } from "node:path";
import process from "node:process";
import { pathToFileURL } from "node:url";
import { ESLint } from "eslint";
import { cruise } from "dependency-cruiser";
import extractTsConfig from "dependency-cruiser/config-utl/extract-ts-config";
import graph from "../../.dependency-cruiser.frontend.cjs";

export const MAX_FILE_LINES = 300;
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
const uiComponentSources = ["packages/ui/src/components"];
export const sourceGlobs = [
  ...appSources,
  ...uiComponentSources,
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

export function isStrict(path) {
  return (
    path === offlineQueue ||
    strictPaths.some((prefix) => path.startsWith(prefix))
  );
}

export function countFileLines(content) {
  if (!content) return 0;
  const lines = content.split(/\r\n|\r|\n/);
  return lines[lines.length - 1] === "" ? lines.length - 1 : lines.length;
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

async function lintScan() {
  const eslint = new ESLint({
    overrideConfigFile: "eslint.frontend.config.mjs",
    errorOnUnmatchedPattern: false,
  });
  const results = await eslint.lintFiles(sourceGlobs);
  const violations = results.flatMap((file) =>
    file.messages.map((message) => ({
      path: toRepoPath(file.filePath),
      key: message.ruleId ?? "parse-error",
      issue: `${message.line ?? 1}:${message.column ?? 1} ${message.ruleId ?? "parse-error"} ${message.message}`,
    }))
  );
  const lineCounts = collectLineCounts(results, toRepoPath);
  return { violations, lineCounts };
}

export function collectLineCounts(lintResults, mapPath = toRepoPath) {
  const counts = new Map();
  for (const file of lintResults) {
    if (!file.messages.some((message) => message.ruleId === "max-lines")) {
      continue;
    }
    const repoPath = mapPath(file.filePath);
    if (isStrict(repoPath)) continue;
    const content =
      typeof file.source === "string"
        ? file.source
        : readFileSync(file.filePath, "utf8");
    const lines = countFileLines(content);
    if (lines > MAX_FILE_LINES) {
      counts.set(repoPath, lines);
    }
  }
  return Object.fromEntries(
    [...counts].sort(([a], [b]) => (a < b ? -1 : Number(a > b)))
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

export function collect(violations, hardErrors) {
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

export function compare(kind, current, allowed, failures) {
  for (const [entry, count] of Object.entries(current)) {
    const limit = allowed[entry] ?? 0;
    if (count > limit)
      failures.push(`${kind}: ${entry} (${count}, allowed ${limit})`);
  }
}

export function compareLineCounts(
  current,
  allowed,
  failures,
  label = "lineCounts"
) {
  for (const [filePath, lines] of Object.entries(current)) {
    const limit = allowed[filePath];
    if (limit === undefined) {
      failures.push(
        `${label}: ${filePath} (${lines} lines, exceeds ${MAX_FILE_LINES}-line ceiling and is not in baseline)`
      );
    } else if (lines > limit) {
      failures.push(`${label}: ${filePath} (${lines} lines, allowed ${limit})`);
    }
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

function loadBaseBaseline(baseSha) {
  if (!/^[0-9a-f]{40}$/.test(baseSha))
    throw new Error("Expected a full frontend base commit SHA.");
  git(["rev-parse", "--verify", `${baseSha}^{commit}`]);
  if (!git(["ls-tree", baseSha, "--", baselinePath]).trim()) return null;
  return JSON.parse(git(["show", `${baseSha}:${baselinePath}`]));
}

export function compareToBase(baseline, failures, options = {}) {
  const baseSha = options.baseSha ?? process.env.CADENCE_FRONTEND_BASE;
  const previous =
    options.previousBaseline ?? (baseSha ? loadBaseBaseline(baseSha) : null);
  if (!previous) return;

  const hasPreviousLineCounts = Boolean(previous.lineCounts);
  const eslintCurrent = hasPreviousLineCounts
    ? baseline.eslint
    : Object.fromEntries(
        Object.entries(baseline.eslint ?? {}).filter(
          ([entry]) =>
            !uiComponentSources.some((prefix) => entry.startsWith(`${prefix}/`))
        )
      );
  compare("eslint baseline", eslintCurrent, previous.eslint ?? {}, failures);
  compare(
    "dependencies baseline",
    baseline.dependencies ?? {},
    previous.dependencies ?? {},
    failures
  );
  if (hasPreviousLineCounts) {
    compareLineCounts(
      baseline.lineCounts ?? {},
      previous.lineCounts,
      failures,
      "lineCounts baseline"
    );
  }
}

async function main() {
  const writeBaseline = process.argv.includes("--write-baseline");
  const hardErrors = pathViolations().map(
    ({ path, issue }) => `${path}: ${issue}`
  );
  const [{ violations: eslint, lineCounts }, dependencies] = await Promise.all([
    lintScan(),
    graphViolations(),
  ]);
  const observed = {
    eslint: collect(eslint, hardErrors),
    dependencies: collect(dependencies, hardErrors),
    lineCounts,
  };
  const baseline = currentBaseline();
  if (baseline && !writeBaseline) {
    for (const kind of ["eslint", "dependencies"])
      compare(kind, observed[kind], baseline[kind] ?? {}, hardErrors);
    compareLineCounts(
      observed.lineCounts,
      baseline.lineCounts ?? {},
      hardErrors
    );
    compareToBase(baseline, hardErrors);
  }
  if (hardErrors.length > 0) {
    console.error(hardErrors.join("\n"));
    process.exitCode = 1;
  } else if (writeBaseline) {
    writeFileSync(baselinePath, `${JSON.stringify(observed, null, 2)}\n`);
  }

  const sum = (counts, prefix = "") =>
    Object.entries(counts)
      .filter(([key]) => key.startsWith(prefix))
      .reduce((total, [, count]) => total + count, 0);
  for (const kind of ["eslint", "dependencies"]) {
    const counts = observed[kind];
    const breakdown = [...appSources, "packages/ui"]
      .map((prefix) => `${prefix}: ${sum(counts, prefix)}`)
      .join(", ");
    console.log(`${kind} legacy violations: ${sum(counts)} (${breakdown}).`);
  }
  const oversizedCount = Object.keys(observed.lineCounts).length;
  const uiOversized = Object.keys(observed.lineCounts).filter((k) =>
    k.startsWith("packages/ui/src/components/")
  ).length;
  console.log(
    `lineCounts high-water-mark files: ${oversizedCount} (packages/ui/src/components: ${uiOversized}).`
  );
  console.log(
    `Frontend policy and ratchet: ${hardErrors.length === 0 ? "pass (strict paths: 0)" : "failed"}.`
  );
}

const isMain =
  process.argv[1] &&
  import.meta.url === pathToFileURL(resolve(process.argv[1])).href;

if (isMain) {
  await main();
}
