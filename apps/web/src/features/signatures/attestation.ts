import {
  deriveSignerRoleFromClaims,
  normalizeSigningMeanings,
  type CanonicalSignerRole,
  type Part11SigningMeaning,
} from "ui/signing";
import {
  type Part11AttestationContext,
  type Part11SigningAvailability,
} from "ui/components";

const RAW_UUID_PATTERN =
  /\b[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}\b/gi;

export interface AuthStoreLike {
  identity?: {
    username?: string | null;
    firstName?: string | null;
    lastName?: string | null;
  } | null;
  user?: {
    username?: string | null;
    firstName?: string | null;
    lastName?: string | null;
    name?: string | null;
    roles?: string[] | null;
  } | null;
  rawRoles?: string[] | null;
  roles?: string[] | null;
}

export interface BuildWorkspaceAttestationInput {
  authStore?: AuthStoreLike | null;
  username?: string | null;
  signerName?: string | null;
  verifiedRole?: CanonicalSignerRole | string | null;
  fallbackRole?: CanonicalSignerRole;
  recordTitle: string;
  recordType?: string;
  recordVersion: string;
  recordScope?: string;
  siteTimezone?: string;
  reasons?: ReadonlyArray<string | Part11SigningMeaning> | null;
  allowRoleSelection?: boolean;
  availability?: Part11SigningAvailability;
}

/**
 * Removes raw UUID tokens from user-facing attestation labels per DESIGN.md.
 */
export function sanitizeAttestationLabel(
  value: string | null | undefined,
  fallback: string
): string {
  const cleaned = String(value ?? "")
    .replace(RAW_UUID_PATTERN, "")
    .replace(/\s{2,}/g, " ")
    .replace(/^[\s·:-]+|[\s·:-]+$/g, "")
    .trim();
  return cleaned || fallback;
}

/**
 * Formats a short, human-readable version or digest label (never exposing raw UUIDs).
 */
export function formatShortRevisionLabel(
  version?: string | number | null,
  digest?: string | null,
  fallback = "Current Revision"
): string {
  const parts: string[] = [];
  if (version !== undefined && version !== null && String(version).trim()) {
    const vStr = String(version).trim();
    parts.push(/^v(ersion)?\s*/i.test(vStr) ? vStr : `Version ${vStr}`);
  }
  if (typeof digest === "string" && digest.trim().length > 0) {
    const cleanDigest = digest.trim().replace(/^sha256:/i, "");
    parts.push(`Digest ${cleanDigest.slice(0, 8)}`);
  }
  return parts.length > 0 ? parts.join(" · ") : fallback;
}

function joinNameParts(first?: string | null, last?: string | null): string {
  return [first, last].filter(Boolean).join(" ").trim();
}

function firstNonEmpty(
  candidates: ReadonlyArray<string | null | undefined>,
  fallback: string
): string {
  for (const item of candidates) {
    const trimmed = (item ?? "").trim();
    if (trimmed) return trimmed;
  }
  return fallback;
}

function collectAuthRoles(authStore?: AuthStoreLike | null): string[] {
  const sources = [
    authStore?.rawRoles,
    authStore?.roles,
    authStore?.user?.roles,
  ];
  const collected: string[] = [];
  for (const source of sources) {
    if (Array.isArray(source)) {
      collected.push(...source);
    }
  }
  return collected;
}

export function resolveWorkspaceSigner(
  authStore?: AuthStoreLike | null,
  overrides?: { username?: string | null; fullName?: string | null }
): { fullName: string; username: string } {
  const identity = authStore?.identity;
  const user = authStore?.user;
  const username = firstNonEmpty(
    [overrides?.username, identity?.username, user?.username],
    ""
  );
  const fullName = firstNonEmpty(
    [
      overrides?.fullName,
      joinNameParts(identity?.firstName, identity?.lastName),
      joinNameParts(user?.firstName, user?.lastName),
      user?.name,
      username,
    ],
    "Authenticated User"
  );
  return { fullName, username };
}

export function resolveWorkspaceSignerRole(
  authStore?: AuthStoreLike | null,
  explicitRole?: string | null,
  fallbackRole: CanonicalSignerRole = "Investigator"
): CanonicalSignerRole {
  const trimmedExplicit = (explicitRole ?? "").trim();
  if (trimmedExplicit) {
    return trimmedExplicit as CanonicalSignerRole;
  }
  const username = firstNonEmpty(
    [authStore?.identity?.username, authStore?.user?.username],
    ""
  );
  return deriveSignerRoleFromClaims(
    {
      username,
      roles: collectAuthRoles(authStore),
    },
    fallbackRole
  ) as CanonicalSignerRole;
}

/**
 * Builds a strict `Part11AttestationContext` for Cadence Workspace signing surfaces.
 */
export function buildWorkspaceAttestation(
  input: BuildWorkspaceAttestationInput
): Part11AttestationContext {
  const authenticatedSigner = resolveWorkspaceSigner(input.authStore, {
    username: input.username,
    fullName: input.signerName,
  });
  const verifiedRole = resolveWorkspaceSignerRole(
    input.authStore,
    input.verifiedRole,
    input.fallbackRole ?? "Investigator"
  );
  return {
    recordTitle: sanitizeAttestationLabel(
      input.recordTitle,
      "Regulated Clinical Record"
    ),
    ...(input.recordType ? { recordType: input.recordType } : {}),
    recordVersion: sanitizeAttestationLabel(
      input.recordVersion,
      "Current Revision"
    ),
    ...(input.recordScope
      ? { recordScope: sanitizeAttestationLabel(input.recordScope, "") }
      : {}),
    ...(input.siteTimezone ? { siteTimezone: input.siteTimezone } : {}),
    authenticatedSigner,
    verifiedRole,
    meaningOptions: normalizeSigningMeanings(input.reasons),
    ...(input.allowRoleSelection ? { allowRoleSelection: true } : {}),
    ...(input.availability ? { availability: input.availability } : {}),
  };
}
