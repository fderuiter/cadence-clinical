#!/usr/bin/env node
/**
 * Verifies digest-pinned release artifacts, target configuration revision binding,
 * post-qualification drift protection, version-overlap compatibility envelope, and
 * rollback readability (CORE-FEAT-756, CORE-FEAT-757, CORE-NFR-707).
 *
 * Usage:
 *   node scripts/verify-release-envelope.mjs --manifest <path> [--qualified <path>] [--rollback-target <semver>]
 *   node scripts/verify-release-envelope.mjs --self-test
 */

import fs from "node:fs";
import path from "node:path";
import process from "node:process";

const SHA256_PREFIXED = /^sha256:[0-9a-f]{64}$/i;
const SHA256_HEX = /^(?:sha256:)?[0-9a-f]{64}$/i;

export function parseSemVer(raw) {
  if (typeof raw !== "string") return null;
  const trimmed = raw.trim().replace(/^v/i, "").split(/[-+]/)[0];
  const parts = trimmed.split(".");
  if (parts.length !== 3) return null;
  const nums = parts.map((p) => (/^\d+$/.test(p) ? Number(p) : NaN));
  if (nums.some((n) => Number.isNaN(n))) return null;
  return { major: nums[0], minor: nums[1], patch: nums[2], raw: `${nums[0]}.${nums[1]}.${nums[2]}` };
}

export function compareSemVer(a, b) {
  if (a.major !== b.major) return a.major - b.major;
  if (a.minor !== b.minor) return a.minor - b.minor;
  return a.patch - b.patch;
}

export function verifyReleaseEnvelope(manifest, qualified = null, rollbackTarget = null) {
  const errors = [];

  if (!manifest || typeof manifest !== "object") {
    return { ok: false, errors: ["Release manifest must be a valid JSON object."] };
  }

  const {
    release_tag: releaseTag,
    image_digests: imageDigests,
    config_revision_id: configRevisionId,
    config_revision_sha256: configRevisionSha256,
    target_environment: targetEnvironment,
    compatibility_envelope: envelope,
  } = manifest;

  if (!releaseTag || !parseSemVer(releaseTag)) {
    errors.push(`Invalid or missing release_tag SemVer: '${releaseTag ?? ""}'.`);
  }

  if (!Array.isArray(imageDigests) || imageDigests.length === 0) {
    errors.push("image_digests must contain at least one digest-pinned GHCR reference.");
  } else {
    for (const ref of imageDigests) {
      if (typeof ref !== "string" || !/^ghcr\.io\/[^@]+@sha256:[0-9a-f]{64}$/i.test(ref.trim())) {
        errors.push(`Unpinned or invalid container image reference: '${ref}'.`);
      }
    }
  }

  if (!configRevisionId || typeof configRevisionId !== "string") {
    errors.push("config_revision_id is required.");
  }

  if (!configRevisionSha256 || !SHA256_HEX.test(configRevisionSha256)) {
    errors.push(`config_revision_sha256 must be a valid SHA-256 hex digest (got '${configRevisionSha256 ?? ""}').`);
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
    if (candidate && (compareSemVer(candidate, minReader) < 0 || compareSemVer(candidate, maxWriter) > 0)) {
      errors.push(
        `Release version ${candidate.raw} falls outside compatibility envelope [${minReader.raw}, ${maxWriter.raw}].`
      );
    }
  }

  if (manifest.predecessor_version && minReader) {
    const predecessor = parseSemVer(manifest.predecessor_version);
    if (!predecessor) {
      errors.push(`Invalid predecessor_version: '${manifest.predecessor_version}'.`);
    } else if (compareSemVer(predecessor, minReader) < 0) {
      errors.push(
        `Overlap blocked: predecessor ${predecessor.raw} is below min_compatible_reader_version ${minReader.raw}.`
      );
    }
  }

  if (qualified) {
    const sortedActual = [...(imageDigests ?? [])].sort().join("\n");
    const sortedQualified = [...(qualified.image_digests ?? [])].sort().join("\n");
    if (sortedActual !== sortedQualified) {
      errors.push("Post-qualification drift detected: container image digests changed after qualification.");
    }
    if (configRevisionId !== qualified.config_revision_id || configRevisionSha256 !== qualified.config_revision_sha256) {
      errors.push("Post-qualification drift detected: configuration revision or digest changed after qualification.");
    }
    if (targetEnvironment !== qualified.target_environment) {
      errors.push("Post-qualification drift detected: target_environment does not match qualification.");
    }
    if (
      envelope?.min_compatible_reader_version !== qualified.compatibility_envelope?.min_compatible_reader_version ||
      envelope?.max_writer_version !== qualified.compatibility_envelope?.max_writer_version ||
      envelope?.accepted_state_format !== qualified.compatibility_envelope?.accepted_state_format
    ) {
      errors.push("Post-qualification drift detected: compatibility_envelope changed after qualification.");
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

function runSelfTest() {
  const base = {
    release_tag: "v2.4.0",
    predecessor_version: "2.3.0",
    image_digests: [
      "ghcr.io/fderuiter/cadence-kernel-api@sha256:" + "a".repeat(64),
      "ghcr.io/fderuiter/cadence-gateway@sha256:" + "b".repeat(64),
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

  const pass = verifyReleaseEnvelope(base, base, "2.3.0");
  if (!pass.ok) throw new Error(`Expected pass, got: ${pass.errors.join("; ")}`);

  const drifted = { ...base, config_revision_sha256: "d".repeat(64) };
  const driftResult = verifyReleaseEnvelope(drifted, base);
  if (driftResult.ok) throw new Error("Expected post-qualification drift to fail.");

  const badRollback = verifyReleaseEnvelope(base, base, "2.2.0");
  if (badRollback.ok) throw new Error("Expected incompatible rollback target 2.2.0 to fail.");

  console.log("verify-release-envelope self-test PASSED (3/3 scenarios).");
}

function main() {
  const args = process.argv.slice(2);
  if (args.includes("--self-test")) {
    runSelfTest();
    return;
  }

  const getArg = (flag) => {
    const idx = args.indexOf(flag);
    return idx >= 0 ? args[idx + 1] : null;
  };

  const manifestPath = getArg("--manifest");
  if (!manifestPath) {
    console.error("Usage: node scripts/verify-release-envelope.mjs --manifest <file> [--qualified <file>] [--rollback-target <semver>]");
    process.exit(2);
  }

  const manifest = JSON.parse(fs.readFileSync(path.resolve(manifestPath), "utf8"));
  const qualifiedPath = getArg("--qualified");
  const qualified = qualifiedPath ? JSON.parse(fs.readFileSync(path.resolve(qualifiedPath), "utf8")) : null;
  const rollbackTarget = getArg("--rollback-target");

  const result = verifyReleaseEnvelope(manifest, qualified, rollbackTarget);
  if (!result.ok) {
    for (const err of result.errors) {
      console.error(`::error::${err}`);
    }
    process.exit(1);
  }

  console.log(
    `Verified release envelope for ${manifest.release_tag} (config=${manifest.config_revision_id}, envelope=[${manifest.compatibility_envelope.min_compatible_reader_version}, ${manifest.compatibility_envelope.max_writer_version}], format=${manifest.compatibility_envelope.accepted_state_format}).`
  );
}

if (import.meta.url === `file://${process.argv[1]}`) {
  main();
}
