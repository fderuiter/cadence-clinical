import { hasRequiredRole } from "../canvas/paletteScope";
import { isScreenAvailable } from "./availability";
import {
  ATLAS_AUDITOR_ROLES,
  ATLAS_SITE_ONLY_ROLES,
  ATLAS_SPONSOR_MONITORING_ROLES,
  type AdmittedDestinationDeclaration,
  type DestinationContextIdentity,
} from "./workspaceRoles";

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

export function isDeclarationValid(
  decl: AdmittedDestinationDeclaration
): boolean {
  return (
    decl.admitted === true &&
    decl.destinationKey.trim().length > 0 &&
    decl.path.startsWith("/") &&
    decl.routeName.trim().length > 0 &&
    isScreenAvailable(decl.routeName)
  );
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
  if (!decl.requiredRoles || decl.requiredRoles.length === 0) return true;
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
