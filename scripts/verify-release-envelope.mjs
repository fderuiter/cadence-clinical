#!/usr/bin/env node
/**
 * Verifies digest-pinned release artifacts, target configuration revision binding,
 * post-qualification drift protection, version-overlap compatibility envelope, and
 * rollback readability (CORE-FEAT-756, CORE-FEAT-757, CORE-NFR-707).
 *
 * Usage:
 *   node scripts/verify-release-envelope.mjs --manifest <path> --qualified <path> --owner <owner> [--rollback-target <semver>]
 *   node scripts/verify-release-envelope.mjs --verify-release-assets <sha256sums-path> <asset-path...>
 *   node scripts/verify-release-envelope.mjs --self-test
 */

import fs from "node:fs";
import path from "node:path";
import process from "node:process";
import { fileURLToPath } from "node:url";

const SHA256_HEX = /^(?:sha256:)?[0-9a-f]{64}$/i;
const GIT_COMMIT_SHA = /^[0-9a-f]{40}$/i;
const SHA256SUMS_LINE = /^[0-9a-f]{64}\s+[* ]?(.+)$/i;
const RELEASE_TARGETS_CATALOG_PATH = fileURLToPath(
  new URL("./release-container-targets.json", import.meta.url)
);

function escapeRegExp(value) {
  return value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

export function loadReleaseContainerTargets(
  catalogPath = RELEASE_TARGETS_CATALOG_PATH
) {
  const resolved = path.resolve(catalogPath);
  if (!fs.existsSync(resolved)) {
    throw new Error(
      `Missing canonical release container targets catalog: '${catalogPath}'.`
    );
  }
  const parsed = JSON.parse(fs.readFileSync(resolved, "utf8"));
  if (!Array.isArray(parsed) || parsed.length === 0) {
    throw new Error(
      "Canonical release container targets catalog must be a non-empty JSON array."
    );
  }
  const targets = [];
  const seen = new Set();
  for (const entry of parsed) {
    if (
      !entry ||
      typeof entry !== "object" ||
      typeof entry.target !== "string" ||
      entry.target.trim().length === 0
    ) {
      throw new Error(
        "Every entry in release-container-targets.json must declare a non-empty string 'target'."
      );
    }
    const target = entry.target.trim();
    if (seen.has(target)) {
      throw new Error(
        `Duplicate target '${target}' in release-container-targets.json.`
      );
    }
    seen.add(target);
    targets.push(target);
  }
  return targets;
}

export const REQUIRED_RELEASE_TARGETS = loadReleaseContainerTargets();

export function parseSemVer(raw) {
  if (typeof raw !== "string") return null;
  const trimmed = raw.trim().replace(/^v/i, "").split(/[-+]/)[0];
  const parts = trimmed.split(".");
  if (parts.length !== 3) return null;
  const nums = parts.map((p) => (/^\d+$/.test(p) ? Number(p) : NaN));
  if (nums.some((n) => Number.isNaN(n))) return null;
  return {
    major: nums[0],
    minor: nums[1],
    patch: nums[2],
    raw: `${nums[0]}.${nums[1]}.${nums[2]}`,
  };
}

export function compareSemVer(a, b) {
  if (a.major !== b.major) return a.major - b.major;
  if (a.minor !== b.minor) return a.minor - b.minor;
  return a.patch - b.patch;
}

export function verifyReleaseEnvelope(
  manifest,
  qualified = null,
  rollbackTarget = null,
  options = {}
) {
  const errors = [];
  const requireQualified = options.requireQualified ?? true;
  const requiredTargets = options.requiredTargets ?? REQUIRED_RELEASE_TARGETS;
  const expectedOwner =
    typeof options.owner === "string" && options.owner.trim().length > 0
      ? options.owner.trim().toLowerCase()
      : null;

  if (!manifest || typeof manifest !== "object") {
    return {
      ok: false,
      errors: ["Release manifest must be a valid JSON object."],
    };
  }

  const {
    release_tag: releaseTag,
    source_commit: sourceCommit,
    image_digests: imageDigests,
    config_revision_id: configRevisionId,
    config_revision_sha256: configRevisionSha256,
    target_environment: targetEnvironment,
    compatibility_envelope: envelope,
  } = manifest;

  if (!releaseTag || !parseSemVer(releaseTag)) {
    errors.push(
      `Invalid or missing release_tag SemVer: '${releaseTag ?? ""}'.`
    );
  }

  if (
    !sourceCommit ||
    typeof sourceCommit !== "string" ||
    !GIT_COMMIT_SHA.test(sourceCommit)
  ) {
    errors.push(
      `source_commit must be a valid 40-character hex Git commit SHA (got '${sourceCommit ?? ""}').`
    );
  }

  if (!Array.isArray(imageDigests) || imageDigests.length === 0) {
    errors.push(
      "image_digests must contain digest-pinned GHCR references for all required release targets."
    );
  } else {
    const trimmedDigests = [];
    const requiredTargetSet = new Set(requiredTargets);
    for (const ref of imageDigests) {
      const trimmed = typeof ref === "string" ? ref.trim() : "";
      const refMatch =
        /^ghcr\.io\/[^/@]+\/cadence-([a-z0-9-]+)@sha256:[0-9a-f]{64}$/.exec(
          trimmed
        );
      if (!refMatch) {
        errors.push(`Unpinned or invalid container image reference: '${ref}'.`);
        continue;
      }
      const targetName = refMatch[1];
      trimmedDigests.push(trimmed);
      if (
        expectedOwner &&
        !trimmed.startsWith(`ghcr.io/${expectedOwner}/cadence-`)
      ) {
        errors.push(
          `Container image reference '${trimmed}' does not belong to expected GHCR owner 'ghcr.io/${expectedOwner}/'.`
        );
      }
      if (!requiredTargetSet.has(targetName)) {
        errors.push(
          `Uncatalogued container image target 'cadence-${targetName}' in '${trimmed}' is not declared in release-container-targets.json.`
        );
      }
    }

    const ownerPattern = expectedOwner ? escapeRegExp(expectedOwner) : "[^/@]+";
    const ownerSuffix = expectedOwner ? ` under ghcr.io/${expectedOwner}/` : "";
    for (const target of requiredTargets) {
      const targetPattern = new RegExp(
        `^ghcr\\.io/${ownerPattern}/cadence-${escapeRegExp(target)}@sha256:[0-9a-f]{64}$`
      );
      const matches = trimmedDigests.filter((entry) =>
        targetPattern.test(entry)
      );
      if (matches.length === 0) {
        errors.push(
          `Missing required container image digest for target '${target}'${ownerSuffix}.`
        );
      } else if (matches.length > 1) {
        errors.push(
          `Duplicate container image digest for target '${target}'${ownerSuffix} (found ${matches.length}).`
        );
      }
    }
  }

  if (!configRevisionId || typeof configRevisionId !== "string") {
    errors.push("config_revision_id is required.");
  }

  if (!configRevisionSha256 || !SHA256_HEX.test(configRevisionSha256)) {
    errors.push(
      `config_revision_sha256 must be a valid SHA-256 hex digest (got '${configRevisionSha256 ?? ""}').`
    );
  }

  if (!targetEnvironment || typeof targetEnvironment !== "string") {
    errors.push("target_environment is required.");
  }

  const minReader = parseSemVer(envelope?.min_compatible_reader_version);
  const maxWriter = parseSemVer(envelope?.max_writer_version);
  const acceptedFormat = envelope?.accepted_state_format;
  const candidate = parseSemVer(releaseTag);

  if (!minReader || !maxWriter || !acceptedFormat) {
    errors.push(
      "compatibility_envelope must declare valid min_compatible_reader_version, max_writer_version, and accepted_state_format."
    );
  } else {
    if (compareSemVer(minReader, maxWriter) > 0) {
      errors.push(
        `Inverted compatibility envelope: min_compatible_reader_version (${minReader.raw}) > max_writer_version (${maxWriter.raw}).`
      );
    }
    if (
      candidate &&
      (compareSemVer(candidate, minReader) < 0 ||
        compareSemVer(candidate, maxWriter) > 0)
    ) {
      errors.push(
        `Release version ${candidate.raw} falls outside compatibility envelope [${minReader.raw}, ${maxWriter.raw}].`
      );
    }
  }

  const predecessorRaw = manifest.predecessor_version;
  const predecessor =
    typeof predecessorRaw === "string" && predecessorRaw.trim().length > 0
      ? parseSemVer(predecessorRaw)
      : null;
  if (!predecessor) {
    errors.push(
      `Invalid or missing predecessor_version SemVer: '${predecessorRaw ?? ""}'.`
    );
  } else if (minReader && compareSemVer(predecessor, minReader) < 0) {
    errors.push(
      `Overlap blocked: predecessor ${predecessor.raw} is below min_compatible_reader_version ${minReader.raw}.`
    );
  }

  if (requireQualified && (!qualified || typeof qualified !== "object")) {
    errors.push(
      "Independently retained qualification evidence envelope (--qualified) is required and must be a valid JSON object."
    );
  }

  if (qualified && typeof qualified === "object") {
    if (releaseTag !== qualified.release_tag) {
      errors.push(
        `Post-qualification drift detected: release_tag '${releaseTag ?? ""}' does not match qualified release_tag '${qualified.release_tag ?? ""}'.`
      );
    }
    if (
      !qualified.source_commit ||
      typeof qualified.source_commit !== "string" ||
      !GIT_COMMIT_SHA.test(qualified.source_commit)
    ) {
      errors.push(
        `Qualification evidence envelope is missing a valid 40-character hex source_commit (got '${qualified.source_commit ?? ""}').`
      );
    } else if (
      sourceCommit &&
      sourceCommit.toLowerCase() !== qualified.source_commit.toLowerCase()
    ) {
      errors.push(
        `Post-qualification drift detected: source_commit '${sourceCommit}' does not match qualified source_commit '${qualified.source_commit}'.`
      );
    }
    const qualifiedPredecessorRaw = qualified.predecessor_version;
    const qualifiedPredecessor =
      typeof qualifiedPredecessorRaw === "string" &&
      qualifiedPredecessorRaw.trim().length > 0
        ? parseSemVer(qualifiedPredecessorRaw)
        : null;
    if (!qualifiedPredecessor) {
      errors.push(
        `Qualification evidence envelope is missing a valid predecessor_version SemVer (got '${qualifiedPredecessorRaw ?? ""}').`
      );
    } else if (predecessor && predecessorRaw !== qualifiedPredecessorRaw) {
      errors.push(
        `Post-qualification drift detected: predecessor_version '${predecessorRaw}' does not match qualified predecessor_version '${qualifiedPredecessorRaw}'.`
      );
    }
    if (
      !Array.isArray(qualified.image_digests) ||
      qualified.image_digests.length === 0
    ) {
      errors.push(
        "Qualification evidence envelope must contain at least one digest-pinned image reference."
      );
    }
    const sortedActual = [...(imageDigests ?? [])].sort().join("\n");
    const sortedQualified = [...(qualified.image_digests ?? [])]
      .sort()
      .join("\n");
    if (sortedActual !== sortedQualified) {
      errors.push(
        "Post-qualification drift detected: container image digests changed after qualification."
      );
    }
    if (
      configRevisionId !== qualified.config_revision_id ||
      configRevisionSha256 !== qualified.config_revision_sha256
    ) {
      errors.push(
        "Post-qualification drift detected: configuration revision or digest changed after qualification."
      );
    }
    if (targetEnvironment !== qualified.target_environment) {
      errors.push(
        "Post-qualification drift detected: target_environment does not match qualification."
      );
    }
    if (
      envelope?.min_compatible_reader_version !==
        qualified.compatibility_envelope?.min_compatible_reader_version ||
      envelope?.max_writer_version !==
        qualified.compatibility_envelope?.max_writer_version ||
      envelope?.accepted_state_format !==
        qualified.compatibility_envelope?.accepted_state_format
    ) {
      errors.push(
        "Post-qualification drift detected: compatibility_envelope changed after qualification."
      );
    }
  }

  if (rollbackTarget && minReader) {
    const target = parseSemVer(rollbackTarget);
    if (!target) {
      errors.push(`Invalid rollback target version: '${rollbackTarget}'.`);
    } else if (compareSemVer(target, minReader) < 0) {
      errors.push(
        `Rollback blocked: predecessor ${target.raw} cannot read state accepted under min_compatible_reader_version ${minReader.raw} (${acceptedFormat}).`
      );
    }
  }

  return { ok: errors.length === 0, errors };
}

export function verifyReleaseAssets(
  sha256SumsContent,
  assetPaths,
  options = {}
) {
  const errors = [];
  const checkExists = options.checkExists ?? true;

  if (
    typeof sha256SumsContent !== "string" ||
    sha256SumsContent.trim().length === 0
  ) {
    return { ok: false, errors: ["SHA256SUMS manifest is empty."] };
  }

  const lines = sha256SumsContent
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean);

  const checksummedFiles = [];
  for (const line of lines) {
    const match = SHA256SUMS_LINE.exec(line);
    if (!match) {
      errors.push(`Malformed SHA256SUMS line: '${line}'.`);
      continue;
    }
    checksummedFiles.push(path.basename(match[1].trim()));
  }

  if (checksummedFiles.length === 0) {
    errors.push("SHA256SUMS manifest does not list any files.");
  }

  const assetByName = new Map();
  for (const assetPath of assetPaths ?? []) {
    if (typeof assetPath === "string" && assetPath.trim().length > 0) {
      assetByName.set(path.basename(assetPath.trim()), assetPath.trim());
    }
  }

  for (const fileName of checksummedFiles) {
    const matchedPath = assetByName.get(fileName);
    if (!matchedPath) {
      errors.push(
        `Checksummed file '${fileName}' in SHA256SUMS is missing from published release assets.`
      );
      continue;
    }
    if (checkExists && !fs.existsSync(path.resolve(matchedPath))) {
      errors.push(
        `Published release asset '${matchedPath}' for '${fileName}' does not exist on disk.`
      );
    }
  }

  return { ok: errors.length === 0, errors, checksummedFiles };
}

