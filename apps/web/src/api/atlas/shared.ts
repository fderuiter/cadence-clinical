import { createOpenApiClient } from "../client";
import type { paths } from "../generated/atlas";

export const ATLAS_GREENLIGHT_CERTIFY_ACTION =
  "/api/v1/atlas/startup/greenlight/certify";
export const ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION =
  "atlas.greenlight.certify";
export const ATLAS_DELEGATION_GRANT_SEMANTIC_ACTION = "atlas.delegation.grant";
export const ATLAS_DELEGATION_REVOKE_SEMANTIC_ACTION =
  "atlas.delegation.revoke";

/**
 * Mirrors AtlasDelegationEndpoints.BuildDoaSignatureAction for record-bound 21 CFR Part 11 X-Sig-Token verification.
 */
export function buildAtlasDoaSignatureAction(
  operation: "grant" | "revoke",
  studyKey: string,
  siteKey: string,
  assigneeActorId: string,
  capability: string,
  scopeKey?: string | null
): string {
  // The server formats the keys as lower-case GUIDs ({Value:D}), so normalize case or a pasted upper-case UUID makes the
  // signed action mismatch and the PI's signature is refused.
  return `atlas.delegation.${operation}:${studyKey.trim().toLowerCase()}:${siteKey.trim().toLowerCase()}:${assigneeActorId.trim()}:${capability.trim().toLowerCase()}:${(scopeKey ?? "").trim()}`;
}

export const atlasClient = createOpenApiClient<paths>();

export function createAtlasIdempotencyKey(prefix: string): string {
  if (
    typeof crypto !== "undefined" &&
    typeof crypto.randomUUID === "function"
  ) {
    return `${prefix}-${crypto.randomUUID()}`;
  }
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

export function buildAtlasGovernanceHeaders(
  reasonForChange: string,
  idempotencyKey: string,
  sigToken?: string
): Record<string, string> {
  const headers: Record<string, string> = {
    "X-Change-Reason": reasonForChange.trim(),
    "Idempotency-Key": idempotencyKey.trim(),
  };
  if (sigToken && sigToken.trim()) {
    headers["X-Sig-Token"] = sigToken.trim();
  }
  return headers;
}
