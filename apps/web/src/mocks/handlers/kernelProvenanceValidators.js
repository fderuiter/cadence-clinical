import { HttpResponse } from "msw";
import { DEMO_HOST_PUBLIC_KEY_PEM } from "./kernelProvenanceFixtures.js";

const VALID_SCOPES = new Set(["Tenant", "Study", "Subject", "RecordClass"]);

export function problemJson(status, code, title, detail) {
  return HttpResponse.json(
    {
      type: `https://cadence.clinical/errors/${code}`,
      title,
      status,
      code,
      detail,
    },
    {
      status,
      headers: { "Content-Type": "application/problem+json" },
    }
  );
}

export function normalizePem(pem) {
  return String(pem || "")
    .replace(/\r\n/g, "\n")
    .trim();
}

function isTamperedEntry(entry) {
  return (
    Boolean(entry) &&
    typeof entry === "object" &&
    typeof entry.hash === "string" &&
    entry.hash.toLowerCase().includes("tampered")
  );
}

export function evaluateCheckpointVerification(checkpoint, entries, callerPem) {
  const matchesHostKey =
    callerPem.length === 0 ||
    callerPem === normalizePem(DEMO_HOST_PUBLIC_KEY_PEM);
  const verificationScope = matchesHostKey
    ? "host_configured_key"
    : "caller_supplied_key_only";

  const tamperedIndex = entries.findIndex(isTamperedEntry);
  if (tamperedIndex >= 0) {
    const badEntry = entries[tamperedIndex];
    return {
      is_valid: false,
      verified_entry_count: tamperedIndex,
      failed_at_sequence: Number(badEntry?.sequence ?? tamperedIndex + 1),
      failure_code: "chain_hash_mismatch",
      failure_reason:
        "Audit entry hash does not match the chained predecessor digest.",
      verified_against_host_key: false,
      verification_scope: verificationScope,
    };
  }

  const sig = String(checkpoint.signature_base64 || "").trim();
  if (!sig || sig.toLowerCase().includes("invalid")) {
    return {
      is_valid: false,
      verified_entry_count: 0,
      failed_at_sequence: null,
      failure_code: "signature_invalid",
      failure_reason:
        "ECDSA-P256-SHA256 checkpoint envelope signature failed verification.",
      verified_against_host_key: false,
      verification_scope: verificationScope,
    };
  }

  return {
    is_valid: true,
    verified_entry_count: entries.length,
    failed_at_sequence: null,
    failure_code: null,
    failure_reason: null,
    verified_against_host_key: matchesHostKey,
    verification_scope: verificationScope,
  };
}

export function validatePlaceRequest({
  scope,
  scopeKey,
  reason,
  idempotencyKey,
}) {
  if (!scopeKey) {
    return problemJson(
      422,
      "K.LegalHold.ScopeKeyRequired",
      "Scope key required",
      "A valid scope key is required for the legal hold."
    );
  }
  if (!VALID_SCOPES.has(scope)) {
    return problemJson(
      400,
      "K.Command.Invalid",
      "Invalid legal-hold scope",
      `Unknown scope '${scope}'. Use Tenant, Study, Subject, or RecordClass.`
    );
  }
  if (!reason) {
    return problemJson(
      422,
      "K.Command.ReasonForChangeRequired",
      "Reason for change required",
      "X-Change-Reason is required to place a legal hold."
    );
  }
  if (!idempotencyKey) {
    return problemJson(
      422,
      "K.Command.IdempotencyKeyRequired",
      "Idempotency key required",
      "Idempotency-Key header is required."
    );
  }
  if (scope === "Study" && scopeKey.toUpperCase().startsWith("UNKNOWN")) {
    return problemJson(
      404,
      "K.LegalHold.StudyNotFound",
      "Study not found",
      `Study '${scopeKey}' was not found in this tenant.`
    );
  }
  return null;
}

export function validateReleaseHeaders(reason, idempotencyKey) {
  if (!reason) {
    return problemJson(
      422,
      "K.Command.ReasonForChangeRequired",
      "Reason for change required",
      "X-Change-Reason is required to release a legal hold."
    );
  }
  if (!idempotencyKey) {
    return problemJson(
      422,
      "K.Command.IdempotencyKeyRequired",
      "Idempotency key required",
      "Idempotency-Key header is required."
    );
  }
  return null;
}
