import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const root = new URL("../", import.meta.url);
const baseline = "docs/clean-room-baseline";
const specRoot = `${baseline}/02-cadence-specs`;
const master = `${baseline}/03-master-spec`;
const parity = "docs/parity";
const read = (file) => readFileSync(new URL(file, root), "utf8");
const json = (file) => JSON.parse(read(file));
const write = (file, content, options) =>
  writeFileSync(new URL(file, root), content, options);
const scopes = [
  ["PLAT", "Platform", "foundation", "00-platform-contracts"],
  ["CORE", "Core", "foundation"],
  ["WORK", "Workspace", "foundation"],
  ["BLUE", "Blueprint", "tier-1"],
  ["FOLI", "Folio", "tier-1"],
  ["ATLA", "Atlas", "tier-1"],
  ["BEAC", "Beacon", "tier-1"],
  ["ASSU", "Assure", "tier-2"],
  ["ALLO", "Allocate", "tier-3"],
  ["VIGI", "Vigil", "tier-3"],
  ["LENS", "Lens", "tier-3"],
].map(([prefix, name, tier, directory]) => ({
  prefix,
  name,
  tier,
  product: name.toLowerCase(),
  directory: directory ?? `cadence-${name.toLowerCase()}`,
}));
const classifications = [
  "Implemented",
  "Exceeds-Benchmark",
  "Partial",
  "Missing",
  "Divergent",
  "Cadence-Unique",
  "Unassessed",
];
const stitchTracks = [
  {
    number: 1,
    id: "ZAGKkzqYXfU",
    title: "Clinical OS Shell, Workspace Parity & Universal Drawers",
    products: ["workspace"],
  },
  {
    number: 2,
    id: "BwjThACQ-1M",
    title: "Tier 1 Golden Path: Blueprint, Folio & Atlas Workflows",
    products: ["blueprint", "folio", "atlas"],
  },
  {
    number: 3,
    id: "DmZfRd1i97U",
    title: "Participant Edge: Mobile/Tablet eConsent, Portal & eCOA",
    products: ["beacon"],
  },
  {
    number: 4,
    id: "TYeXNq6Vffo",
    title: "Inspection Readiness, Lock Score & Auditor Trust",
    products: ["assure"],
  },
  {
    number: 5,
    id: "C_AK0GZgpwc",
    title: "Clean-Room Foundation Parity, Interop & Real-Stack Assurance",
    products: ["platform", "core", "allocate", "vigil", "lens"],
  },
];
const ledgerNames = [
  "parity-ledger.json",
  "protection-ledger.json",
  "amb-disposition-register.json",
];

function rows(file) {
  return read(file)
    .split(/\r?\n/)
    .filter((line) => line.startsWith("| "))
    .map((line) =>
      line
        .split(/(?<!\\)\|/)
        .slice(1, -1)
        .map((cell) => cell.trim())
    );
}

function seedRequirement(scope, fields) {
  return {
    id: fields.id,
    kind: fields.kind,
    product: scope.product,
    tier: scope.tier,
    title: fields.title,
    spec_path: fields.spec_path,
    csa_risk: fields.csa_risk,
    surface: fields.surface,
    ui_allowed: scope.tier !== "tier-3",
    parity_status: "Unassessed",
    assertions_passed: 0,
    assertions_total: 0,
    critical_failure: false,
    disposition: "Unassessed",
    priority: null,
    priority_score: null,
    target_phase:
      scope.tier === "foundation"
        ? "Stage C-1"
        : scope.tier === "tier-1" || scope.tier === "tier-2"
          ? "Stage C-2"
          : "Stage C-3",
    scorecard_link: null,
    code_evidence: [],
    test_evidence: [],
    req_ids: [],
    adr_refs: [],
    amb_refs: [],
    gap_summary: null,
    pr_ref: null,
    last_verified_sha: null,
  };
}

