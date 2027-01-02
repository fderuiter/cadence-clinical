import { hasRequiredRole } from "../canvas/paletteScope";
import { isScreenAvailable } from "./availability";
import {
  ATLAS_AUDITOR_ROLES,
  ATLAS_SITE_ONLY_ROLES,
  ATLAS_SPONSOR_MONITORING_ROLES,
  type AdmittedDestinationDeclaration,
  type DestinationContextIdentity,
} from "./workspaceRoles";

export type GrantVerifier = (
  d: AdmittedDestinationDeclaration,
  c: DestinationContextIdentity
) => boolean | Promise<boolean>;

export interface OpenDestinationOptions {
  contributionId?: string;
  nowMs?: () => number;
  verifyGrant?: GrantVerifier;
}

export function normalizeToken(value: string | undefined | null): string {
  return typeof value === "string" ? value.trim().toLowerCase() : "";
}

export function buildContextIdentityKey(
  context: DestinationContextIdentity
): string {
  return [
    normalizeToken(context.tenantId) || "default",
    normalizeToken(context.department) || "*",
    normalizeToken(context.siteId) || "*",
    normalizeToken(context.studyCode) || "*",
    normalizeToken(context.subjectCode) || "*",
  ].join("::");
}

export function scopeRevocationKey(
  context: Pick<DestinationContextIdentity, "department" | "siteId">
): string {
  return `${normalizeToken(context.department)}::${normalizeToken(context.siteId)}`;
}

export function computeCanonicalAdmissionDigest(
  decl: Pick<
    AdmittedDestinationDeclaration,
    | "id"
    | "destinationKey"
    | "contributionId"
    | "path"
    | "product"
    | "routeName"
    | "requiredRoles"
    | "allowAuthenticatedBase"
    | "origin"
    | "admittedOrder"
    | "revision"
  >
): string {
  const payload = JSON.stringify([
    decl.id,
    decl.destinationKey,
    decl.contributionId,
    decl.path,
    decl.product,
    decl.routeName,
    [...(decl.requiredRoles || [])].sort(),
    Boolean(decl.allowAuthenticatedBase),
    decl.origin ?? "self",
    decl.admittedOrder,
    decl.revision,
  ]);
  // Deterministic 128-bit dual-lane FNV-1a canonical digest for sealed build-time admission.
  let h1 = 0x811c9dc5;
  let h2 = 0x01000193;
  let h3 = 0x9e3779b9;
  let h4 = 0x85ebca6b;
  for (let i = 0; i < payload.length; i += 1) {
    const code = payload.charCodeAt(i);
    h1 = Math.imul(h1 ^ code, 0x01000193) >>> 0;
    h2 = Math.imul(h2 ^ (code + i), 0x85ebca6b) >>> 0;
    h3 = Math.imul(h3 ^ (code ^ 0x5a), 0xc2b2ae35) >>> 0;
    h4 = Math.imul(h4 ^ (code + (i << 1)), 0x27d4eb2f) >>> 0;
  }
  const hex = [h1, h2, h3, h4]
    .map((n) => n.toString(16).padStart(8, "0"))
    .join("");
  return `cadence-admit-v1:${hex}`;
}

function isSealedDeclarationAdmitted(
  decl: AdmittedDestinationDeclaration,
  sealedManifest: ReadonlyMap<string, string>
): boolean {
  if (decl.origin !== "self" || !decl.integrity) return false;
  const expected = sealedManifest.get(decl.id);
  return Boolean(
    expected &&
    expected === decl.integrity &&
    computeCanonicalAdmissionDigest(decl) === expected
  );
}

export function isDeclarationValid(
  decl: AdmittedDestinationDeclaration,
  sealedManifest?: ReadonlyMap<string, string> | null
): boolean {
  const baseValid =
    decl.admitted === true &&
    decl.destinationKey.trim().length > 0 &&
    decl.path.startsWith("/") &&
    decl.routeName.trim().length > 0 &&
    isScreenAvailable(decl.routeName);
  if (!baseValid) return false;
  if (decl.origin !== undefined && decl.origin !== "self") return false;
  return sealedManifest
    ? isSealedDeclarationAdmitted(decl, sealedManifest)
    : true;
}

export function matchesContextScope(
  decl: AdmittedDestinationDeclaration,
  context: DestinationContextIdentity
): boolean {
  const declDept = normalizeToken(decl.department);
  const declSite = normalizeToken(decl.siteId);
  if (declDept && declDept !== normalizeToken(context.department)) return false;
  if (declSite && declSite !== normalizeToken(context.siteId)) return false;
  return true;
}

export function isAuthorizedForDeclaration(
  decl: AdmittedDestinationDeclaration,
  roles: readonly string[]
): boolean {
  if (!decl.requiredRoles || decl.requiredRoles.length === 0) {
    return decl.allowAuthenticatedBase === true;
  }
  return hasRequiredRole(roles, decl.requiredRoles);
}

export function selectWinningDeclaration(
  candidates: readonly AdmittedDestinationDeclaration[]
): AdmittedDestinationDeclaration {
  let winner = candidates[0];
  for (let i = 1; i < candidates.length; i += 1) {
    const candidate = candidates[i];
    const higherOrder = candidate.admittedOrder > winner.admittedOrder;
    const sameOrderHigherRev =
      candidate.admittedOrder === winner.admittedOrder &&
      candidate.revision >= winner.revision;
    if (higherOrder || sameOrderHigherRev) winner = candidate;
  }
  return winner;
}

export function firstAuthorizedKey(
  keys: readonly string[],
  resolveKey: (key: string) => AdmittedDestinationDeclaration | null
): AdmittedDestinationDeclaration | null {
  for (const key of keys) {
    const resolved = resolveKey(key);
    if (resolved) return resolved;
  }
  return null;
}

export function getAtlasPriorityKeys(
  roles: readonly string[]
): readonly string[] {
  if (hasRequiredRole(roles, ATLAS_SPONSOR_MONITORING_ROLES)) {
    return ["atlas-ctms", "atlas-ssu", "atlas-etmf"];
  }
  if (hasRequiredRole(roles, ATLAS_SITE_ONLY_ROLES)) {
    return ["atlas-ssu", "atlas-ctms", "atlas-etmf"];
  }
  if (hasRequiredRole(roles, ATLAS_AUDITOR_ROLES)) {
    return ["atlas-etmf", "atlas-ctms", "atlas-ssu"];
  }
  return ["atlas-ctms", "atlas-ssu", "atlas-etmf"];
}
