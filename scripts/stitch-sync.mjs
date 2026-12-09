#!/usr/bin/env node
/**
 * Repeatable Stitch Loop Steer Governance & Architecture sync workflow.
 *
 * Collects canonical Cadence Clinical governance and architecture records and
 * refreshes rolling snapshots in place via `stitch edit context` (or creates
 * them on first run via `stitch create context`). Always introspects
 * `stitch create context --schema` and validates payloads before mutating.
 *
 * Usage:
 *   node scripts/stitch-sync.mjs --dry-run
 *   node scripts/stitch-sync.mjs
 *   node scripts/stitch-sync.mjs --stream adr-governance,steer-product-charters
 *   node scripts/stitch-sync.mjs --upload-file docs/product-matrix.md --dry-run
 */

import { execFileSync } from "node:child_process";
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const REPOSITORY_SLUG = "fderuiter/cadence-clinical";
const MANAGED_BY = "scripts/stitch-sync.mjs";
const MAX_CLI_JSON_BYTES = 120 * 1024;
const MAX_CONTEXT_DATA_BYTES = 10 * 1024 * 1024;

const FOUNDATION_DOC_PATHS = [
  "AGENTS.md",
  "DESIGN.md",
  "docs/product-matrix.md",
];

const PARITY_QUEUE_PATHS = [
  "docs/parity/README.md",
  "docs/parity/protection-ledger.md",
];

const FORBIDDEN_STANDING_PATTERNS = [
  /^CONTEXT\.md$/i,
  /^ARCHITECTURE\.md$/i,
  /^docs\/clean-room-baseline\//i,
  /^docs\/sdlc\//i,
  /^\.stitch/i,
  /^docs\/adr\/[^/]+\/.+\.md$/i,
];

const CORE_STANDING_FILES = [
  {
    path: "AGENTS.md",
    summary:
      "Canonical contributor and agent guide (2+8 taxonomy, .NET 11, Vue 3, 0/0/0 ratchets, clinical truth and perimeter rules).",
  },
  {
    path: "DESIGN.md",
    summary:
      "Visual contract (Core Charcoal #1E293B, Crisp Neutral, semantic product accents, Clinical* primitives, WCAG 2.2 AA).",
  },
  {
    path: "docs/product-matrix.md",
    summary:
      "Locked 2+8 product matrix, 85/15/0 capacity split, and 3 Aspire hosts.",
  },
  {
    path: "docs/adr/README.md",
    summary: "Verified institutional decision register.",
  },
  {
    path: "docs/parity/README.md",
    summary:
      "Clean-room parity scorecard and Loop-Mapped Next-Up Build Queue (814 canonical IDs).",
  },
  {
    path: "docs/parity/protection-ledger.md",
    summary:
      "Protected Cadence-Unique and Exceeds-Benchmark capabilities (zero-regression lock).",
  },
  {
    path: "docs/parity/01-foundation-parity-rtm.md",
    summary:
      "Audited Foundation (PLAT/CORE/WORK) parity rows and ranked P0/P1 gaps.",
  },
  {
    path: "docs/parity/02-tier1-wedge-parity-rtm.md",
    summary:
      "Tier 1 wedge (Blueprint, Folio, Atlas, Beacon) parity ledger view.",
  },
  {
    path: "docs/parity/03-tier2-3-parity-rtm.md",
    summary:
      "Tier 2 (Assure) and Tier 3 (Allocate, Vigil, Lens) parity ledger view.",
  },
];