function requirementSeeds() {
  const { features } = json(`${master}/02-master-feature-catalog.json`);
  const featureRows = features.map((feature) => {
    const scope = scopes.find(
      (candidate) => candidate.directory === feature.module
    );
    if (!scope) throw new Error(`Unknown module: ${feature.module}`);
    // Surface tags route future audits. The canonical catalog supplies a capability and
    // bounded context, with no explicit surface or CSA field.
    const ui =
      /\b(focus|keyboard|screen reader|image presentation|working measurements|display evidence)\b/i.test(
        feature.capability
      );
    const spec = new URL(feature.spec_link, new URL(`${master}/`, root));
    return seedRequirement(scope, {
      id: feature.feature_id,
      kind: "FEAT",
      title: feature.capability,
      spec_path: fileURLToPath(spec)
        .slice(fileURLToPath(root).length)
        .replaceAll("\\", "/"),
      csa_risk:
        feature.criticality === "P0"
          ? "High"
          : feature.criticality === "P1"
            ? "Medium"
            : "Low",
      surface: ui
        ? "ui"
        : scope.product === "workspace"
          ? "fullstack"
          : "backend",
    });
  });
  const nfrRows = scopes.flatMap((scope) => {
    const spec_path = `${specRoot}/${scope.directory}/05-nfr-and-compliance.md`;
    return rows(spec_path).flatMap(([heading, ...cells]) => {
      const match = /^(\w+-NFR-\d+)(?: (?:· )?(.+))?$/.exec(heading);
      if (!match) return [];
      const [, id, owner] = match;
      const description =
        cells.find((part) => part.includes(" shall ")) ?? cells[0];
      const content = [owner, ...cells].join(" ");
      const ui = /accessibility|WCAG|assistive technology/i.test(content);
      const ops =
        /recovery exercise|restore critical|monthly|steady state|deployment overlap|service-level/i.test(
          content
        );
      const high =
        /Part 11|ALCOA|Annex 11|ASVS|blinding|critical failure|zero unauthorized|acknowledged revision/i.test(
          content
        );
      return [
        seedRequirement(scope, {
          id,
          kind: "NFR",
          title: owner ? `${owner} — ${description}` : description,
          spec_path,
          csa_risk: high ? "High" : "Medium",
          surface: ui
            ? "ui"
            : ops
              ? "ops"
              : scope.product === "workspace"
                ? "fullstack"
                : "backend",
        }),
      ];
    });
  });
  assertCount(featureRows, 649, "features");
  assertCount(nfrRows, 165, "NFRs");
  return [...featureRows, ...nfrRows].sort(byId);
}

function ambiguitySeeds() {
  const seed = (id, product, kind, summary) => ({
    id,
    product,
    kind,
    summary,
    status: "Unassessed",
    linked_adr_ids: [],
    rationale: null,
  });
  const ambiguityRows = scopes.flatMap((scope) =>
    rows(`${specRoot}/${scope.directory}/07-audit-and-ambiguities.md`).flatMap(
      ([heading, ...cells]) => {
        const match = /^(\w+-AMB-\d+)(?: |$)/.exec(heading);
        return match &&
          !cells.some((cell) => /^Resolved(?:[.:\s]|$)/i.test(cell))
          ? [seed(match[1], scope.product, "AMB", cells.join(" · "))]
          : [];
      }
    )
  );
  const decisions = rows(`${master}/05-master-adr-register.md`).flatMap(
    ([heading, ...cells]) => {
      const match = /^(\w+)-ADR-(\d+) · (Open|Proposed)$/.exec(heading);
      if (!match) return [];
      const [, prefix, number] = match;
      const scope = scopes.find((candidate) => candidate.prefix === prefix);
      if (!scope) throw new Error(`Unknown ADR scope: ${prefix}`);
      return [
        seed(
          `${prefix}-ADR-${number}`,
          scope.product,
          "ADR",
          cells.join(" · ")
        ),
      ];
    }
  );
  assertCount(ambiguityRows, 205, "open AMBs");
  assertCount(decisions, 10, "open/proposed master ADRs");
  return [...ambiguityRows, ...decisions].sort(byId);
}

function byId(left, right) {
  return left.id < right.id ? -1 : Number(left.id > right.id);
}

function assertCount(entries, count, label) {
  if (
    entries.length !== count ||
    new Set(entries.map((entry) => entry.id)).size !== count
  ) {
    throw new Error(
      `Expected ${count} distinct ${label}; read ${entries.length}.`
    );
  }
}

