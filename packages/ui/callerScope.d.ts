export interface ScopeAssignmentClaims {
  assigned_studies?: unknown;
  assignedStudies?: unknown;
  study_ids?: unknown;
  studies?: unknown;
  study_id?: unknown;
  studyId?: unknown;
  assigned_sites?: unknown;
  assignedSites?: unknown;
  site_ids?: unknown;
  sites?: unknown;
  site_id?: unknown;
  siteId?: unknown;
  [key: string]: unknown;
}

export interface CallerScopeGuidanceContext {
  studyId?: string;
  siteId?: string;
  assignedStudies?: readonly string[];
  assignedSites?: readonly string[];
  hasAllStudiesScope?: boolean;
}

export function isCanonicalGuid(value: unknown): value is string;
export function parseClaimStringList(raw: unknown): string[];
export function decodeJwtPayloadClaims(
  token: string | null | undefined
): Record<string, unknown> | null;
export function extractAssignedStudies(
  claimsOrToken?: Record<string, unknown> | string | null
): {
  assignedStudies: string[];
  hasAllStudiesScope: boolean;
};
export function extractAssignedSites(
  claimsOrToken?: Record<string, unknown> | string | null
): string[];
export function extractPrimaryStudyId(
  claimsOrToken?: Record<string, unknown> | string | null
): string | null;
export function extractPrimarySiteId(
  claimsOrToken?: Record<string, unknown> | string | null
): string | null;
export function extractTenantId(
  claimsOrToken?: Record<string, unknown> | string | null
): string | null;
export function isForbiddenScopeError(err: unknown): boolean;
export function formatScopeForbiddenGuidance(
  err: unknown,
  context?: CallerScopeGuidanceContext
): string;
