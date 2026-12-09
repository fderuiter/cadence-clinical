import type { WorkspaceScopeSnapshot } from "../paletteScope";
import type { EntityPeekPayload } from "../entityPeekFormatters";
import { isRawIdentifier, sanitizeDisplayLabel } from "../entityPeekResolver";

export function firstStr(...values: Array<string | null | undefined>): string {
  for (const v of values) {
    if (typeof v === "string" && v.trim().length > 0) {
      return v.trim();
    }
  }
  return "";
}

export function settledArray<T>(result: PromiseSettledResult<T[]>): T[] {
  return result.status === "fulfilled" && Array.isArray(result.value)
    ? result.value
    : [];
}

export function deriveHydratedScope(
  payload: EntityPeekPayload | undefined,
  fallbackStudy: string,
  fallbackSite: string
): { studyCode: string; siteCode: string } {
  if (!payload) {
    return { studyCode: fallbackStudy, siteCode: fallbackSite };
  }
  const studyCode = payload.data.studyCode || fallbackStudy;
  const siteCode =
    payload.category === "subject" || payload.category === "site"
      ? payload.data.siteCode || fallbackSite
      : fallbackSite;
  return { studyCode, siteCode };
}

export function derivePeekDrawerTitle(
  payload: EntityPeekPayload | undefined,
  fallbackLabel: string | undefined,
  fallbackTitle: string | undefined,
  fallbackKind: string | undefined
): string {
  if (payload?.category === "subject") return payload.data.subjectCode;
  if (payload?.category === "site") return payload.data.siteCode;
  if (payload?.category === "protocol") return payload.data.title;
  if (payload?.category === "generic") return payload.data.title;
  return sanitizeDisplayLabel(
    fallbackLabel || fallbackTitle,
    fallbackKind || "Record Inspector"
  );
}

export function derivePeekDrawerSubtitle(
  payload: EntityPeekPayload | undefined,
  fallbackKind: string | undefined
): string {
  if (payload?.category === "subject") {
    return `Participant · ${payload.data.statusLabel}`;
  }
  if (payload?.category === "site") {
    return `Site · ${payload.data.statusLabel}`;
  }
  if (payload?.category === "protocol") {
    return `Protocol · ${payload.data.statusLabel}`;
  }
  if (payload?.category === "generic" && payload.data.statusLabel) {
    return `${payload.data.kindLabel} · ${payload.data.statusLabel}`;
  }
  return fallbackKind || "";
}

function firstNonEmptyString(values: unknown[]): string {
  for (const v of values) {
    if (typeof v === "string" && v.trim().length > 0) {
      return v.trim();
    }
  }
  return "";
}

export function formatPreservedScopeLabel(
  scope: Partial<WorkspaceScopeSnapshot>,
  query: Record<string, unknown>
): string {
  const study = firstNonEmptyString([
    scope.studyCode,
    query.studyId,
    query.study_id,
    query.study,
  ]);
  const site = firstNonEmptyString([
    scope.siteId,
    query.siteId,
    query.site_id,
    query.site,
  ]);
  const participantCandidate = firstNonEmptyString([
    scope.subjectCode,
    scope.participantRef,
    query.subjectId,
    query.subject_id,
    query.subject,
    query.participant,
    query.participantId,
  ]);
  const safeParticipant =
    participantCandidate && !isRawIdentifier(participantCandidate)
      ? participantCandidate
      : "";
  const visit = firstNonEmptyString([query.visitId, query.visit_id]);
  return [study, site, safeParticipant, visit].filter(Boolean).join(" | ");
}

export function resolvePeekRestoreFocus(
  triggerEl: HTMLElement | null
): HTMLElement | null {
  if (triggerEl && triggerEl.isConnected) return triggerEl;
  if (typeof document !== "undefined") {
    const fallback = document.getElementById("btn-open-palette");
    if (fallback instanceof HTMLElement && fallback.isConnected)
      return fallback;
  }
  return null;
}

export function closeGovernanceDrawers() {
  if (typeof window !== "undefined") {
    window.dispatchEvent(new CustomEvent("cadence:close-governance-drawers"));
  }
}
