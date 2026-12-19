import { existsSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("../", import.meta.url));
const adrRoot = "docs/adr";
const statuses = [
  "Accepted",
  "Amended",
  "Proposed",
  "Superseded",
  "Deprecated",
];
const scopes = [
  "Core",
  "Workspace",
  "Blueprint",
  "Folio",
  "Atlas",
  "Beacon",
  "Assure",
  "Allocate",
  "Vigil",
  "Lens",
];
const domainDefinitions = [
  {
    slug: "kernel",
    sectionTitle: "0. Clinical Kernel (K001–K037)",
    shortTitle: "Clinical Kernel",
  },
  {
    slug: "platform",
    sectionTitle: "1. Core Platform & Execution Engine",
    shortTitle: "Core Platform & Execution Engine",
  },
  {
    slug: "security",
    sectionTitle: "2. API Gateway, Security & Identity",
    shortTitle: "API Gateway, Security & Identity",
  },
  {
    slug: "standards",
    sectionTitle: "3. Clinical Data Interoperability & Standards",
    shortTitle: "Clinical Data Interoperability & Standards",
  },
  {
    slug: "operations",
    sectionTitle: "4. Clinical Operations & Business Modules",
    shortTitle: "Clinical Operations & Business Modules",
  },
  {
    slug: "compliance",
    sectionTitle: "5. Compliance, Audit & Governance",
    shortTitle: "Compliance, Audit & Governance",
  },
  {
    slug: "frontend",
    sectionTitle: "6. Frontend & Design System",
    shortTitle: "Frontend & Design System",
  },
  {
    slug: "tooling",
    sectionTitle: "7. DevOps, Tooling & CI/CD",
    shortTitle: "DevOps, Tooling & CI/CD",
  },
];
const auxiliary = new Set([
  "README.md",
  "TEMPLATE.md",
  "index.md",
  "legacy-index.md",
]);
const isActive = ({ status }) => status === "Accepted" || status === "Amended";

function compareOrdinal(left, right) {
  return left < right ? -1 : Number(left > right);
}

function buildGitHubHeadingSlug(heading) {
  let slug = "";
  for (const ch of heading.toLowerCase()) {
    if (/[\p{L}\p{N}_-]/u.test(ch)) {
      slug += ch;
    } else if (/\s/u.test(ch)) {
      slug += "-";
    }
  }
  return slug;
}

function renderDomainShardIndex(domainDef, domainAdrs) {
  const anchor = buildGitHubHeadingSlug(domainDef.sectionTitle);
  const bullets = [...domainAdrs]
    .sort((left, right) =>
      compareOrdinal(
        path.posix.basename(left.path),
        path.posix.basename(right.path)
      )
    )
    .map((adr) => {
      const filename = path.posix.basename(adr.path);
      const dateMatch = /^(\d{4}-\d{2}-\d{2})-/.exec(filename);
      const suffix = dateMatch ? ` (${dateMatch[1]})` : "";
      return `- [${adr.id}: ${adr.title}](${filename})${suffix}`;
    });

  return [
    `# ${domainDef.shortTitle} ADRs (\`${domainDef.slug}\`)`,
    "",
    `Architectural Decision Record inventory for **${domainDef.sectionTitle}**. Use the [decision register](../README.md) for active decisions by product scope.`,
    "",
    `- [ADR Hub](../index.md) · [ADR Template](../TEMPLATE.md) · [Frozen Legacy Decisions](../legacy-index.md#${anchor})`,
    `- Scaffold a new decision in this shard with \`pnpm cadence scaffold adr --domain ${domainDef.slug} "<title>"\`.`,
    `- Entries below use \`# ADR-${domainDef.slug.toUpperCase()}-YYYYMMDD-<slug>: <title>\` and are sorted alphabetically by filename.`,
    "",
    "## Decisions",
    "",
    ...bullets,
    "",
  ].join("\n");
}