function seedLedgers() {
  if (
    ledgerNames.some((file) => existsSync(new URL(`${parity}/${file}`, root)))
  ) {
    throw new Error("Seeding requires an empty ledger directory.");
  }
  const entries = [requirementSeeds(), [], ambiguitySeeds()];
  mkdirSync(new URL(parity, root), { recursive: true });
  for (const [index, file] of ledgerNames.entries()) {
    write(`${parity}/${file}`, `${JSON.stringify(entries[index], null, 2)}\n`, {
      flag: "wx",
    });
  }
}

function cell(value) {
  if (value == null || value === "") return "—";
  return String(value)
    .replaceAll("|", "&#124;")
    .replaceAll("<", "&lt;")
    .replaceAll(/\r?\n/g, " ");
}

function table(headers, content) {
  const line = (cells) => `| ${cells.map(cell).join(" | ")} |`;
  return [
    line(headers),
    line(headers.map(() => "---")),
    ...content.map(line),
  ].join("\n");
}

function section(title, content) {
  return `## ${title}\n\n${content}`;
}

function view(title, ...sections) {
  return (
    [
      `# ${title}`,
      "<!-- Generated by scripts/generate-parity-views.mjs. Edit the JSON ledgers. -->",
      ...sections,
    ].join("\n\n") + "\n"
  );
}

function code(items) {
  return items.map((item) => `\`${item}\``).join(", ");
}

function rankedGaps(entries, limit = entries.length) {
  const eligible = ["Partial", "Missing", "Divergent"];
  return entries
    .filter(
      (row) =>
        eligible.includes(row.parity_status) &&
        (row.priority === "P0" || row.priority === "P1") &&
        ![
          "Triaged-OutOfScope",
          "Triaged-Defer-PostV1",
          "Triaged-IntentionalDiverge",
          "Verified-CI",
          "Closed-RTM",
        ].includes(row.disposition)
    )
    .sort(
      (a, b) =>
        b.priority_score - a.priority_score ||
        (a.priority < b.priority ? -1 : a.priority > b.priority ? 1 : 0) ||
        Number(b.critical_failure) - Number(a.critical_failure) ||
        byId(a, b)
    )
    .slice(0, limit);
}

function queue(entries, limit = entries.length) {
  const gaps = rankedGaps(entries, limit);
  return gaps.length === 0
    ? "No ranked candidates."
    : table(
        ["ID", "Priority", "Score", "Status", "Gap", "Decision"],
        gaps.map((row) => [
          row.id,
          row.priority,
          row.priority_score,
          row.parity_status,
          row.gap_summary,
          row.disposition,
        ])
      );
}

function oneLine(text, maxLength = 140) {
  if (!text) return "—";
  const compact = String(text).replaceAll(/\s+/g, " ").trim();
  return compact.length > maxLength
    ? `${compact.slice(0, maxLength - 1)}…`
    : compact;
}

function loopQueueSection(all) {
  const scopeByProduct = new Map(scopes.map((s) => [s.product, s]));
  const blocks = stitchTracks.map((loop) => {
    const productSet = new Set(loop.products);
    const scoped = all.filter((row) => productSet.has(row.product));
    const unassessedCounts = loop.products
      .map((product) => {
        const count = scoped.filter(
          (row) => row.product === product && row.parity_status === "Unassessed"
        ).length;
        const scope = scopeByProduct.get(product);
        return count > 0 ? `\`${scope.prefix}\` ${count}` : null;
      })
      .filter(Boolean);
    const unassessedLine = unassessedCounts.length
      ? `**Unassessed audit backlog:** ${unassessedCounts.join(", ")} (specs under \`docs/clean-room-baseline/02-cadence-specs/\`).`
      : "**Unassessed audit backlog:** 0 (all IDs audited).";
    const gaps = rankedGaps(scoped, 15);
    const body =
      gaps.length === 0
        ? "No audited P0/P1 candidates yet — run a focused 1-product parity-audit PR or a spec-grounded M-sized implementation PR from `docs/clean-room-baseline/02-cadence-specs/`."
        : table(
            ["ID", "Product", "Priority", "Score", "Spec", "Gap"],
            gaps.map((row) => [
              row.id,
              row.product,
              row.priority,
              row.priority_score,
              `\`${row.spec_path}\``,
              oneLine(row.gap_summary),
            ])
          );
    return `### Loop ${loop.number} (\`${loop.id}\`) — ${loop.title}\n\n${unassessedLine}\n\n${body}`;
  });
  return blocks.join("\n\n");
}