function runSelfTest() {
  const base = {
    release_tag: "v2.4.0",
    source_commit: "1".repeat(40),
    predecessor_version: "2.3.0",
    image_digests: [
      "ghcr.io/fderuiter/cadence-beacon-portal@sha256:" + "1".repeat(64),
      "ghcr.io/fderuiter/cadence-gateway@sha256:" + "2".repeat(64),
      "ghcr.io/fderuiter/cadence-kernel-api@sha256:" + "3".repeat(64),
      "ghcr.io/fderuiter/cadence-platform-host@sha256:" + "4".repeat(64),
      "ghcr.io/fderuiter/cadence-sce-python@sha256:" + "5".repeat(64),
      "ghcr.io/fderuiter/cadence-sce-r@sha256:" + "6".repeat(64),
    ],
    config_revision_id: "cfg-2026.12.12-001",
    config_revision_sha256: "c".repeat(64),
    target_environment: "production",
    compatibility_envelope: {
      min_compatible_reader_version: "2.3.0",
      max_writer_version: "2.4.0",
      accepted_state_format: "kernel-v2",
    },
  };

  const pass = verifyReleaseEnvelope(base, base, "2.3.0", {
    owner: "fderuiter",
  });
  if (!pass.ok)
    throw new Error(`Expected pass, got: ${pass.errors.join("; ")}`);

  const missingPlatformHost = {
    ...base,
    image_digests: base.image_digests.filter(
      (ref) => !ref.includes("/cadence-platform-host@")
    ),
  };
  const missingPlatformHostResult = verifyReleaseEnvelope(
    missingPlatformHost,
    missingPlatformHost
  );
  if (missingPlatformHostResult.ok)
    throw new Error("Expected missing platform-host target to fail closed.");

  const missingBeaconPortal = {
    ...base,
    image_digests: base.image_digests.filter(
      (ref) => !ref.includes("/cadence-beacon-portal@")
    ),
  };
  const missingBeaconPortalResult = verifyReleaseEnvelope(
    missingBeaconPortal,
    missingBeaconPortal
  );
  if (missingBeaconPortalResult.ok)
    throw new Error("Expected missing beacon-portal target to fail closed.");

  const duplicateTarget = {
    ...base,
    image_digests: [
      ...base.image_digests,
      "ghcr.io/fderuiter/cadence-gateway@sha256:" + "9".repeat(64),
    ],
  };
  const duplicateTargetResult = verifyReleaseEnvelope(
    duplicateTarget,
    duplicateTarget
  );
  if (duplicateTargetResult.ok)
    throw new Error("Expected duplicate container target to fail closed.");

  const wrongOwnerResult = verifyReleaseEnvelope(base, base, null, {
    owner: "other-org",
  });
  if (wrongOwnerResult.ok)
    throw new Error("Expected mismatched GHCR owner to fail closed.");

  const missingQualified = verifyReleaseEnvelope(base, null);
  if (missingQualified.ok)
    throw new Error("Expected missing qualification envelope to fail closed.");

  const drifted = { ...base, config_revision_sha256: "d".repeat(64) };
  const driftResult = verifyReleaseEnvelope(drifted, base);
  if (driftResult.ok)
    throw new Error("Expected post-qualification drift to fail.");

  const wrongTag = { ...base, release_tag: "v2.4.1" };
  const tagResult = verifyReleaseEnvelope(wrongTag, base);
  if (tagResult.ok)
    throw new Error(
      "Expected mismatched release_tag against qualification envelope to fail."
    );

  const wrongCommit = { ...base, source_commit: "2".repeat(40) };
  const commitResult = verifyReleaseEnvelope(wrongCommit, base);
  if (commitResult.ok)
    throw new Error(
      "Expected mismatched source_commit against qualification envelope to fail."
    );

  const badRollback = verifyReleaseEnvelope(base, base, "2.2.0");
  if (badRollback.ok)
    throw new Error("Expected incompatible rollback target 2.2.0 to fail.");

  const { predecessor_version: _omittedPredecessor, ...missingPredecessor } =
    base;
  const missingPredecessorResult = verifyReleaseEnvelope(
    missingPredecessor,
    missingPredecessor,
    null,
    { owner: "fderuiter" }
  );
  if (missingPredecessorResult.ok)
    throw new Error("Expected omitted predecessor_version to fail closed.");

  const emptyPredecessor = { ...base, predecessor_version: "" };
  const emptyPredecessorResult = verifyReleaseEnvelope(
    emptyPredecessor,
    emptyPredecessor,
    null,
    { owner: "fderuiter" }
  );
  if (emptyPredecessorResult.ok)
    throw new Error("Expected empty predecessor_version to fail closed.");

  const driftedPredecessor = { ...base, predecessor_version: "2.3.1" };
  const driftedPredecessorResult = verifyReleaseEnvelope(
    driftedPredecessor,
    base,
    null,
    { owner: "fderuiter" }
  );
  if (
    driftedPredecessorResult.ok ||
    !driftedPredecessorResult.errors.some((err) =>
      err.includes("predecessor_version '2.3.1'")
    )
  )
    throw new Error(
      "Expected drifted predecessor_version vs. qualified to fail closed."
    );

  const missingQualifiedPredecessorResult = verifyReleaseEnvelope(
    base,
    missingPredecessor,
    null,
    { owner: "fderuiter" }
  );
  if (missingQualifiedPredecessorResult.ok)
    throw new Error(
      "Expected missing qualified predecessor_version to fail closed."
    );

  const extraUncatalogued = {
    ...base,
    image_digests: [
      ...base.image_digests,
      "ghcr.io/fderuiter/cadence-rogue-service@sha256:" + "a".repeat(64),
    ],
  };
  const extraUncataloguedResult = verifyReleaseEnvelope(
    extraUncatalogued,
    extraUncatalogued,
    null,
    { owner: "fderuiter" }
  );
  if (
    extraUncataloguedResult.ok ||
    !extraUncataloguedResult.errors.some((err) =>
      err.includes("cadence-rogue-service")
    )
  )
    throw new Error(
      "Expected extra uncatalogued cadence-* container digest to fail closed."
    );

  const sampleSums = `${"e".repeat(64)}  RELEASE_ENVELOPE_MANIFEST.json\n${"f".repeat(64)}  GHCR_IMAGE_DIGESTS.txt\n`;
  const missingAsset = verifyReleaseAssets(
    sampleSums,
    ["tmp_etmf/GHCR_IMAGE_DIGESTS.txt"],
    { checkExists: false }
  );
  if (missingAsset.ok)
    throw new Error(
      "Expected omitted RELEASE_ENVELOPE_MANIFEST.json from release assets to fail."
    );

  const completeAssets = verifyReleaseAssets(
    sampleSums,
    [
      "tmp_etmf/GHCR_IMAGE_DIGESTS.txt",
      "tmp_etmf/RELEASE_ENVELOPE_MANIFEST.json",
    ],
    { checkExists: false }
  );
  if (!completeAssets.ok)
    throw new Error(
      `Expected complete release assets to pass, got: ${completeAssets.errors.join("; ")}`
    );

  console.log("verify-release-envelope self-test PASSED (17/17 scenarios).");
}

