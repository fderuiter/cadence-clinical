// Server-derived canonical participant scope hydration (tenant, study, site, subject).
import { DEFAULT_DEMO_SITE, DEMO_STUDY } from "demo-fixtures";
import { isCanonicalGuid } from "ui/scope";
import { state } from "../stores/state.js";
import { isDemoModeActive } from "../utils/demoMode.js";

const isDemoOrTest =
  import.meta.env.MODE === "demo" || import.meta.env.MODE === "test";

export function resolveConsentStudyKey() {
  return (
    state.consentContent?.study_id ||
    state.session?.studyId ||
    (isDemoOrTest && isDemoModeActive() ? DEMO_STUDY?.code : null) ||
    null
  );
}

export function resolveConsentSiteKey() {
  return (
    state.consentContent?.site_id ||
    state.session?.siteId ||
    (isDemoOrTest && isDemoModeActive() ? DEFAULT_DEMO_SITE?.code : null) ||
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
  const detail = missing.includes("study")
    ? "account is not linked to an active study enrollment"
    : missing.includes("site")
      ? "clinical site has not been assigned yet"
      : `missing ${missing.join(", ")}`;
  return {
    ok,
    tenantKey,
    studyKey,
    siteKey,
    participantKey,
    missing,
    message: ok
      ? ""
      : `Study scope is incomplete (${detail}). Please contact your study coordinator.`,
  };
}

function firstCanonicalGuid(list) {
  return Array.isArray(list) ? list.find(isCanonicalGuid) || null : null;
}

function selectStudyAssignment(raw) {
  const list = raw
    .map((e) => ({
      studyId: e?.study_id ?? e?.studyId ?? null,
      siteId: e?.site_id ?? e?.siteId ?? null,
    }))
    .filter((e) => isCanonicalGuid(e.studyId));
  if (!list.length) return { studyId: null, siteId: null };
  const cur = isCanonicalGuid(state.session?.studyId)
    ? state.session.studyId.trim().toLowerCase()
    : null;
  const hit =
    (cur && list.find((e) => e.studyId.trim().toLowerCase() === cur)) ||
    list[0];
  return {
    studyId: hit.studyId,
    siteId: isCanonicalGuid(hit.siteId) ? hit.siteId : null,
  };
}

function resolvePairedStudyAssignment(ctx) {
  const raw = ctx.study_assignments ?? ctx.studyAssignments;
  if (Array.isArray(raw)) return selectStudyAssignment(raw);
  const studies = ctx.assigned_studies ?? ctx.assignedStudies;
  const sites = ctx.assigned_sites ?? ctx.assignedSites;
  const canFallbackSite = !Array.isArray(studies) || studies.length <= 1;
  return {
    studyId: firstCanonicalGuid(studies),
    siteId: canFallbackSite ? firstCanonicalGuid(sites) : null,
  };
}

export async function hydrateParticipantContextFromEdge(dispatchApi) {
  if (typeof dispatchApi !== "function") return null;
  try {
    const ctx = await dispatchApi("api/v1/participant/context");
    if (!ctx || typeof ctx !== "object") return null;
    const paired = resolvePairedStudyAssignment(ctx);
    hydrateCanonicalSessionScope({
      tenantId: ctx.tenant_id ?? ctx.tenantId,
      participantId: ctx.participant_id ?? ctx.participantId,
      studyId: paired.studyId,
      siteId: paired.siteId,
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
