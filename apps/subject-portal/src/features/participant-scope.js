// Server-derived canonical participant scope hydration (tenant, study, site, subject).
import { DEFAULT_DEMO_SITE, DEMO_STUDY } from "demo-fixtures";
import { isCanonicalGuid } from "ui/scope";
import { state } from "../stores/state.js";
import { isDemoModeActive } from "../utils/demoMode.js";

export function resolveConsentStudyKey() {
  return (
    state.consentContent?.study_id ||
    state.session?.studyId ||
    (isDemoModeActive() ? DEMO_STUDY?.code : null) ||
    null
  );
}

export function resolveConsentSiteKey() {
  return (
    state.consentContent?.site_id ||
    state.session?.siteId ||
    (isDemoModeActive() ? DEFAULT_DEMO_SITE?.code : null) ||
    null
  );
}

export function resolveConsentTenantKey() {
  return state.session?.tenantId || state.consentContent?.tenant_id || null;
}

export function hydrateCanonicalSessionScope({
  tenantId,
  studyId,
  siteId,
  participantId,
} = {}) {
  const apply = (field, candidate) => {
    if (
      isCanonicalGuid(candidate) &&
      !isCanonicalGuid(state.session?.[field])
    ) {
      state.session[field] = candidate.trim();
    }
  };
  apply("tenantId", tenantId);
  apply("studyId", studyId);
  apply("siteId", siteId);
  if (isCanonicalGuid(participantId)) {
    state.session.userId = participantId.trim();
  }
}

function firstNonEmpty(...values) {
  return (
    values.find((val) => val !== undefined && val !== null && val !== "") ??
    null
  );
}

export function resolveTemplateScope(raw, fallbackStudyId) {
  const tenantId = firstNonEmpty(
    raw.tenant_id,
    raw.tenantKey,
    raw.tenantId,
    state.session?.tenantId
  );
  const studyId = firstNonEmpty(
    raw.study_id,
    raw.studyKey,
    raw.studyId,
    fallbackStudyId,
    state.session?.studyId
  );
  const siteId = firstNonEmpty(
    raw.site_id,
    raw.siteKey,
    raw.siteId,
    state.session?.siteId
  );
  hydrateCanonicalSessionScope({ tenantId, studyId, siteId });
  return { tenantId, studyId, siteId };
}

export function resolveLiveParticipantScope({ requireSite = false } = {}) {
  const tenantKey = resolveConsentTenantKey();
  const studyKey = resolveConsentStudyKey();
  const siteKey = resolveConsentSiteKey();
  const participantKey = state.session?.userId || null;

  const missing = [];
  if (!studyKey) missing.push("study");
  if (requireSite && !siteKey) missing.push("site");
  if (!participantKey) missing.push("participant");

  const ok = missing.length === 0;
  return {
    ok,
    tenantKey,
    studyKey,
    siteKey,
    participantKey,
    missing,
    message: ok
      ? ""
      : `Study scope is incomplete (missing ${missing.join(", ")}). Please sign in again or contact your study coordinator.`,
  };
}

function firstCanonicalGuid(list) {
  return Array.isArray(list) ? list.find(isCanonicalGuid) || null : null;
}

export async function hydrateParticipantContextFromEdge(dispatchApi) {
  if (typeof dispatchApi !== "function") return null;
  try {
    const ctx = await dispatchApi("api/v1/participant/context");
    if (!ctx || typeof ctx !== "object") return null;
    hydrateCanonicalSessionScope({
      tenantId: ctx.tenant_id ?? ctx.tenantId,
      participantId: ctx.participant_id ?? ctx.participantId,
      studyId: firstCanonicalGuid(ctx.assigned_studies ?? ctx.assignedStudies),
      siteId: firstCanonicalGuid(ctx.assigned_sites ?? ctx.assignedSites),
    });
    return ctx;
  } catch {
    return null;
  }
}

export async function ensureLiveParticipantScope(
  dispatchApi,
  { requireSite = false } = {}
) {
  let scope = resolveLiveParticipantScope({ requireSite });
  if (!scope.ok) {
    await hydrateParticipantContextFromEdge(dispatchApi);
    scope = resolveLiveParticipantScope({ requireSite });
  }
  return scope;
}
