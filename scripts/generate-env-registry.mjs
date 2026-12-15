import { existsSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const root = new URL("../", import.meta.url);
const envDir = "docs/env";
const manifestFile = `${envDir}/manifest.json`;
const ALLOWLIST_SUFFIX = " # pragma: allowlist secret";
const CONCRETE_KEY_RE = /^[A-Za-z_][A-Za-z0-9_]*$/;

const readFrom = (repoRoot, file) =>
  readFileSync(new URL(file, repoRoot), "utf8");
const writeTo = (repoRoot, file, content) =>
  writeFileSync(new URL(file, repoRoot), content, "utf8");

function stripAllowlistSuffix(value) {
  if (typeof value !== "string") return "";
  return value.endsWith(ALLOWLIST_SUFFIX)
    ? value.slice(0, -ALLOWLIST_SUFFIX.length)
    : value;
}

function isPatternKey(key) {
  return (
    !key ||
    key.includes("<") ||
    key.includes(">") ||
    key.includes("*") ||
    key.startsWith("__")
  );
}

function entryConcreteKeys(entry) {
  if (Array.isArray(entry.keys)) {
    return entry.keys;
  }
  if (typeof entry.key === "string" && !isPatternKey(entry.key)) {
    return [entry.key];
  }
  return [];
}

function allShardEntries(shard) {
  const list = [];
  if (Array.isArray(shard.entries)) {
    list.push(...shard.entries);
  }
  if (Array.isArray(shard.tables)) {
    for (const table of shard.tables) {
      if (Array.isArray(table.entries)) {
        list.push(...table.entries);
      }
    }
  }
  if (Array.isArray(shard.subsections)) {
    for (const subsection of shard.subsections) {
      if (Array.isArray(subsection.entries)) {
        list.push(...subsection.entries);
      }
    }
  }
  return list;
}

function loadEnvShards(repoRoot = root) {
  const manifestUrl = new URL(manifestFile, repoRoot);
  if (!existsSync(manifestUrl)) {
    throw new Error(`Missing environment variable manifest: ${manifestFile}`);
  }
  const manifest = JSON.parse(readFrom(repoRoot, manifestFile));
  if (
    !manifest ||
    typeof manifest !== "object" ||
    !Array.isArray(manifest.domains) ||
    manifest.domains.length === 0
  ) {
    throw new Error(
      `Invalid environment variable manifest ${manifestFile}: expected non-empty "domains" array.`
    );
  }

  const uniqueDomains = new Set();
  for (const domain of manifest.domains) {
    if (typeof domain !== "string" || !/^[a-z0-9-]+$/.test(domain)) {
      throw new Error(`Invalid domain name "${domain}" in ${manifestFile}.`);
    }
    if (uniqueDomains.has(domain)) {
      throw new Error(`Duplicate domain "${domain}" in ${manifestFile}.`);
    }
    uniqueDomains.add(domain);
  }

  const dirUrl = new URL(`${envDir}/`, repoRoot);
  const dirEntries = readdirSync(dirUrl, { withFileTypes: true });
  const nonJson = dirEntries
    .filter((entry) => !entry.isFile() || !entry.name.endsWith(".json"))
    .map((entry) => entry.name)
    .sort();
  if (nonJson.length > 0) {
    throw new Error(
      `Unexpected non-JSON entries in ${envDir}: ${nonJson.join(", ")}`
    );
  }

  const actualFiles = dirEntries.map((entry) => entry.name).sort();
  const expectedFiles = [
    "manifest.json",
    ...manifest.domains.map((domain) => `${domain}.json`),
  ].sort();
  const missing = expectedFiles.filter((file) => !actualFiles.includes(file));
  const unexpected = actualFiles.filter(
    (file) => !expectedFiles.includes(file)
  );
  if (missing.length > 0 || unexpected.length > 0) {
    const details = [
      missing.length > 0 ? `missing=[${missing.join(", ")}]` : null,
      unexpected.length > 0 ? `unexpected=[${unexpected.join(", ")}]` : null,
    ]
      .filter(Boolean)
      .join("; ");
    throw new Error(`Invalid env shard set in ${envDir}: ${details}`);
  }

  const shards = [];
  const shardsByDomain = new Map();
  const seenKeys = new Map();
  const activeEnvKeys = new Set();

  for (const domain of manifest.domains) {
    const shardPath = `${envDir}/${domain}.json`;
    const shard = JSON.parse(readFrom(repoRoot, shardPath));
    if (!shard || typeof shard !== "object") {
      throw new Error(`Expected JSON object in ${shardPath}.`);
    }
    if (shard.domain !== domain) {
      throw new Error(
        `Shard domain mismatch in ${shardPath}: expected "${domain}", found "${shard.domain}".`
      );
    }
    if (typeof shard.title !== "string" || shard.title.trim().length === 0) {
      throw new Error(`Missing non-empty "title" in ${shardPath}.`);
    }

    for (const entry of allShardEntries(shard)) {
      if (
        !entry ||
        typeof entry !== "object" ||
        typeof entry.key !== "string" ||
        entry.key.trim().length === 0
      ) {
        throw new Error(`Invalid entry without string "key" in ${shardPath}.`);
      }
      const concrete = entryConcreteKeys(entry);
      for (const key of concrete) {
        if (!CONCRETE_KEY_RE.test(key)) {
          throw new Error(
            `Invalid concrete environment variable key "${key}" in ${shardPath}.`
          );
        }
        const prev = seenKeys.get(key);
        if (prev) {
          throw new Error(
            `Duplicate environment variable key "${key}" found in ${prev} and ${shardPath}.`
          );
        }
        seenKeys.set(key, shardPath);
        if (entry.include_in_env_example !== false && !entry.commented_out) {
          activeEnvKeys.add(key);
        }
      }
    }

    shards.push(shard);
    shardsByDomain.set(domain, shard);
  }

  return {
    manifest,
    shards,
    shardsByDomain,
    concreteKeys: new Set(seenKeys.keys()),
    activeEnvKeys,
  };
}

function renderMarkdownTable(columns, entries) {
  const fieldForColumn = (entry, col) => {
    switch (col) {
      case "Key":
        return entry.doc_key ?? `\`${entry.key}\``;
      case "Read by":
        return entry.read_by ?? "";
      case "Default":
        return entry.default ?? "";
      case "Required":
        return entry.required ?? "";
      case "Default port":
        return String(entry.default_port ?? "");
      case "Purpose":
        return entry.purpose ?? "";
      default:
        throw new Error(`Unsupported markdown table column: "${col}"`);
    }
  };

  const rows = entries.map((entry) =>
    columns.map((col) => fieldForColumn(entry, col))
  );
  const widths = columns.map((col, idx) =>
    Math.max(3, col.length, ...rows.map((row) => row[idx].length))
  );
  const formatRow = (cells) =>
    `| ${cells.map((cell, idx) => cell.padEnd(widths[idx])).join(" | ")} |`;
  const separator = `| ${widths.map((w) => "-".repeat(w)).join(" | ")} |`;

  return [formatRow(columns), separator, ...rows.map(formatRow)].join("\n");
}

function renderMarkdownDoc(manifest, shards) {
  const blocks = [`# ${manifest.doc_title}`];
  for (const para of manifest.doc_intro ?? []) {
    blocks.push(para);
  }

  for (const shard of shards) {
    blocks.push(`## ${shard.title}`);
    for (const para of shard.prose ?? []) {
      blocks.push(para);
    }
    if (Array.isArray(shard.columns) && Array.isArray(shard.entries)) {
      blocks.push(renderMarkdownTable(shard.columns, shard.entries));
    }
    for (const table of shard.tables ?? []) {
      for (const para of table.prose ?? []) {
        blocks.push(para);
      }
      blocks.push(renderMarkdownTable(table.columns, table.entries));
    }
    for (const sub of shard.subsections ?? []) {
      blocks.push(`### ${sub.heading}`);
      blocks.push(
        sub.entries
          .map((entry) => `- \`${entry.key}\`: ${entry.description}`)
          .join("\n")
      );
    }
  }

  return `${blocks.join("\n\n")}\n`;
}

function collectEnvItems(shards) {
  const itemsByKey = new Map();
  const itemsByDomain = new Map();

  for (const shard of shards) {
    const domainItems = [];
    for (const entry of allShardEntries(shard)) {
      if (entry.include_in_env_example === false) {
        continue;
      }
      if (entry.commented_out) {
        const envKey = entry.commented_out_key ?? entry.key;
        const item = {
          key: envKey,
          value: stripAllowlistSuffix(entry.example_value ?? ""),
          comments: Array.isArray(entry.example_comment)
            ? entry.example_comment
            : entry.example_comment
              ? [entry.example_comment]
              : [],
          commented_out: true,
          allowlist_secret: Boolean(entry.allowlist_secret),
          env_blank_before: Boolean(entry.env_blank_before),
          domain: shard.domain,
        };
        itemsByKey.set(envKey, item);
        domainItems.push(envKey);
        continue;
      }

      const concrete = entryConcreteKeys(entry);
      for (const key of concrete) {
        const rawVal =
          entry.example_value && typeof entry.example_value === "object"
            ? (entry.example_value[key] ?? "")
            : (entry.example_value ?? "");
        const rawComment =
          entry.example_comment &&
          !Array.isArray(entry.example_comment) &&
          typeof entry.example_comment === "object"
            ? entry.example_comment[key]
            : entry.example_comment;
        const comments = Array.isArray(rawComment)
          ? rawComment
          : rawComment
            ? [rawComment]
            : [];
        const allowlist =
          typeof entry.allowlist_secret === "object" &&
          entry.allowlist_secret !== null
            ? Boolean(entry.allowlist_secret[key])
            : Boolean(entry.allowlist_secret);
        const blankBefore =
          typeof entry.env_blank_before === "object" &&
          entry.env_blank_before !== null
            ? Boolean(entry.env_blank_before[key])
            : Boolean(entry.env_blank_before);

        const item = {
          key,
          value: stripAllowlistSuffix(rawVal),
          comments,
          commented_out: false,
          allowlist_secret: allowlist,
          env_blank_before: blankBefore,
          domain: shard.domain,
        };
        itemsByKey.set(key, item);
        domainItems.push(key);
      }
    }
    itemsByDomain.set(shard.domain, domainItems);
  }

  return { itemsByKey, itemsByDomain };
}

function renderEnvExample(manifest, shards, shardsByDomain) {
  const { itemsByKey, itemsByDomain } = collectEnvItems(shards);
  const sectionOrder = manifest.env_section_order ?? manifest.domains;
  const overrides = manifest.env_overrides ?? {};

  const explicitlyPlaced = new Set();
  for (const list of Object.values(overrides)) {
    for (const key of list) {
      explicitlyPlaced.add(key);
    }
  }

  const lines = [...(manifest.env_banner ?? [])];
  const emitted = new Set();

  for (const domain of sectionOrder) {
    const shard = shardsByDomain.get(domain);
    if (!shard) {
      throw new Error(
        `Unknown domain "${domain}" in manifest.env_section_order.`
      );
    }

    if (Array.isArray(shard.env_header) && shard.env_header.length > 0) {
      lines.push("");
      lines.push(
        "# ------------------------------------------------------------------------------"
      );
      for (const h of shard.env_header) {
        lines.push(`# ${h}`);
      }
      lines.push(
        "# ------------------------------------------------------------------------------"
      );
    }

    for (const introLine of shard.env_intro ?? []) {
      lines.push(`# ${introLine}`);
    }

    const keysToEmit = [];
    if (Array.isArray(overrides[domain])) {
      for (const key of overrides[domain]) {
        keysToEmit.push(key);
      }
    }
    for (const key of itemsByDomain.get(domain) ?? []) {
      if (!explicitlyPlaced.has(key)) {
        keysToEmit.push(key);
      }
    }

    for (const key of keysToEmit) {
      if (emitted.has(key)) continue;
      const item = itemsByKey.get(key);
      if (!item) {
        throw new Error(
          `manifest.env_overrides references unknown key "${key}" in section "${domain}".`
        );
      }
      emitted.add(key);
      if (item.env_blank_before) {
        lines.push("");
      }
      for (const comment of item.comments) {
        lines.push(comment.length === 0 ? "#" : `# ${comment}`);
      }
      const prefix = item.commented_out ? "# " : "";
      const suffix = item.allowlist_secret ? ALLOWLIST_SUFFIX : "";
      lines.push(`${prefix}${item.key}=${item.value}${suffix}`);
    }
  }

  return `${lines.join("\n")}\n`;
}

function renderEnvRegistry(repoRoot = root) {
  const loaded = loadEnvShards(repoRoot);
  const envDoc = renderMarkdownDoc(loaded.manifest, loaded.shards);
  const envExample = renderEnvExample(
    loaded.manifest,
    loaded.shards,
    loaded.shardsByDomain
  );
  return {
    ...loaded,
    envDoc,
    envExample,
  };
}

function main(args = process.argv.slice(2), repoRoot = root) {
  if (
    args.length > 1 ||
    (args.length && !["--check", "--dry-run"].includes(args[0]))
  ) {
    throw new Error(
      "Usage: node scripts/generate-env-registry.mjs [--check|--dry-run]"
    );
  }

  const { envExample, envDoc } = renderEnvRegistry(repoRoot);
  const outputs = [
    [".env.example", envExample],
    ["docs/ENVIRONMENT_VARIABLES.md", envDoc],
  ];

  if (args[0] === "--dry-run") {
    for (const [file, content] of outputs) {
      if (typeof content !== "string" || content.trim().length === 0) {
        throw new Error(`Empty rendered env registry output: ${file}`);
      }
    }
  } else if (args[0] === "--check") {
    for (const [file, content] of outputs) {
      const fileUrl = new URL(file, repoRoot);
      if (!existsSync(fileUrl) || readFrom(repoRoot, file) !== content) {
        console.error(`Stale env registry output: ${file}`);
        process.exitCode = 1;
      }
    }
  } else {
    for (const [file, content] of outputs) {
      writeTo(repoRoot, file, content);
    }
  }
}

export { loadEnvShards, main, renderEnvRegistry };

const isMain =
  process.argv[1] &&
  path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain) {
  main();
}