function renderWaveRtm(
  title,
  intro,
  waveScopes,
  all,
  protectedRows,
  ambiguities,
  { includeMasterAdrs = false, backendOnlyQueue = false } = {}
) {
  const waveProducts = new Set(waveScopes.map((scope) => scope.product));
  const waveRows = all.filter((row) => waveProducts.has(row.product));
  const queueRows = backendOnlyQueue
    ? waveRows.filter((row) => row.surface !== "ui")
    : waveRows;
  const waveProtections = protectedRows.filter((row) =>
    waveProducts.has(row.product)
  );
  const waveDecisions = ambiguities.filter(
    (row) =>
      waveProducts.has(row.product) || (includeMasterAdrs && row.kind === "ADR")
  );
  return view(
    title,
    intro,
    scorecard(waveRows, waveProtections, waveScopes),
    section(
      "Requirement assessments",
      table(
        [
          "ID",
          "Requirement",
          "Status",
          "Assertions passed",
          "Critical failure",
          "Disposition",
          "Code",
          "Tests",
          "ADRs and AMBs",
          "Evidence gap",
        ],
        waveRows.map((row) => [
          row.id,
          row.title,
          row.parity_status,
          `${row.assertions_passed}/${row.assertions_total}`,
          row.critical_failure ? "Yes" : "No",
          row.disposition,
          code(row.code_evidence),
          code(row.test_evidence),
          code([...row.adr_refs, ...row.amb_refs]),
          row.gap_summary,
        ])
      )
    ),
    section(
      "Ambiguities and architectural decisions",
      waveDecisions.length
        ? table(
            ["ID", "Status", "Existing ADRs", "Decision and rationale"],
            waveDecisions.map((row) => [
              row.id,
              row.status,
              code(row.linked_adr_ids),
              row.rationale ?? row.summary,
            ])
          )
        : "No open ambiguities or pending decisions in this wave."
    ),
    section(
      backendOnlyQueue
        ? "P0 and P1 backend-only candidate triage"
        : "P0 and P1 candidate triage",
      queue(queueRows)
    )
  );
}

function scorecard(all, protectedRows, selected = scopes) {
  const counts = (name, entries, protections) => {
    const totals = classifications.map(
      (status) => entries.filter((row) => row.parity_status === status).length
    );
    const [implemented, exceeds, , , , unique, unassessed] = totals;
    const benchmarked = entries.length - unique;
    return [
      name,
      entries.length,
      entries.length - unassessed,
      ...totals,
      benchmarked
        ? `${((100 * (implemented + exceeds)) / benchmarked).toFixed(1)}%`
        : "—",
      protections.length,
    ];
  };
  return table(
    [
      "Scope",
      "Total",
      "Audited",
      ...classifications,
      "Benchmark coverage",
      "Protected",
    ],
    [
      ...selected.map(({ name, product }) =>
        counts(
          name,
          all.filter((row) => row.product === product),
          protectedRows.filter((row) => row.product === product)
        )
      ),
      counts("Total", all, protectedRows),
    ]
  );
}

const validClassifications = new Set(classifications);
const validDispositions = new Set([
  "Unassessed",
  "Verified-Complete",
  "Triaged-OutOfScope",
  "Triaged-Defer-PostV1",
  "Triaged-IntentionalDiverge",
  "Triaged-Accept",
  "Planned-ADR",
  "In-Progress",
  "Verified-CI",
  "Closed-RTM",
]);