const read = (file) => readFileSync(path.join(root, file), "utf8");
function markdownFiles(directory) {
  return readdirSync(path.join(root, directory), {
    withFileTypes: true,
  }).flatMap((entry) => {
    const relative = `${directory}/${entry.name}`;
    if (entry.isDirectory()) return markdownFiles(relative);
    return entry.name.endsWith(".md") && !auxiliary.has(entry.name)
      ? [relative]
      : [];
  });
}

function readAdr(file) {
  const header = read(file).split(/^## /m, 1)[0];
  const heading = /^# (ADR-[^:]+): (.+)$/m.exec(header);
  if (!heading) throw new Error(`Missing ADR heading in ${file}`);
  const fields = new Map(
    [...header.matchAll(/^- \*\*([A-Za-z-]+):\*\* (.+)$/gm)].map(
      ([, key, value]) => [key, value.trim()]
    )
  );
  const field = (name) => {
    if (!fields.has(name)) throw new Error(`Missing ${name} in ${file}`);
    return fields.get(name);
  };
  const list = (name, noneIsEmpty = true) => {
    const value = field(name);
    return noneIsEmpty && value === "None"
      ? []
      : value.split(",").map((item) => item.trim());
  };
  return {
    id: field("ID"),
    title: heading[2].trim(),
    category: field("Category"),
    path: file,
    date: field("Date"),
    lastRevised: field("Last-Revised"),
    status: field("Status"),
    scope: list("Scope"),
    gxpImpact: list("GxP-Impact", false),
    supersedes: list("Supersedes"),
    supersededBy: list("Superseded-By"),
    amends: list("Amends"),
    relatedAdrs: list("Related-ADRs"),
    enforcedBy: list("Enforced-By"),
  };
}

function repositoryGate(value) {
  return (
    value !== "Process" &&
    !value.startsWith("Scheduled: ") &&
    existsSync(path.join(root, value))
  );
}

const adrs = markdownFiles(adrRoot)
  .map(readAdr)
  .sort((left, right) =>
    left.id < right.id ? -1 : Number(left.id > right.id)
  );
const active = adrs.filter(isActive);
const concrete = active.filter(({ enforcedBy }) =>
  enforcedBy.some(repositoryGate)
);
const scheduled = active.filter(
  ({ enforcedBy }) =>
    !enforcedBy.some(repositoryGate) &&
    enforcedBy.some((value) => value.startsWith("Scheduled: "))
);
const percent = active.length
  ? Math.round((10_000 * concrete.length) / active.length) / 100
  : 0;
const summary = {
  total: adrs.length,
  active: active.length,
  byStatus: Object.fromEntries(
    statuses.map((status) => [
      status,
      adrs.filter((adr) => adr.status === status).length,
    ])
  ),
  activeWithConcreteEnforcement: concrete.length,
  activeWithScheduledEnforcement: scheduled.length,
  activeWithProcessEnforcement:
    active.length - concrete.length - scheduled.length,
  enforcementCoveragePercent: percent,
};

const statusSections = [
  ["Active — Accepted & Amended", active],
  ["Proposed", adrs.filter(({ status }) => status === "Proposed")],
  ["Superseded", adrs.filter(({ status }) => status === "Superseded")],
  ["Deprecated", adrs.filter(({ status }) => status === "Deprecated")],
];
const link = ({ id, path: file }) =>
  `[${id}](${path.posix.relative(adrRoot, file)})`;
const titleCell = (title) =>
  title.replaceAll("|", "\\|").replaceAll("<", "&lt;").replaceAll(">", "&gt;");
const crossCutting = active.filter(({ scope }) =>
  scope.includes("Cross-Cutting")
);

const lines = [
  "# Architecture decision register",
  "",
  "Start with the active decisions listed for your product and the cross-cutting decisions.",
  "An amendment governs the retained decision where it narrows or replaces original text.",
  "Superseded and deprecated records preserve decision history.",
  "",
  "Use the [machine-readable registry](adr-registry.json) for metadata and lineage,",
  "the [template](TEMPLATE.md) for new decisions, and the [native ADR hub](index.md) for domain indexes and kernel decisions.",
  "Validate ADR register generation with `node scripts/generate-adr-register.mjs --dry-run`; `.github/workflows/repo-sync.yml` regenerates this page and the registry post-merge on `main`.",
  "",
  "## Architecture enforcement coverage",
  "",
  "| Metric | ADRs |",
  "| --- | ---: |",
  `| Total | ${summary.total} |`,
  `| Active | ${summary.active} |`,
  `| Active with a concrete repository test, linter or CI gate | ${concrete.length} |`,
  `| Active with a scheduled gate and no concrete gate | ${scheduled.length} |`,
  `| Active with process enforcement only | ${summary.activeWithProcessEnforcement} |`,
  `| Architecture enforcement coverage | ${percent}% |`,
  "",
  "Coverage divides active ADRs with at least one concrete gate by all active ADRs.",
  "The presence of a gate is separate from execution evidence and qualification.",
  "",
  "## Product-scope lookup",
  "",
  "| Scope | Active ADRs |",
  "| --- | --- |",
  ...scopes.map(
    (scope) =>
      `| ${scope} | ${
        active
          .filter((adr) => adr.scope.includes(scope))
          .map(link)
          .join(", ") || "—"
      } |`
  ),
  `| Cross-Cutting (all products) | ${crossCutting.map(link).join(", ") || "—"} |`,
  "",
  "## Decision lineage",
  "",
  "The graph shows representative supersession edges. The registry contains the full graph.",
  "",
  "```mermaid",
  "flowchart LR",
];

const taxonomy = active.find(
  ({ id }) => id === "ADR-PLATFORM-20261201-product-taxonomy-and-branding"
);
for (const [index, id] of (taxonomy?.supersedes ?? []).slice(0, 4).entries()) {
  lines.push(
    `    h${index}["${id}"] -->|Superseded by| taxonomy["Product taxonomy and branding"]`
  );
}
lines.push("```", "");

for (const [heading, records] of statusSections) {
  lines.push(
    `## ${heading}`,
    "",
    "| Decision | Title | Status | Scope |",
    "| --- | --- | --- | --- |"
  );
  for (const adr of records) {
    lines.push(
      `| ${link(adr)} | ${titleCell(adr.title)} | ${adr.status} | ${adr.scope.join(", ")} |`
    );
  }
  lines.push("");
}

const registryContent = JSON.stringify({ summary, adrs }, null, 2) + "\n";
const readmeContent = lines.join("\n");
const domainShardOutputs = domainDefinitions.map((domainDef) => {
  const domainPrefix = `${adrRoot}/${domainDef.slug}/`;
  const domainAdrs = adrs.filter((adr) => adr.path.startsWith(domainPrefix));
  return [
    path.join(root, adrRoot, domainDef.slug, "index.md"),
    renderDomainShardIndex(domainDef, domainAdrs),
  ];
});
const outputs = [
  [path.join(root, adrRoot, "adr-registry.json"), registryContent],
  [path.join(root, adrRoot, "README.md"), readmeContent],
  ...domainShardOutputs,
];

const args = process.argv.slice(2);
if (
  args.length > 1 ||
  (args.length && !["--check", "--dry-run"].includes(args[0]))
) {
  throw new Error(
    "Usage: node scripts/generate-adr-register.mjs [--check|--dry-run]"
  );
}

if (args[0] === "--dry-run") {
  for (const [file, content] of outputs) {
    if (typeof content !== "string" || content.trim().length === 0) {
      throw new Error(`Empty rendered ADR register output: ${file}`);
    }
  }
} else if (args[0] === "--check") {
  for (const [file, content] of outputs) {
    if (!existsSync(file) || readFileSync(file, "utf8") !== content) {
      console.error(`Stale ADR register output: ${path.relative(root, file)}`);
      process.exitCode = 1;
    }
  }
} else {
  for (const [file, content] of outputs) {
    writeFileSync(file, content);
  }
}