function readJsonFile(filePath, label) {
  const resolved = path.resolve(filePath);
  if (!fs.existsSync(resolved)) {
    console.error(`::error::Missing ${label} file: '${filePath}'.`);
    process.exit(1);
  }
  try {
    return JSON.parse(fs.readFileSync(resolved, "utf8"));
  } catch (err) {
    console.error(
      `::error::Invalid JSON in ${label} file '${filePath}': ${err instanceof Error ? err.message : String(err)}`
    );
    process.exit(1);
  }
}

function main() {
  const args = process.argv.slice(2);
  if (args.includes("--self-test")) {
    runSelfTest();
    return;
  }

  const verifyAssetsIdx = args.indexOf("--verify-release-assets");
  if (verifyAssetsIdx >= 0) {
    const sha256SumsPath = args[verifyAssetsIdx + 1];
    const assetPaths = args.slice(verifyAssetsIdx + 2);
    if (!sha256SumsPath || assetPaths.length === 0) {
      console.error(
        "Usage: node scripts/verify-release-envelope.mjs --verify-release-assets <sha256sums-path> <asset-path...>"
      );
      process.exit(2);
    }
    const resolvedSums = path.resolve(sha256SumsPath);
    if (!fs.existsSync(resolvedSums)) {
      console.error(`::error::Missing SHA256SUMS file: '${sha256SumsPath}'.`);
      process.exit(1);
    }
    const sumsContent = fs.readFileSync(resolvedSums, "utf8");
    const assetResult = verifyReleaseAssets(sumsContent, assetPaths, {
      checkExists: true,
    });
    if (!assetResult.ok) {
      for (const err of assetResult.errors) {
        console.error(`::error::${err}`);
      }
      process.exit(1);
    }
    console.log(
      `Verified all ${assetResult.checksummedFiles.length} checksummed files in ${sha256SumsPath} are included in release assets.`
    );
    return;
  }

  const getArg = (flag) => {
    const idx = args.indexOf(flag);
    return idx >= 0 ? args[idx + 1] : null;
  };

  const manifestPath = getArg("--manifest");
  const qualifiedPath = getArg("--qualified");
  const owner = getArg("--owner")?.trim() ?? "";
  if (!manifestPath || !qualifiedPath || !owner || owner.startsWith("--")) {
    console.error(
      "::error::--manifest <file>, --qualified <file>, and --owner <owner> are required to verify a production release against independently retained qualification evidence."
    );
    console.error(
      "Usage: node scripts/verify-release-envelope.mjs --manifest <file> --qualified <file> --owner <owner> [--rollback-target <semver>]"
    );
    process.exit(2);
  }

  const manifest = readJsonFile(manifestPath, "release manifest");
  const qualified = readJsonFile(
    qualifiedPath,
    "qualification evidence envelope"
  );
  const rollbackTarget = getArg("--rollback-target");

  const result = verifyReleaseEnvelope(manifest, qualified, rollbackTarget, {
    requireQualified: true,
    owner,
  });
  if (!result.ok) {
    for (const err of result.errors) {
      console.error(`::error::${err}`);
    }
    process.exit(1);
  }

  console.log(
    `Verified release envelope for ${manifest.release_tag} against qualification evidence (config=${manifest.config_revision_id}, envelope=[${manifest.compatibility_envelope.min_compatible_reader_version}, ${manifest.compatibility_envelope.max_writer_version}], format=${manifest.compatibility_envelope.accepted_state_format}).`
  );
}

if (import.meta.url === `file://${process.argv[1]}`) {
  main();
}