function render() {
  const [all, protectedRows, ambiguities] = ledgerNames.map((file) =>
    json(`${parity}/${file}`).sort(byId)
  );
  for (const row of all) {
    if (!validClassifications.has(row.parity_status)) {
      throw new Error(
        `Invalid parity_status "${row.parity_status}" on ${row.id} in ${parity}/parity-ledger.json`
      );
    }
    if (!validDispositions.has(row.disposition)) {
      throw new Error(
        `Invalid disposition "${row.disposition}" on ${row.id} in ${parity}/parity-ledger.json`
      );
    }
  }
  const foundationScopes = scopes.filter(
    (scope) => scope.tier === "foundation"
  );
  const tier12Scopes = scopes.filter(
    (scope) => scope.tier === "tier-1" || scope.tier === "tier-2"
  );
  const tier3Scopes = scopes.filter((scope) => scope.tier === "tier-3");
  return {
    "README.md": view(
      "Cadence parity scorecard",
      "Benchmark coverage counts verified Implemented and Exceeds-Benchmark requirements against all canonical IDs, including unassessed IDs. Cadence-Unique protections are outside that denominator.",
      scorecard(all, protectedRows),
      section("Top P0 and P1 candidates", queue(all, 10)),
      section("Next-Up Build Queue by Stitch Track", loopQueueSection(all)),
      "[Foundation audit and evidence](01-foundation-parity-rtm.md) · [Tier 1 & 2 parity](02-tier1-tier2-parity-rtm.md) · [Tier 3 backend parity](03-tier3-backend-parity-rtm.md) · [Protection ledger](protection-ledger.md)"
    ),
    "protection-ledger.md": view(
      "Cadence protection ledger",
      "Preserve these capabilities through Stage D and verify their regression guards before changing related behavior.",
      protectedRows.length
        ? table(
            [
              "ID",
              "Capability",
              "Scope",
              "Classification",
              "Invariant",
              "Code",
              "Tests",
              "ADRs",
              "Regression guard",
            ],
            protectedRows.map((row) => [
              row.id,
              row.title,
              row.product,
              row.classification,
              row.invariant_summary,
              code(row.code_evidence),
              code(row.test_evidence),
              code(row.adr_refs),
              row.regression_guard,
            ])
          )
        : "No protection claims recorded."
    ),
    "01-foundation-parity-rtm.md": renderWaveRtm(
      "Foundation parity evidence",
      "The audit uses the reviewed candidate from the parity ledger. Each count covers named acceptance outcomes or independently testable NFR measures. A passing component test contributes only when its setup and observed outcome match an acceptance assertion. Missing deployment qualification stays visible even when implementation and component tests exist.",
      foundationScopes,
      all,
      protectedRows,
      ambiguities,
      { includeMasterAdrs: true }
    ),
    "02-tier1-tier2-parity-rtm.md": renderWaveRtm(
      "Tier 1 and Tier 2 parity evidence",
      "Stage C-2 parity ledger view for Tier 1 (Blueprint, Folio, Atlas, Beacon) and Tier 2 (Assure). Unassessed rows stay explicitly visible until audited against code and test evidence.",
      tier12Scopes,
      all,
      protectedRows,
      ambiguities
    ),
    "03-tier3-backend-parity-rtm.md": renderWaveRtm(
      "Tier 3 backend parity evidence",
      '> **Tier 3 UI Freeze (0% UI capacity):** Per `ADR-PLATFORM-20261201-product-taxonomy-and-branding`, all 154 Tier 3 requirements (Allocate, Vigil, Lens) enforce `ui_allowed = false` until Tier 1 achieves external pilot readiness. Only backend-eligible (`surface != "ui"`) requirements may enter the P0/P1 triage queue.\n\nStage C-3 backend-only parity ledger view for Tier 3 products (Allocate, Vigil, Lens). Unassessed rows stay explicitly visible until audited against code and test evidence.',
      tier3Scopes,
      all,
      protectedRows,
      ambiguities,
      { backendOnlyQueue: true }
    ),
  };
}

const args = process.argv.slice(2);
if (
  args.length > 1 ||
  (args.length && !["--seed", "--check", "--dry-run"].includes(args[0]))
) {
  throw new Error(
    "Usage: node scripts/generate-parity-views.mjs [--seed|--check|--dry-run]"
  );
}
if (args[0] === "--seed") seedLedgers();
const rendered = render();
if (args[0] === "--dry-run") {
  for (const [name, content] of Object.entries(rendered)) {
    if (typeof content !== "string" || content.trim().length === 0) {
      throw new Error(`Empty rendered parity view: ${parity}/${name}`);
    }
  }
} else {
  for (const [name, content] of Object.entries(rendered)) {
    const file = `${parity}/${name}`;
    if (args[0] === "--check") {
      if (!existsSync(new URL(file, root)) || read(file) !== content) {
        console.error(`Stale parity view: ${file}`);
        process.exitCode = 1;
      }
    } else {
      write(file, content);
    }
  }
}
