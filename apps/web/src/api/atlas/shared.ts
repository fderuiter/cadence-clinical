import { createOpenApiClient } from "../client";
import type { paths } from "../generated/atlas";
import {
  buildProductGovernanceHeaders,
  createProductIdempotencyKey,
} from "../productGovernanceHeaders";

export const ATLAS_GREENLIGHT_CERTIFY_ACTION =
  "/api/v1/atlas/startup/greenlight/certify";
export const ATLAS_GREENLIGHT_CERTIFY_SEMANTIC_ACTION =
  "atlas.greenlight.certify";
export const ATLAS_DELEGATION_GRANT_SEMANTIC_ACTION = "atlas.delegation.grant";
export const ATLAS_DELEGATION_REVOKE_SEMANTIC_ACTION =
  "atlas.delegation.revoke";
export const ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION =
  "atlas.monitoring.report.file";

/**
 * Mirrors AtlasEndpoints.BuildMonitoringReportSignatureAction for visit-bound 21 CFR Part 11 X-Sig-Token verification.
 */
export function buildAtlasMonitoringReportSignatureAction(
  visitId: string,
  expectedVersionIndex?: number | null
): string {
  const base = `${ATLAS_MONITORING_REPORT_FILE_SEMANTIC_ACTION}:${visitId.trim().toLowerCase()}`;
  return typeof expectedVersionIndex === "number" && expectedVersionIndex > 0
    ? `${base}:v${expectedVersionIndex}`
    : base;
}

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

/**
 * Mirrors AtlasEndpoints.BuildGreenlightCertifySignatureAction for revision-bound 21 CFR Part 11 X-Sig-Token verification.
 */
export function buildAtlasGreenlightCertifySignatureAction(
  studyKey: string,
  siteKey: string,
  expectedReadinessRevision: string
): string {
  return `atlas.greenlight.certify:${studyKey.trim().toLowerCase()}:${siteKey.trim().toLowerCase()}:${expectedReadinessRevision.trim()}`;
}

export const atlasClient = createOpenApiClient<paths>();

export const createAtlasIdempotencyKey = createProductIdempotencyKey;
export const buildAtlasGovernanceHeaders = buildProductGovernanceHeaders;