export function assertAllowedStandingPath(relPath) {
  const normalized = String(relPath).replaceAll("\\", "/").replace(/^\.\//, "");
  for (const pattern of FORBIDDEN_STANDING_PATTERNS) {
    if (pattern.test(normalized)) {
      throw new Error(
        `Refusing to sync forbidden or legacy path to Stitch context: ${normalized}`
      );
    }
  }
  return normalized;
}

export function discoverStandingFileSpecs(repoRoot) {
  const productSpecs = discoverProductCharterPaths(repoRoot).map((relPath) => ({
    path: relPath,
    summary: `Product charter (${relPath}).`,
  }));
  const allSpecs = [...CORE_STANDING_FILES, ...productSpecs];
  for (const spec of allSpecs) {
    assertAllowedStandingPath(spec.path);
  }
  return allSpecs;
}

export function findMatchingStandingContextIds(existingContexts, relPath) {
  if (!Array.isArray(existingContexts)) {
    return [];
  }
  const normalized = assertAllowedStandingPath(relPath);
  const exactPrefix = `Cadence Clinical Phase 6B v2 Steer: ${normalized}`;
  return existingContexts
    .filter((item) => {
      if (!item?.id) return false;
      if (item?.annotations?.file === normalized) return true;
      const desc = String(item?.description ?? "");
      return (
        desc.startsWith(exactPrefix) ||
        desc.includes(` ${normalized},`) ||
        desc.includes(` ${normalized}.`) ||
        desc.includes(` ${normalized} —`)
      );
    })
    .map((item) => item.id);
}

function sha256(content) {
  return crypto.createHash("sha256").update(content, "utf8").digest("hex");
}

function classifyEnforcement(enforcedBy = []) {
  const hasConcrete = enforcedBy.some(
    (entry) => entry !== "Process" && !entry.startsWith("Scheduled: ")
  );
  if (hasConcrete) {
    return "concreteEnforced";
  }
  const hasScheduled = enforcedBy.some((entry) =>
    entry.startsWith("Scheduled: ")
  );
  if (hasScheduled) {
    return "scheduledOnly";
  }
  return "processOnly";
}

function isActiveAdr(adr) {
  return adr.status === "Accepted" || adr.status === "Amended";
}

function buildAnnotations(streamId, meta, extra = {}) {
  const annotations = {
    stream: streamId,
    category: "steer-governance",
    managedBy: MANAGED_BY,
    repository: REPOSITORY_SLUG,
    ...extra,
  };
  if (meta.gitSha) {
    annotations.gitSha = String(meta.gitSha);
  }
  if (meta.branch) {
    annotations.branch = String(meta.branch);
  }
  return annotations;
}

export function collectAdrGovernance(repoRoot, meta) {
  const registryRelPath = "docs/adr/adr-registry.json";
  const registryPath = path.join(repoRoot, registryRelPath);
  const raw = fs.readFileSync(registryPath, "utf8");
  const registry = JSON.parse(raw);

  const adrs = Array.isArray(registry.adrs) ? registry.adrs : [];
  const activeAdrs = adrs.filter(isActiveAdr);

  const byScope = {};
  const processOnlyActiveAdrs = [];

  for (const adr of activeAdrs) {
    const bucket = classifyEnforcement(adr.enforcedBy);
    const scopes =
      Array.isArray(adr.scope) && adr.scope.length > 0
        ? adr.scope
        : ["Unscoped"];

    for (const scope of scopes) {
      if (!byScope[scope]) {
        byScope[scope] = {
          active: 0,
          concreteEnforced: 0,
          scheduledOnly: 0,
          processOnly: 0,
        };
      }
      byScope[scope].active += 1;
      byScope[scope][bucket] += 1;
    }

    if (bucket === "processOnly") {
      processOnlyActiveAdrs.push({
        id: adr.id,
        title: adr.title,
        path: adr.path,
        status: adr.status,
        scope: scopes,
        gxpImpact: adr.gxpImpact ?? [],
        enforcedBy: adr.enforcedBy ?? [],
      });
    }
  }

  const sortedByScope = Object.fromEntries(
    Object.entries(byScope).sort(([a], [b]) => a.localeCompare(b))
  );

  const recentActiveAdrs = [...activeAdrs]
    .sort((left, right) => {
      const rightDate = right.lastRevised || right.date || "";
      const leftDate = left.lastRevised || left.date || "";
      if (rightDate !== leftDate) {
        return rightDate.localeCompare(leftDate);
      }
      return String(left.id).localeCompare(String(right.id));
    })
    .slice(0, 25)
    .map((adr) => ({
      id: adr.id,
      title: adr.title,
      path: adr.path,
      date: adr.date,
      lastRevised: adr.lastRevised,
      status: adr.status,
      scope: adr.scope ?? [],
      gxpImpact: adr.gxpImpact ?? [],
      enforcement: classifyEnforcement(adr.enforcedBy),
    }));

  const summary = registry.summary ?? {};
  const description =
    `Cadence Clinical Steer: ADR governance & enforcement coverage snapshot ` +
    `(${summary.total ?? adrs.length} total, ${summary.active ?? activeAdrs.length} active, ` +
    `${summary.activeWithConcreteEnforcement ?? 0} concrete-enforced, ` +
    `${summary.enforcementCoveragePercent ?? 0}% coverage).`;

  return {
    dataSource: "cadence-adr-governance",
    description,
    schema: "application/json",
    annotations: buildAnnotations("adr-governance", meta, {
      sourceSha256: sha256(raw).slice(0, 16),
    }),
    data: {
      source: registryRelPath,
      collectedAt: meta.collectedAt,
      git: {
        sha: meta.gitSha ?? null,
        branch: meta.branch ?? null,
      },
      summary,
      byScope: sortedByScope,
      processOnlyActiveAdrs,
      recentActiveAdrs,
    },
  };
}

export function discoverProductCharterPaths(repoRoot) {
  const productsDir = path.join(repoRoot, "products");
  if (!fs.existsSync(productsDir)) {
    return [];
  }
  return fs
    .readdirSync(productsDir, { withFileTypes: true })
    .filter((entry) => entry.isDirectory())
    .map((entry) => path.posix.join("products", entry.name, "PRODUCT.md"))
    .filter((relPath) => fs.existsSync(path.join(repoRoot, relPath)))
    .sort((left, right) => left.localeCompare(right));
}

export function collectDocumentBundle(repoRoot, meta, options) {
  const { streamId, dataSource, title, paths } = options;
  const documents = [];

  for (const relPath of paths) {
    const absPath = path.join(repoRoot, relPath);
    if (!fs.existsSync(absPath)) {
      throw new Error(`Missing Steer governance source file: ${relPath}`);
    }
    const content = fs.readFileSync(absPath, "utf8");
    documents.push({
      path: relPath,
      sha256: sha256(content),
      bytes: Buffer.byteLength(content, "utf8"),
      lines: content.split(/\r?\n/).length,
      content,
    });
  }

  const bundleSha256 = sha256(
    documents.map((doc) => `${doc.path}:${doc.sha256}`).join("\n")
  );
  const totalBytes = documents.reduce((sum, doc) => sum + doc.bytes, 0);

  return {
    dataSource,
    description:
      `Cadence Clinical Steer: ${title} ` +
      `(${documents.length} documents, ${totalBytes} bytes, sha256:${bundleSha256.slice(0, 12)}).`,
    schema: "application/json",
    annotations: buildAnnotations(streamId, meta, {
      bundleSha256: bundleSha256.slice(0, 16),
      documentCount: String(documents.length),
    }),
    data: {
      bundle: streamId,
      collectedAt: meta.collectedAt,
      git: {
        sha: meta.gitSha ?? null,
        branch: meta.branch ?? null,
      },
      documentCount: documents.length,
      totalBytes,
      bundleSha256,
      documents,
    },
  };
}

export const STREAMS = [
  {
    id: "adr-governance",
    dataSource: "cadence-adr-governance",
    summary:
      "ADR enforcement coverage, scope breakdown, process-only gaps, and recent active ADRs from docs/adr/adr-registry.json",
    collect: (repoRoot, meta) => collectAdrGovernance(repoRoot, meta),
  },
  {
    id: "steer-foundation-docs",
    dataSource: "cadence-steer-foundation",
    summary:
      "Distilled foundation Steer documents (AGENTS.md, DESIGN.md, docs/product-matrix.md)",
    collect: (repoRoot, meta) =>
      collectDocumentBundle(repoRoot, meta, {
        streamId: "steer-foundation-docs",
        dataSource: "cadence-steer-foundation",
        title: "Foundation lock governance and visual contract bundle",
        paths: FOUNDATION_DOC_PATHS,
      }),
  },
  {
    id: "steer-parity-queue",
    dataSource: "cadence-steer-parity-queue",
    summary:
      "Clean-room parity scorecard, Loop-Mapped Next-Up Build Queue, and Protection Ledger (docs/parity/README.md, protection-ledger.md)",
    collect: (repoRoot, meta) =>
      collectDocumentBundle(repoRoot, meta, {
        streamId: "steer-parity-queue",
        dataSource: "cadence-steer-parity-queue",
        title: "Clean-room parity Next-Up Queue and protection ledger",
        paths: PARITY_QUEUE_PATHS,
      }),
  },
  {
    id: "steer-product-charters",
    dataSource: "cadence-steer-products",
    summary:
      "All 8 product charters discovered from products/*/PRODUCT.md (Blueprint, Folio, Atlas, Beacon, Assure, Allocate, Vigil, Lens)",
    collect: (repoRoot, meta) =>
      collectDocumentBundle(repoRoot, meta, {
        streamId: "steer-product-charters",
        dataSource: "cadence-steer-products",
        title: "2+8 product charters (products/*/PRODUCT.md)",
        paths: discoverProductCharterPaths(repoRoot),
      }),
  },
];

export function validateContextPayload(payload, bodySchema) {
  if (!payload || typeof payload !== "object" || Array.isArray(payload)) {
    throw new Error("Context payload must be a JSON object.");
  }

  const allowedKeys = new Set(Object.keys(bodySchema?.properties ?? {}));
  const requiredKeys = bodySchema?.required ?? ["data", "description"];

  for (const key of requiredKeys) {
    if (payload[key] === undefined || payload[key] === null) {
      throw new Error(`Context payload is missing required field: ${key}`);
    }
  }

  if (bodySchema?.additionalProperties === false && allowedKeys.size > 0) {
    for (const key of Object.keys(payload)) {
      if (!allowedKeys.has(key)) {
        throw new Error(
          `Context payload contains disallowed property "${key}" (allowed: ${[...allowedKeys].join(", ")}).`
        );
      }
    }
  }

  if (
    typeof payload.description !== "string" ||
    payload.description.trim().length === 0
  ) {
    throw new Error("Context payload description must be a non-empty string.");
  }

  if (
    payload.dataSource !== undefined &&
    (typeof payload.dataSource !== "string" ||
      payload.dataSource.trim().length === 0)
  ) {
    throw new Error("Context payload dataSource must be a non-empty string.");
  }

  if (payload.annotations !== undefined) {
    if (
      !payload.annotations ||
      typeof payload.annotations !== "object" ||
      Array.isArray(payload.annotations)
    ) {
      throw new Error(
        "Context payload annotations must be a string-to-string object."
      );
    }
    for (const [key, value] of Object.entries(payload.annotations)) {
      if (typeof value !== "string") {
        throw new Error(
          `Context payload annotations.${key} must be a string (received ${typeof value}).`
        );
      }
    }
  }

  const serializedData =
    typeof payload.data === "string"
      ? payload.data
      : JSON.stringify(payload.data);
  if (
    !serializedData ||
    Buffer.byteLength(serializedData, "utf8") > MAX_CONTEXT_DATA_BYTES
  ) {
    throw new Error("Context payload data must be non-empty and under 10 MB.");
  }

  const serializedPayloadBytes = Buffer.byteLength(
    JSON.stringify(payload),
    "utf8"
  );
  if (serializedPayloadBytes > MAX_CLI_JSON_BYTES) {
    throw new Error(
      `Serialized payload is ${serializedPayloadBytes} bytes, exceeding the safe cross-platform CLI argument limit (${MAX_CLI_JSON_BYTES} bytes). Split this stream into smaller bundles.`
    );
  }
}

export function findExistingContextId(existingContexts, stream) {
  if (!Array.isArray(existingContexts)) {
    return null;
  }

  const byAnnotation = existingContexts.find(
    (item) =>
      item?.annotations?.stream === stream.id &&
      (!item.annotations.managedBy || item.annotations.managedBy === MANAGED_BY)
  );
  if (byAnnotation?.id) {
    return byAnnotation.id;
  }

  const byDataSource = existingContexts.find(
    (item) => item?.dataSource === stream.dataSource
  );
  return byDataSource?.id ?? null;
}

export function planSyncActions(collectedItems, existingContexts) {
  return collectedItems.map(({ stream, payload }) => {
    const contextId = findExistingContextId(existingContexts, stream);
    return {
      stream,
      payload,
      verb: contextId ? "edit" : "create",
      contextId,
    };
  });
}

export function parseArgs(argv) {
  const options = {
    dryRun: false,
    standingFiles: false,
    streams: [],
    workspace: null,
    expireDays: null,
    uploadFile: null,
    uploadName: null,
    uploadDescription: null,
    json: false,
    list: false,
    help: false,
  };

  for (let index = 0; index < argv.length; index += 1) {
    const arg = argv[index];
    if (arg === "--dry-run") {
      options.dryRun = true;
    } else if (arg === "--standing-files") {
      options.standingFiles = true;
    } else if (arg === "--json") {
      options.json = true;
    } else if (arg === "--list") {
      options.list = true;
    } else if (arg === "--help" || arg === "-h") {
      options.help = true;
    } else if (arg === "--stream" || arg === "-s") {
      const value = argv[index + 1];
      if (!value) {
        throw new Error("--stream requires a value.");
      }
      index += 1;
      for (const part of value.split(",")) {
        const trimmed = part.trim();
        if (trimmed) {
          options.streams.push(trimmed);
        }
      }
    } else if (arg.startsWith("--stream=")) {
      for (const part of arg.slice("--stream=".length).split(",")) {
        const trimmed = part.trim();
        if (trimmed) {
          options.streams.push(trimmed);
        }
      }
    } else if (arg === "--workspace" || arg === "-w") {
      const value = argv[index + 1];
      if (!value) {
        throw new Error("--workspace requires a value.");
      }
      index += 1;
      options.workspace = value;
    } else if (arg.startsWith("--workspace=")) {
      options.workspace = arg.slice("--workspace=".length);
    } else if (arg === "--expire-days") {
      const value = argv[index + 1];
      const parsed = Number(value);
      if (!Number.isFinite(parsed) || parsed <= 0) {
        throw new Error("--expire-days must be a positive number.");
      }
      index += 1;
      options.expireDays = parsed;
    } else if (arg === "--upload-file") {
      const value = argv[index + 1];
      if (!value) {
        throw new Error("--upload-file requires a file path.");
      }
      index += 1;
      options.uploadFile = value;
    } else if (arg === "--name") {
      const value = argv[index + 1];
      if (!value) {
        throw new Error("--name requires a value.");
      }
      index += 1;
      options.uploadName = value;
    } else if (arg === "--description") {
      const value = argv[index + 1];
      if (!value) {
        throw new Error("--description requires a value.");
      }
      index += 1;
      options.uploadDescription = value;
    } else {
      throw new Error(`Unknown argument: ${arg}`);
    }
  }

  return options;
}

function defaultExecStitch(args, cwd) {
  const command = process.platform === "win32" ? "stitch.cmd" : "stitch";
  const stdout = execFileSync(command, args, {
    cwd,
    encoding: "utf8",
    maxBuffer: 16 * 1024 * 1024,
    shell: process.platform === "win32",
  });
  return JSON.parse(stdout);
}

function defaultGetGitMeta(repoRoot) {
  const safeGit = (args) => {
    try {
      return execFileSync("git", args, {
        cwd: repoRoot,
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
      }).trim();
    } catch {
      return null;
    }
  };

  return {
    gitSha:
      process.env.GITHUB_SHA?.slice(0, 12) ||
      safeGit(["rev-parse", "--short=12", "HEAD"]),
    branch:
      process.env.GITHUB_REF_NAME ||
      safeGit(["rev-parse", "--abbrev-ref", "HEAD"]),
    collectedAt: new Date().toISOString(),
  };
}

function resolveStreams(requestedIds) {
  if (!requestedIds || requestedIds.length === 0) {
    return STREAMS;
  }
  const byId = new Map(STREAMS.map((stream) => [stream.id, stream]));
  return requestedIds.map((id) => {
    const stream = byId.get(id);
    if (!stream) {
      throw new Error(
        `Unknown stream "${id}". Available streams: ${STREAMS.map((s) => s.id).join(", ")}`
      );
    }
    return stream;
  });
}

function applyWorkspaceFlag(args, workspace) {
  if (workspace) {
    return [...args, "-w", workspace];
  }
  return args;
}

export function runSync(options, deps = {}) {
  const repoRoot = options.repoRoot;
  const execStitch =
    deps.execStitch ?? ((args) => defaultExecStitch(args, repoRoot));
  const getGitMeta = deps.getGitMeta ?? (() => defaultGetGitMeta(repoRoot));
  const workspace = options.workspace || process.env.STITCH_WORKSPACE || null;

  if (options.uploadFile) {
    const normalizedRel = assertAllowedStandingPath(options.uploadFile);
    const targetPath = path.resolve(repoRoot, normalizedRel);
    if (!fs.existsSync(targetPath)) {
      throw new Error(`Upload file not found: ${options.uploadFile}`);
    }
    let args = ["upload", "file", targetPath, "--json"];
    if (options.uploadName) {
      args.push("--name", options.uploadName);
    }
    if (options.uploadDescription) {
      args.push("--description", options.uploadDescription);
    }
    if (options.dryRun) {
      args.push("--dry-run");
    }
    args = applyWorkspaceFlag(args, workspace);
    const response = execStitch(args);
    return {
      mode: "upload-file",
      dryRun: Boolean(options.dryRun),
      file: path.relative(repoRoot, targetPath),
      response,
    };
  }

  if (options.standingFiles) {
    let existingContexts = [];
    let lookupWarning = null;
    try {
      const listArgs = applyWorkspaceFlag(
        [
          "find",
          "contexts",
          "--fields",
          "id,dataSource,annotations,description",
          "--limit",
          "100",
          "--json",
        ],
        workspace
      );
      const listed = execStitch(listArgs);
      existingContexts = listed?.data?.items ?? [];
    } catch (error) {
      if (!options.dryRun) {
        throw error;
      }
      lookupWarning =
        "Skipped existing context lookup during dry-run (not authenticated or offline); planning as create.";
    }

    const meta = getGitMeta();
    const specs = discoverStandingFileSpecs(repoRoot);
    const results = [];

    for (const spec of specs) {
      const absPath = path.resolve(repoRoot, spec.path);
      if (!fs.existsSync(absPath)) {
        throw new Error(`Missing standing Steer file: ${spec.path}`);
      }
      const supersededIds = findMatchingStandingContextIds(
        existingContexts,
        spec.path
      );
      const description = `Cadence Clinical Phase 6B v2 Steer: ${spec.path} — ${spec.summary}`;
      let uploadArgs = [
        "upload",
        "file",
        absPath,
        "--name",
        spec.path,
        "--description",
        description,
        "--json",
      ];
      if (options.dryRun) {
        uploadArgs.push("--dry-run");
      }
      uploadArgs = applyWorkspaceFlag(uploadArgs, workspace);
      const uploadResponse = execStitch(uploadArgs);
      const newContextId = uploadResponse?.data?.id ?? null;

      const deletedIds = [];
      for (const oldId of supersededIds) {
        if (oldId === newContextId) continue;
        let deleteArgs = [
          "delete",
          "context",
          "--id",
          oldId,
          "--yes",
          "--json",
        ];
        if (options.dryRun) {
          deleteArgs.push("--dry-run");
        }
        deleteArgs = applyWorkspaceFlag(deleteArgs, workspace);
        execStitch(deleteArgs);
        deletedIds.push(oldId);
      }

      results.push({
        file: spec.path,
        verb: supersededIds.length > 0 ? "replace" : "upload",
        contextId: newContextId,
        supersededIds: deletedIds,
        status: options.dryRun ? "dry-run" : "synced",
      });
    }

    return {
      mode: "standing-files",
      dryRun: Boolean(options.dryRun),
      workspace,
      git: {
        sha: meta.gitSha,
        branch: meta.branch,
      },
      collectedAt: meta.collectedAt,
      lookupWarning,
      results,
    };
  }

  const schemaDoc = execStitch(["create", "context", "--schema"]);
  const bodySchema = schemaDoc?.properties?.body;
  if (!bodySchema) {
    throw new Error(
      "Unable to introspect body schema from `stitch create context --schema`."
    );
  }

  let existingContexts = [];
  let lookupWarning = null;
  try {
    const listArgs = applyWorkspaceFlag(
      [
        "find",
        "contexts",
        "--fields",
        "id,dataSource,annotations,description",
        "--limit",
        "100",
        "--json",
      ],
      workspace
    );
    const listed = execStitch(listArgs);
    existingContexts = listed?.data?.items ?? [];
  } catch (error) {
    if (!options.dryRun) {
      throw error;
    }
    lookupWarning =
      "Skipped existing context lookup during dry-run (not authenticated or offline); planning as create.";
  }

  const meta = getGitMeta();
  const expireTime = options.expireDays
    ? new Date(
        Date.parse(meta.collectedAt) + options.expireDays * 24 * 60 * 60 * 1000
      ).toISOString()
    : null;

  const selectedStreams = resolveStreams(options.streams);
  const collected = selectedStreams.map((stream) => {
    const payload = stream.collect(repoRoot, meta);
    if (expireTime) {
      payload.expireTime = expireTime;
    }
    validateContextPayload(payload, bodySchema);
    return { stream, payload };
  });

  const planned = planSyncActions(collected, existingContexts);
  const results = [];

  for (const action of planned) {
    const jsonPayload = JSON.stringify(action.payload);
    let args =
      action.verb === "edit"
        ? ["edit", "context", action.contextId, "--json", jsonPayload]
        : ["create", "context", "--json", jsonPayload];

    if (options.dryRun) {
      args.push("--dry-run");
    }
    args = applyWorkspaceFlag(args, workspace);

    const response = execStitch(args);
    results.push({
      stream: action.stream.id,
      dataSource: action.stream.dataSource,
      verb: action.verb,
      contextId: response?.data?.id ?? action.contextId ?? null,
      payloadBytes: Buffer.byteLength(jsonPayload, "utf8"),
      description: action.payload.description,
      status: options.dryRun ? "dry-run" : "synced",
    });
  }

  return {
    mode: "context-sync",
    dryRun: Boolean(options.dryRun),
    workspace,
    git: {
      sha: meta.gitSha,
      branch: meta.branch,
    },
    collectedAt: meta.collectedAt,
    lookupWarning,
    results,
  };
}

function printHelp() {
  console.log(`Cadence Clinical — Stitch Loop Steer Sync

Usage:
  pnpm stitch:sync:dry-run                  Validate payloads and preview create/edit calls
  pnpm stitch:sync                          Refresh rolling Steer snapshots in Stitch Loop
  node scripts/stitch-sync.mjs [options]

Options:
  --dry-run                  Validate schema and preview requests without sending live data
  --stream, -s <names>       Comma-separated stream IDs (repeatable)
  --workspace, -w <id>       Override workspace ID (default: .stitch.json or STITCH_WORKSPACE)
  --expire-days <days>       Optional TTL in days for expireTime
  --upload-file <path>       Upload a single local file via 'stitch upload file'
  --name <name>              Display name for --upload-file
  --description <text>       Description for --upload-file
  --list                     List available data streams
  --json                     Emit machine-readable JSON output
  --help, -h                 Show this help text

Streams:
${STREAMS.map((s) => `  ${s.id.padEnd(24)} ${s.summary}`).join("\n")}`);
}

function printReport(report) {
  if (report.mode === "upload-file") {
    console.log(`${report.dryRun ? "[DRY-RUN]" : "[UPLOADED]"} ${report.file}`);
    return;
  }

  if (report.mode === "standing-files") {
    const header = report.dryRun
      ? "Stitch Loop Standing Files Sync (DRY RUN)"
      : "Stitch Loop Standing Files Sync";
    console.log(header);
    console.log("=".repeat(header.length));
    if (report.lookupWarning) {
      console.log(`Note: ${report.lookupWarning}`);
    }
    for (const item of report.results) {
      const verbLabel = item.verb.toUpperCase().padEnd(7);
      const pruned = item.supersededIds.length
        ? ` (pruned ${item.supersededIds.length})`
        : "";
      console.log(`  ${verbLabel}  ${item.file}${pruned}`);
    }
    console.log(
      `\n${report.results.length} standing file(s) ${report.dryRun ? "validated (dry-run)" : "synced in-place"} from ${report.git.branch ?? "HEAD"}@${report.git.sha ?? "unknown"}.`
    );
    return;
  }

  const header = report.dryRun
    ? "Stitch Loop Steer Sync (DRY RUN)"
    : "Stitch Loop Steer Sync";
  console.log(header);
  console.log("=".repeat(header.length));
  if (report.lookupWarning) {
    console.log(`Note: ${report.lookupWarning}`);
  }
  for (const item of report.results) {
    const verbLabel = item.verb.toUpperCase().padEnd(6);
    const idLabel = item.contextId ?? "(new)";
    const kb = (item.payloadBytes / 1024).toFixed(1).padStart(5);
    console.log(
      `  ${verbLabel}  ${item.stream.padEnd(24)}  ${kb} KB  ${idLabel}`
    );
  }
  console.log(
    `\n${report.results.length} stream(s) ${report.dryRun ? "validated (dry-run)" : "synced"} from ${report.git.branch ?? "HEAD"}@${report.git.sha ?? "unknown"}.`
  );
}

const isDirectExecution =
  process.argv[1] &&
  path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);

if (isDirectExecution) {
  try {
    const cliOptions = parseArgs(process.argv.slice(2));
    if (cliOptions.help) {
      printHelp();
      process.exit(0);
    }
    if (cliOptions.list) {
      if (cliOptions.json) {
        console.log(
          JSON.stringify(
            STREAMS.map(({ id, dataSource, summary }) => ({
              id,
              dataSource,
              summary,
            })),
            null,
            2
          )
        );
      } else {
        for (const stream of STREAMS) {
          console.log(
            `${stream.id.padEnd(24)} ${stream.dataSource.padEnd(26)} ${stream.summary}`
          );
        }
      }
      process.exit(0);
    }

    const repoRoot = path.resolve(
      path.dirname(fileURLToPath(import.meta.url)),
      ".."
    );
    const report = runSync({ ...cliOptions, repoRoot });

    if (cliOptions.json) {
      console.log(JSON.stringify(report, null, 2));
    } else {
      printReport(report);
    }
  } catch (error) {
    console.error(`stitch-sync error: ${error.message}`);
    process.exit(1);
  }
}
