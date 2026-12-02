import { DEMO_PARTICIPANTS, DEMO_STUDY } from "demo-fixtures";
import { defineStore, getActivePinia } from "pinia";
import { findSection, findStage } from "../canvas/lifecycle";
import { collectionInstanceId, parseNodeRef } from "../canvas/nodeRef";
import { describeApiError } from "../utils/apiErrors.js";
import { demoNowIso, isDemoBuild } from "../utils/demoMode.js";
import { useAuthStore } from "./auth.js";
import {
  clearBridgedCanvasEscalationContext,
  getBridgedCanvasEscalationContext,
  setBridgedCanvasEscalationContext,
} from "./canvasEscalationBridge";
import { getSyncedStudyScope } from "./studyScopeBridge";

function getLoadedStudyCanvasStore() {
  return getActivePinia()?._s?.get("studyCanvas") || null;
}

function readAuthorizedStandaloneClinicalScope(
  authStore,
  preferredStudyId = ""
) {
  const pinia = getActivePinia();
  const instantiatedScopeStore =
    pinia?._s?.get("clinicalScope") ||
    pinia?.state?.value?.clinicalScope ||
    null;
  const rawStoreStudy =
    typeof instantiatedScopeStore?.activeStudyId === "string"
      ? instantiatedScopeStore.activeStudyId.trim()
      : "";
  const rawBridgedStudy =
    typeof getSyncedStudyScope() === "string"
      ? getSyncedStudyScope().trim()
      : "";
  const candidateStudy = rawStoreStudy || rawBridgedStudy;
  const authorizedStudy = resolveAuthorizedScope(
    candidateStudy,
    [authStore?.assignedStudies || [], authStore?.studyIds || []],
    Boolean(authStore?.hasAllStudiesScope)
  );
  if (candidateStudy && !authorizedStudy) {
    return { study_id: "", site_id: "", subject_id: "" };
  }

  const effectiveStudy = preferredStudyId.trim() || authorizedStudy;
  const canInheritScopedChildren =
    !effectiveStudy || !rawStoreStudy || rawStoreStudy === effectiveStudy;
  if (!canInheritScopedChildren) {
    return { study_id: authorizedStudy, site_id: "", subject_id: "" };
  }

  const rawStoreSite =
    typeof instantiatedScopeStore?.activeSiteId === "string"
      ? instantiatedScopeStore.activeSiteId.trim()
      : "";
  const authorizedSite = resolveAuthorizedScope(rawStoreSite, [
    authStore?.assignedSites || [],
    authStore?.siteIds || [],
  ]);
  if (rawStoreSite && !authorizedSite) {
    return { study_id: authorizedStudy, site_id: "", subject_id: "" };
  }

  const rawStoreSubject =
    typeof instantiatedScopeStore?.activeSubjectId === "string"
      ? instantiatedScopeStore.activeSubjectId.trim()
      : "";
  const subject_id = sanitizePseudonymousSubjectCode(rawStoreSubject);

  return {
    study_id: authorizedStudy,
    site_id: authorizedSite,
    subject_id,
  };
}

let knowledgeServicePromise;
const loadKnowledgeService = () =>
  (knowledgeServicePromise ??= import("../api/knowledge.js").then(
    (module) => module.knowledgeService
  ));

let ticketsApiPromise;
const loadTicketsApi = () =>
  (ticketsApiPromise ??= import("../api/ticketsApi").then(
    (module) => module.ticketsApi
  ));

const DEMO_ESCALATED_TICKETS_STORAGE_KEY = "cadence_demo_escalated_tickets";

/**
 * Matches `TicketPiiValidator.PseudonymousSubjectCodeRegex` (`^[A-Za-z]{2,12}[-_][A-Za-z0-9][A-Za-z0-9_-]{0,24}$`).
 * Raw `participant:<uuid>` NodeRefs and raw UUIDs are intentionally rejected so ticket pre-fill never violates PII/pseudonymity validation.
 */
export const PSEUDONYMOUS_SUBJECT_CODE_REGEX =
  /^[A-Za-z]{2,12}[-_][A-Za-z0-9][A-Za-z0-9_-]{0,24}$/;

export function sanitizePseudonymousSubjectCode(value) {
  const trimmed = typeof value === "string" ? value.trim() : "";
  return PSEUDONYMOUS_SUBJECT_CODE_REGEX.test(trimmed) ? trimmed : "";
}

export function isPseudonymousSubjectCode(value) {
  return Boolean(sanitizePseudonymousSubjectCode(value));
}

const UUID_IN_TEXT_REGEX =
  /\b([0-9a-f]{8})-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi;

function formatSafeForTicketFreeText(value) {
  return String(value || "").replace(UUID_IN_TEXT_REGEX, "REF-$1");
}

function firstQueryString(value) {
  if (Array.isArray(value)) {
    return typeof value[0] === "string" ? value[0].trim() : "";
  }
  return typeof value === "string" ? value.trim() : "";
}

function encodeCanonicalQueryParam(value) {
  return encodeURIComponent(value).replace(/%3A/gi, ":");
}

export function canonicalizeContextualRoute(routeOrLocation) {
  let rawPath = "/";
  let rawStage = "";
  let rawSection = "";
  let rawParticipant = "";
  let rawForm = "";
  let rawObservation = "";
  let rawProposal = "";

  if (typeof routeOrLocation === "string") {
    const clean = routeOrLocation.trim().split("#")[0] || "/";
    const qIdx = clean.indexOf("?");
    rawPath = qIdx >= 0 ? clean.slice(0, qIdx) : clean;
    if (qIdx >= 0) {
      const params = new URLSearchParams(clean.slice(qIdx + 1));
      rawStage = (params.get("stage") || "").trim().toLowerCase();
      rawSection = (params.get("section") || "").trim().toLowerCase();
      rawParticipant = (params.get("participant") || "").trim();
      rawForm = (params.get("form") || "").trim();
      rawObservation = (params.get("observation") || "").trim();
      rawProposal = (params.get("proposal") || "").trim();
    }
  } else if (routeOrLocation && typeof routeOrLocation === "object") {
    rawPath = String(routeOrLocation.path || "/").split(/[?#]/)[0] || "/";
    rawStage = firstQueryString(routeOrLocation.query?.stage).toLowerCase();
    rawSection = firstQueryString(routeOrLocation.query?.section).toLowerCase();
    rawParticipant = firstQueryString(routeOrLocation.query?.participant);
    rawForm = firstQueryString(routeOrLocation.query?.form);
    rawObservation = firstQueryString(routeOrLocation.query?.observation);
    rawProposal = firstQueryString(routeOrLocation.query?.proposal);
  }

  const prefixed = rawPath.startsWith("/") ? rawPath : `/${rawPath}`;
  const normalizedPath = prefixed.replace(/\/+$/, "") || "/";

  const isStudyCanvasPath =
    normalizedPath === "/studies" || /^\/studies\/[^/]+$/.test(normalizedPath);
  if (!isStudyCanvasPath) {
    return normalizedPath;
  }

  const matchedSection = rawSection ? findSection(rawSection) : undefined;
  const canonicalSection = matchedSection
    ? matchedSection.section.id
    : rawSection || "";
  const canonicalStage = matchedSection
    ? matchedSection.stage.id
    : rawStage
      ? findStage(rawStage)?.id || rawStage
      : "";

  const queryPairs = [];
  if (canonicalStage) queryPairs.push(["stage", canonicalStage]);
  if (canonicalSection) queryPairs.push(["section", canonicalSection]);
  if (rawParticipant) queryPairs.push(["participant", rawParticipant]);
  if (rawForm) queryPairs.push(["form", rawForm]);
  if (rawObservation) queryPairs.push(["observation", rawObservation]);
  if (rawProposal) queryPairs.push(["proposal", rawProposal]);

  if (queryPairs.length === 0) {
    return normalizedPath;
  }
  const querySuffix = queryPairs
    .map(([key, val]) => `${key}=${encodeCanonicalQueryParam(val)}`)
    .join("&");
  return `${normalizedPath}?${querySuffix}`;
}

function resolveAuthorizedScope(candidate, lists, allowAll = false) {
  const clean = typeof candidate === "string" ? candidate.trim() : "";
  if (!clean) return "";
  const allowed = lists.flat().filter(Boolean);
  if (allowAll || allowed.length === 0 || allowed.includes("*")) return clean;
  const upper = clean.toUpperCase();
  return allowed.some((s) => String(s).toUpperCase() === upper) ? clean : "";
}

const ROUTE_CATEGORY_GROUPS = [
  ["PROTOCOL_DEVIATION", ["/ecrf"]],
  [
    "DATA_QUERY",
    ["/rules", "/coding", "/data-lock", "/observations", "/lakehouse", "/labs"],
  ],
  ["MONITORING_FINDING", ["/ctms"]],
  ["SITE_OPERATIONS", ["/ssu", "/dct", "/sensors"]],
  ["SUPPLY_EXCURSION", ["/devices", "/device-investigation"]],
  ["SAFETY_ADVERSE_EVENT", ["/safety", "/adjudication", "/cec"]],
  [
    "REGULATORY_QUERY",
    [
      "/audit",
      "/auditor",
      "/etmf",
      "/documents",
      "/quality",
      "/training",
      "/icf-builder",
      "/econsent-authoring",
      "/exports",
      "/lay-summaries",
    ],
  ],
  ["ACCESS_CONTROL", ["/forbidden"]],
  ["TECHNICAL_SYSTEM", ["/unavailable"]],
];

const CANVAS_DATA_SECTIONS = new Set(["queries", "locks", "validation"]);
const CANVAS_REG_SECTIONS = new Set(["documents", "training", "exports"]);
const CANVAS_SITE_SECTIONS = new Set([
  "sites",
  "site-activation",
  "startup-greenlight",
  "site-milestones",
  "delegation",
  "participants",
]);

function inferEscalationCategory({
  path,
  stage,
  section,
  hasActiveFormOrObservation,
  hasActiveParticipantOrSite,
}) {
  if (path === "/studies" || path.startsWith("/studies/")) {
    if (
      hasActiveFormOrObservation ||
      CANVAS_DATA_SECTIONS.has(section) ||
      stage === "data" ||
      stage === "analyze"
    ) {
      return "DATA_QUERY";
    }
    if (section === "monitoring-visits") return "MONITORING_FINDING";
    if (section === "supply") return "SUPPLY_EXCURSION";
    if (CANVAS_REG_SECTIONS.has(section) || stage === "submit") {
      return "REGULATORY_QUERY";
    }
    if (
      CANVAS_SITE_SECTIONS.has(section) ||
      stage === "start" ||
      stage === "conduct" ||
      hasActiveParticipantOrSite
    ) {
      return "SITE_OPERATIONS";
    }
    return "SYSTEM_SUPPORT";
  }

  for (const [category, prefixes] of ROUTE_CATEGORY_GROUPS) {
    if (prefixes.some((p) => path.startsWith(p))) return category;
  }
  return "SYSTEM_SUPPORT";
}

function basePathOf(routeStr) {
  const clean =
    String(routeStr || "/")
      .trim()
      .split(/[?#]/)[0] || "/";
  const prefixed = clean.startsWith("/") ? clean : `/${clean}`;
  return prefixed.replace(/\/+$/, "") || "/";
}

function resolveEffectiveRawRoute(state) {
  const current = String(state.currentRoute || "/").trim() || "/";
  const raw = String(state.rawRoute || "").trim();
  if (raw && basePathOf(raw) === basePathOf(current)) {
    return raw;
  }
  return current;
}

function firstNonEmptyParam(searchParams, keys) {
  for (const key of keys) {
    const val = searchParams.get(key);
    if (typeof val === "string" && val.trim().length > 0) {
      return val.trim();
    }
  }
  return "";
}

function safeDecodeSegment(segment) {
  try {
    return decodeURIComponent(segment).trim();
  } catch {
    return String(segment || "").trim();
  }
}

const ALLOWED_INTERNAL_SOURCE_ROUTE_SEGMENTS = new Set([
  "",
  "overview",
  "studies",
  "ecrf",
  "ctms",
  "ssu",
  "training",
  "knowledge",
  "tickets",
  "etmf",
  "documents",
  "eisf",
  "econsent",
  "econsent-authoring",
  "icf-builder",
  "mdr",
  "designer",
  "rules",
  "coding",
  "data-lock",
  "observations",
  "lakehouse",
  "labs",
  "safety",
  "adjudication",
  "cec",
  "devices",
  "device-investigation",
  "dct",
  "sensors",
  "audit",
  "auditor",
  "quality",
  "exports",
  "lay-summaries",
  "analytics",
  "reports",
  "payments",
  "sce",
  "admin",
  "users",
  "org",
  "settings",
  "forbidden",
  "unavailable",
]);

export function sanitizeInternalSourceRoute(
  rawRouteInput,
  queryOverride = null
) {
  const trimmed = typeof rawRouteInput === "string" ? rawRouteInput.trim() : "";
  if (!trimmed || trimmed.length > 1024) return null;
  const withoutHash = trimmed.split("#")[0] || "";
  if (!withoutHash) return null;
  if (
    !withoutHash.startsWith("/") ||
    withoutHash.startsWith("//") ||
    withoutHash.includes("://") ||
    withoutHash.includes("\\") ||
    withoutHash.includes("..") ||
    /\s/.test(withoutHash)
  ) {
    return null;
  }

  const qIdx = withoutHash.indexOf("?");
  const pathname =
    (qIdx >= 0 ? withoutHash.slice(0, qIdx) : withoutHash).replace(
      /\/+$/,
      ""
    ) || "/";
  const firstSegment = (pathname.replace(/^\/+/, "").split("/")[0] || "")
    .trim()
    .toLowerCase();
  if (
    firstSegment === "subject-portal" ||
    !ALLOWED_INTERNAL_SOURCE_ROUTE_SEGMENTS.has(firstSegment)
  ) {
    return null;
  }

  if (qIdx >= 0) {
    return `${pathname}${withoutHash.slice(qIdx)}`;
  }

  if (queryOverride && typeof queryOverride === "object") {
    const pairs = [];
    for (const [key, rawVal] of Object.entries(queryOverride)) {
      const val = firstQueryString(rawVal);
      if (val) {
        pairs.push(
          `${encodeURIComponent(key)}=${encodeCanonicalQueryParam(val)}`
        );
      }
    }
    if (pairs.length > 0) {
      return `${pathname}?${pairs.join("&")}`;
    }
  }

  return pathname;
}

function findSubjectSiteFromCanvasOrFixtures(
  subjectCode,
  canvasStore,
  studyCode = ""
) {
  const cleanSubject =
    typeof subjectCode === "string" ? subjectCode.trim() : "";
  if (!cleanSubject) return "";
  if (canvasStore?.knownParticipants) {
    const byKnown = Object.values(canvasStore.knownParticipants).find(
      (p) => p?.subject_id === cleanSubject
    );
    if (byKnown?.site_id) return String(byKnown.site_id).trim();
  }
  if (Array.isArray(canvasStore?.participants)) {
    const byList = canvasStore.participants.find(
      (p) => p?.subject_id === cleanSubject
    );
    if (byList?.site_id) return String(byList.site_id).trim();
  }
  const effectiveStudy = (studyCode || canvasStore?.studyCode || "").trim();
  if (
    isDemoBuild() &&
    (!effectiveStudy || effectiveStudy === DEMO_STUDY.code)
  ) {
    const demoMatch = DEMO_PARTICIPANTS.find(
      (p) => p.subjectCode === cleanSubject
    );
    if (demoMatch?.siteCode) return String(demoMatch.siteCode).trim();
  }
  return "";
}

function resolveKnownParticipantFromCanvas(
  rawRef,
  canvasStore,
  studyCode = ""
) {
  const trimmed = typeof rawRef === "string" ? rawRef.trim() : "";
  if (!trimmed) return null;
  const parsed = parseNodeRef(trimmed);
  const effectiveStudy = (studyCode || canvasStore?.studyCode || "").trim();
  if (parsed?.kind === "participant") {
    const fromStore =
      canvasStore?.knownParticipants?.[parsed.id] ||
      canvasStore?.participants?.find(
        (p) => p?.id === parsed.id || p?.participant_id === parsed.id
      );
    if (fromStore) return fromStore;
    if (
      isDemoBuild() &&
      (!effectiveStudy || effectiveStudy === DEMO_STUDY.code)
    ) {
      const demo = DEMO_PARTICIPANTS.find(
        (p) => p.participantUuid === parsed.id
      );
      if (demo) {
        return {
          id: demo.participantUuid,
          subject_id: demo.subjectCode,
          site_id: demo.siteCode,
        };
      }
    }
    return null;
  }
  if (parsed?.kind === "enrollment") {
    const fromStore =
      canvasStore?.knownParticipantsByEnrollmentId?.[parsed.id] ||
      canvasStore?.participants?.find(
        (p) =>
          parseNodeRef(p?.enrollment_ref)?.id === parsed.id ||
          p?.enrollment_id === parsed.id
      ) ||
      (canvasStore?.record?.enrollmentId === parsed.id &&
      canvasStore?.record?.subjectCode
        ? {
            enrollment_id: canvasStore.record.enrollmentId,
            subject_id: canvasStore.record.subjectCode,
            site_id: findSubjectSiteFromCanvasOrFixtures(
              canvasStore.record.subjectCode,
              canvasStore,
              effectiveStudy
            ),
          }
        : null);
    if (fromStore) return fromStore;
    if (
      isDemoBuild() &&
      (!effectiveStudy || effectiveStudy === DEMO_STUDY.code)
    ) {
      const demo = DEMO_PARTICIPANTS.find(
        (p) => p.enrollmentUuid === parsed.id
      );
      if (demo) {
        return {
          id: demo.participantUuid,
          enrollment_ref: `enrollment:${demo.enrollmentUuid}`,
          subject_id: demo.subjectCode,
          site_id: demo.siteCode,
        };
      }
    }
    return null;
  }
  return null;
}

/**
 * Extracts `study_id`, `site_id`, and pseudonymous `subject_id` from active route path segments and query parameters.
 */
export function extractClinicalScopeFromRoute(
  rawRoute,
  canvasStore = getLoadedStudyCanvasStore()
) {
  const clean = String(rawRoute || "/").trim();
  const withoutHash = clean.split("#")[0] || "/";
  const queryIdx = withoutHash.indexOf("?");
  const pathname = queryIdx >= 0 ? withoutHash.slice(0, queryIdx) : withoutHash;
  const search = queryIdx >= 0 ? withoutHash.slice(queryIdx + 1) : "";
  const searchParams = new URLSearchParams(search);

  const studyPathMatch = pathname.match(/^\/studies\/([^/?#]+)/);
  const pathStudyId = studyPathMatch
    ? safeDecodeSegment(studyPathMatch[1])
    : "";
  const queryStudyId = firstNonEmptyParam(searchParams, [
    "studyId",
    "study_id",
    "studyCode",
    "study_code",
    "study",
  ]);
  const study_id = pathStudyId || queryStudyId;

  const sitePathMatch = pathname.match(/\/sites\/([^/?#]+)/);
  const pathSiteId = sitePathMatch ? safeDecodeSegment(sitePathMatch[1]) : "";
  const querySiteId = firstNonEmptyParam(searchParams, [
    "siteId",
    "site_id",
    "siteCode",
    "site_code",
    "site",
  ]);
  let site_id = querySiteId || pathSiteId;

  const subjectPathMatch = pathname.match(/\/subjects\/([^/?#]+)/);
  const pathSubjectCandidate = subjectPathMatch
    ? safeDecodeSegment(subjectPathMatch[1])
    : "";
  const querySubjectCandidate = firstNonEmptyParam(searchParams, [
    "subjectId",
    "subject_id",
    "subjectCode",
    "subject_code",
    "subject",
    "participant",
  ]);
  const queryNodeCandidate = firstNonEmptyParam(searchParams, ["node"]);

  let subject_id = "";
  if (isPseudonymousSubjectCode(querySubjectCandidate)) {
    subject_id = querySubjectCandidate.trim();
  } else if (isPseudonymousSubjectCode(pathSubjectCandidate)) {
    subject_id = pathSubjectCandidate.trim();
  } else {
    const resolvedParticipant =
      resolveKnownParticipantFromCanvas(
        querySubjectCandidate,
        canvasStore,
        study_id
      ) ||
      resolveKnownParticipantFromCanvas(
        queryNodeCandidate,
        canvasStore,
        study_id
      );
    if (
      resolvedParticipant &&
      (!site_id ||
        !resolvedParticipant.site_id ||
        resolvedParticipant.site_id.toUpperCase() === site_id.toUpperCase())
    ) {
      subject_id = sanitizePseudonymousSubjectCode(
        resolvedParticipant.subject_id || resolvedParticipant.subjectCode
      );
      if (!site_id && resolvedParticipant.site_id) {
        site_id = String(resolvedParticipant.site_id).trim();
      }
    }
  }

  return {
    pathname: pathname || "/",
    study_id,
    site_id,
    subject_id,
  };
}

function loadSessionEscalatedTickets() {
  if (typeof sessionStorage === "undefined") return [];
  try {
    const raw = sessionStorage.getItem(DEMO_ESCALATED_TICKETS_STORAGE_KEY);
    if (!raw) return [];
    const parsed = JSON.parse(raw);
    return Array.isArray(parsed) ? parsed : [];
  } catch {
    return [];
  }
}

function saveSessionEscalatedTickets(tickets) {
  if (typeof sessionStorage === "undefined") return;
  try {
    sessionStorage.setItem(
      DEMO_ESCALATED_TICKETS_STORAGE_KEY,
      JSON.stringify(tickets)
    );
  } catch {
    // Ignore storage quota errors in restricted environments.
  }
}

function hasHydratedSopBody(article) {
  return Boolean(
    article && (article.body_html != null || article.body_markdown != null)
  );
}

function getCachedHydratedArticle(cache, article) {
  if (!article?.id || !cache) return null;
  const cached = cache[article.id];
  if (!hasHydratedSopBody(cached)) return null;
  if (
    article.version_index != null &&
    cached.version_index != null &&
    cached.version_index !== article.version_index
  ) {
    return null;
  }
  return cached;
}

export const useKnowledgeStore = defineStore("knowledge", {
  state: () => ({
    isOpen: false,
    activeDrawerTab: "guidance",
    currentRoute: "/ecrf",
    rawRoute: "/ecrf",
    hasLoadedContextualHelp: false,
    needsContextualRefresh: false,
    activePersona: "super_admin",
    primaryArticle: null,
    primaryVersion: null,
    matchedMapping: null,
    sectionAnchor: null,
    relatedArticles: [],
    selectedArticle: null,
    hydratedArticlesById: {},
    isArticleBodyExpanded: true,
    searchQuery: "",
    searchResults: [],
    isSearching: false,
    loading: false,
    error: null,
    lastFailedAction: null,
    isEscalating: false,
    wasOpenBeforeEscalation: false,
    drawerTriggerElement: null,
    escalationPayload: null,
    canvasEscalationContext: getBridgedCanvasEscalationContext(),
    escalatedTickets: isDemoBuild() ? loadSessionEscalatedTickets() : [],
    lastEscalatedTicket: null,
    drawerTickets: [],
    hasLoadedDrawerTickets: false,
    isTicketsLoading: false,
    ticketsError: null,
    selectedTicketId: null,
    selectedTicket: null,
    isTicketDetailLoading: false,
    ticketDetailError: null,
  }),

  getters: {
    displayedArticle: (state) => {
      return state.selectedArticle || state.primaryArticle;
    },
    hasGuidance: (state) => {
      return Boolean(state.primaryArticle || state.selectedArticle);
    },
    activeSectionAnchor: (state) => {
      if (state.selectedArticle) return null;
      return state.sectionAnchor;
    },
    activeRouteScope: (state) => {
      const authStore = useAuthStore();
      const canvasStore = getLoadedStudyCanvasStore();
      const scope = extractClinicalScopeFromRoute(
        resolveEffectiveRawRoute(state),
        canvasStore
      );
      const isCanvasPath =
        scope.pathname === "/studies" || scope.pathname.startsWith("/studies/");
      const bridgedCanvasCtx =
        state.canvasEscalationContext || getBridgedCanvasEscalationContext();
      if (isCanvasPath && bridgedCanvasCtx) {
        const ctx = bridgedCanvasCtx;
        if (!scope.study_id && ctx.studyCode) {
          scope.study_id = ctx.studyCode;
        }
        if (
          !scope.site_id &&
          ctx.siteCode &&
          (!scope.study_id ||
            !ctx.studyCode ||
            ctx.studyCode === scope.study_id)
        ) {
          scope.site_id = ctx.siteCode;
        }
        if (
          !scope.subject_id &&
          ctx.subjectCode &&
          (!scope.study_id ||
            !ctx.studyCode ||
            ctx.studyCode === scope.study_id) &&
          (!scope.site_id ||
            !ctx.siteCode ||
            ctx.siteCode.toUpperCase() === scope.site_id.toUpperCase())
        ) {
          scope.subject_id = sanitizePseudonymousSubjectCode(ctx.subjectCode);
        }
      }
      const standalone = readAuthorizedStandaloneClinicalScope(
        authStore,
        scope.study_id
      );
      if (!scope.study_id && standalone.study_id) {
        scope.study_id = standalone.study_id;
      }
      if (!scope.site_id && standalone.site_id) {
        scope.site_id = standalone.site_id;
      }
      if (
        !scope.subject_id &&
        standalone.subject_id &&
        (!scope.site_id ||
          !standalone.site_id ||
          standalone.site_id.toUpperCase() === scope.site_id.toUpperCase())
      ) {
        scope.subject_id = standalone.subject_id;
      }
      return scope;
    },
  },

  actions: {
    resetDrawerViewState() {
      this.selectedArticle = null;
      this.searchQuery = "";
      this.searchResults = [];
      this.isSearching = false;
    },

    invalidateContextualState() {
      this.resetDrawerViewState();
      this.isEscalating = false;
      this.wasOpenBeforeEscalation = false;
      this.escalationPayload = null;
    },

    syncDeferredContext(rawRouteInput, canonicalRouteInput, personaInput) {
      const authStore = useAuthStore();
      const nextRaw =
        String(
          rawRouteInput || canonicalRouteInput || this.currentRoute || "/"
        ).trim() || "/";
      const nextCanonical = canonicalizeContextualRoute(
        canonicalRouteInput || nextRaw
      );
      const nextPersona =
        personaInput ||
        authStore.currentPersona ||
        this.activePersona ||
        "super_admin";
      const rawChanged = nextRaw !== this.rawRoute;
      const routeChanged = nextCanonical !== this.currentRoute;
      const personaChanged = nextPersona !== this.activePersona;

      this.rawRoute = nextRaw;
      this.currentRoute = nextCanonical;
      this.activePersona = nextPersona;
      this.needsContextualRefresh = true;
      if (rawChanged || routeChanged || personaChanged) {
        this.hasLoadedDrawerTickets = false;
      }

      if (routeChanged || personaChanged) {
        this.invalidateContextualState();
        this.matchedMapping = null;
        this.primaryArticle = null;
        this.primaryVersion = null;
        this.sectionAnchor = null;
        this.relatedArticles = [];
        this.error = null;
        this.lastFailedAction = null;
      }
    },

    setCanvasEscalationContext(context) {
      this.canvasEscalationContext = setBridgedCanvasEscalationContext(context);
    },

    clearCanvasEscalationContext() {
      clearBridgedCanvasEscalationContext();
      this.canvasEscalationContext = null;
    },

    openDrawer(tab) {
      if (
        !this.isOpen &&
        typeof document !== "undefined" &&
        document.activeElement &&
        document.activeElement !== document.body
      ) {
        this.drawerTriggerElement = document.activeElement;
      }
      if (tab === "tickets" || tab === "guidance") {
        this.activeDrawerTab = tab;
      }
      this.isOpen = true;
    },

    closeDrawer() {
      this.isOpen = false;
      this.wasOpenBeforeEscalation = false;
      this.drawerTriggerElement = null;
      this.activeDrawerTab = "guidance";
      this.selectedTicketId = null;
      this.selectedTicket = null;
      this.ticketDetailError = null;
      this.resetDrawerViewState();
    },

    toggleDrawer() {
      if (this.isOpen) {
        this.closeDrawer();
      } else {
        this.openDrawer();
      }
    },

    setActiveDrawerTab(tab) {
      this.activeDrawerTab = tab === "tickets" ? "tickets" : "guidance";
    },

    toggleArticleBody() {
      this.isArticleBodyExpanded = !this.isArticleBodyExpanded;
    },

    selectArticle(article) {
      if (!article) {
        this.selectedArticle = null;
        this.isArticleBodyExpanded = true;
        return;
      }

      const cached = getCachedHydratedArticle(
        this.hydratedArticlesById,
        article
      );
      if (cached) {
        this.selectedArticle = { ...article, ...cached };
        this.isArticleBodyExpanded = true;
        return;
      }

      if (hasHydratedSopBody(article) && article.id) {
        this.hydratedArticlesById[article.id] = article;
      }

      this.selectedArticle = article;
      this.isArticleBodyExpanded = true;

      if (!hasHydratedSopBody(article) && article.id) {
        void this.hydrateArticleSelection(article);
      }
    },

    async hydrateArticleSelection(article) {
      if (!article?.id) return null;
      const cached = getCachedHydratedArticle(
        this.hydratedArticlesById,
        article
      );
      if (cached) {
        if (this.selectedArticle?.id === article.id) {
          this.selectedArticle = { ...this.selectedArticle, ...cached };
        }
        return cached;
      }

      try {
        const knowledgeService = await loadKnowledgeService();
        if (typeof knowledgeService.getArticle !== "function") {
          return null;
        }
        const hydrated = await knowledgeService.getArticle(article.id);
        if (hydrated && hydrated.id) {
          this.hydratedArticlesById[hydrated.id] = hydrated;
          if (this.selectedArticle?.id === article.id) {
            this.selectedArticle = { ...article, ...hydrated };
            if (this.lastFailedAction?.type === "article") {
              this.error = null;
              this.lastFailedAction = null;
            }
          }
          this.relatedArticles = this.relatedArticles.map((rel) =>
            rel?.id === hydrated.id ? { ...rel, ...hydrated } : rel
          );
          this.searchResults = this.searchResults.map((res) =>
            res?.id === hydrated.id ? { ...res, ...hydrated } : res
          );
        }
        return hydrated;
      } catch (err) {
        if (
          err instanceof TypeError &&
          /Invalid URL|Failed to parse URL/i.test(String(err.message))
        ) {
          return null;
        }
        if (this.selectedArticle?.id === article.id && !isDemoBuild()) {
          this.error =
            describeApiError(err) ||
            err?.message ||
            "Failed to load SOP article content.";
          this.lastFailedAction = {
            type: "article",
            article,
          };
        }
        return null;
      }
    },

    backToPrimary() {
      this.selectedArticle = null;
      this.isArticleBodyExpanded = true;
      if (this.lastFailedAction?.type === "article") {
        this.error = null;
        this.lastFailedAction = null;
      }
    },

    async fetchContextualHelp(route, persona) {
      this.invalidateContextualState();
      const authStore = useAuthStore();
      const inputRoute =
        String(route || this.currentRoute || "/").trim() || "/";
      const targetRoute = canonicalizeContextualRoute(inputRoute);
      const targetPersona =
        persona || authStore.currentPersona || "super_admin";

      if (
        this.rawRoute !== inputRoute ||
        this.currentRoute !== targetRoute ||
        this.activePersona !== targetPersona
      ) {
        this.hasLoadedDrawerTickets = false;
      }
      this.rawRoute = inputRoute;
      this.currentRoute = targetRoute;
      this.activePersona = targetPersona;
      this.hasLoadedContextualHelp = true;
      this.needsContextualRefresh = false;
      this.loading = true;
      this.error = null;
      this.lastFailedAction = null;

      try {
        const knowledgeService = await loadKnowledgeService();
        const response = await knowledgeService.resolveContextualHelp({
          route: targetRoute,
          persona: targetPersona,
        });

        if (response) {
          this.matchedMapping = response.matched_mapping || null;
          this.primaryArticle =
            response.primary_article || response.article || null;
          if (
            this.primaryArticle?.id &&
            hasHydratedSopBody(this.primaryArticle)
          ) {
            this.hydratedArticlesById[this.primaryArticle.id] =
              this.primaryArticle;
          }
          this.primaryVersion =
            response.primary_version || response.version || null;
          this.sectionAnchor = response.section_anchor || null;
          this.relatedArticles = response.related_articles || [];
        } else {
          this.matchedMapping = null;
          this.primaryArticle = null;
          this.primaryVersion = null;
          this.sectionAnchor = null;
          this.relatedArticles = [];
        }
      } catch (err) {
        this.matchedMapping = null;
        this.primaryArticle = null;
        this.primaryVersion = null;
        this.sectionAnchor = null;
        this.relatedArticles = [];
        this.error =
          describeApiError(err) ||
          err?.message ||
          "Failed to resolve contextual guidance.";
        this.lastFailedAction = {
          type: "contextual",
          route: targetRoute,
          persona: targetPersona,
        };
      } finally {
        this.loading = false;
      }
    },

    async search(query) {
      const q = (query || "").trim();
      this.searchQuery = q;
      if (!q) {
        this.searchResults = [];
        this.isSearching = false;
        if (this.lastFailedAction?.type === "search") {
          this.error = null;
          this.lastFailedAction = null;
        }
        return;
      }

      this.isSearching = true;
      this.loading = true;
      this.error = null;
      this.lastFailedAction = null;
      try {
        const knowledgeService = await loadKnowledgeService();
        const articles = await knowledgeService.listArticles({
          status: "PUBLISHED",
          q,
          persona: this.activePersona,
        });
        if (this.searchQuery !== q) {
          return;
        }
        if (Array.isArray(articles)) {
          const lowerQ = q.toLowerCase();
          this.searchResults = articles
            .filter((art) => {
              if (!hasHydratedSopBody(art)) {
                return true;
              }
              const matchTitle = art.title?.toLowerCase().includes(lowerQ);
              const matchSlug = art.slug?.toLowerCase().includes(lowerQ);
              const matchBody = (art.body_markdown || art.body_html || "")
                .toLowerCase()
                .includes(lowerQ);
              const matchTags = Array.isArray(art.tags)
                ? art.tags.some((t) => t.toLowerCase().includes(lowerQ))
                : typeof art.tags === "string"
                  ? art.tags.toLowerCase().includes(lowerQ)
                  : false;
              return matchTitle || matchSlug || matchBody || matchTags;
            })
            .map((art) => {
              const cached = getCachedHydratedArticle(
                this.hydratedArticlesById,
                art
              );
              return cached ? { ...art, ...cached } : art;
            });
        } else {
          this.searchResults = [];
        }
      } catch (err) {
        if (this.searchQuery !== q) {
          return;
        }
        this.searchResults = [];
        this.error =
          describeApiError(err) ||
          err?.message ||
          "Failed to search SOP articles.";
        this.lastFailedAction = {
          type: "search",
          query: q,
        };
      } finally {
        if (this.searchQuery === q) {
          this.loading = false;
        }
      }
    },

    async retryLastAction() {
      if (this.lastFailedAction?.type === "article") {
        return await this.hydrateArticleSelection(
          this.lastFailedAction.article
        );
      }
      if (this.lastFailedAction?.type === "search") {
        return await this.search(this.lastFailedAction.query);
      }
      const targetRoute =
        this.lastFailedAction?.route || this.currentRoute || "/";
      const targetPersona =
        this.lastFailedAction?.persona || this.activePersona;
      return await this.fetchContextualHelp(targetRoute, targetPersona);
    },

    prepareEscalation(routeOrOverrides = {}) {
      const overrides =
        typeof routeOrOverrides === "string"
          ? { route: routeOrOverrides }
          : routeOrOverrides && typeof routeOrOverrides === "object"
            ? routeOrOverrides
            : {};
      const authStore = useAuthStore();
      const canvasStore = getLoadedStudyCanvasStore();
      const activeArticle = this.displayedArticle;
      const articleTitle = activeArticle?.title || "None";
      const articleId = activeArticle?.id || "N/A";
      const route = String(
        overrides.route || resolveEffectiveRawRoute(this) || "/"
      ).trim();
      const persona = this.activePersona;
      const routeScope = extractClinicalScopeFromRoute(route);

      const cleanWithoutHash = route.split("#")[0] || "/";
      const qIdx = cleanWithoutHash.indexOf("?");
      const path =
        (qIdx >= 0
          ? cleanWithoutHash.slice(0, qIdx)
          : cleanWithoutHash
        ).replace(/\/+$/, "") || "/";
      const routeParams = new URLSearchParams(
        qIdx >= 0 ? cleanWithoutHash.slice(qIdx + 1) : ""
      );

      const queryObj =
        overrides.query && typeof overrides.query === "object"
          ? overrides.query
          : null;
      const getQuery = (key) =>
        firstQueryString(queryObj?.[key]) ||
        (routeParams.get(key) || "").trim();
      const getQueryAny = (keys) => {
        for (const key of keys) {
          const val = getQuery(key);
          if (val) return val;
        }
        return "";
      };

      const isCanvasRoute = path === "/studies" || path.startsWith("/studies/");
      const studyMatch = path.match(/^\/studies\/([^/?#]+)/);
      const studyFromRoute = studyMatch
        ? safeDecodeSegment(studyMatch[1])
        : getQueryAny([
            "studyId",
            "study_id",
            "studyCode",
            "study_code",
            "study",
          ]) || routeScope.study_id;

      const activeCanvasEscalationCtx =
        this.canvasEscalationContext || getBridgedCanvasEscalationContext();
      const canvasCtx =
        isCanvasRoute &&
        activeCanvasEscalationCtx &&
        (!studyFromRoute ||
          !activeCanvasEscalationCtx.studyCode ||
          activeCanvasEscalationCtx.studyCode === studyFromRoute)
          ? activeCanvasEscalationCtx
          : null;

      const rawSection = (
        overrides.section ||
        canvasCtx?.section ||
        getQuery("section")
      ).toLowerCase();
      const matchedSection = rawSection ? findSection(rawSection) : undefined;
      const section = matchedSection ? matchedSection.section.id : rawSection;
      const rawStage = (
        overrides.stage ||
        canvasCtx?.stage ||
        getQuery("stage")
      ).toLowerCase();
      const stage = matchedSection
        ? matchedSection.stage.id
        : findStage(rawStage)?.id || rawStage;

      const explicitStudyCandidate =
        overrides.studyId ||
        studyFromRoute ||
        canvasCtx?.studyCode ||
        (isCanvasRoute ? canvasStore?.studyCode : "") ||
        "";
      const standaloneScope = readAuthorizedStandaloneClinicalScope(
        authStore,
        explicitStudyCandidate
      );

      const candidateStudy =
        explicitStudyCandidate || standaloneScope.study_id || "";

      const participantRefInput =
        overrides.participant ||
        canvasCtx?.participantNodeRef ||
        getQuery("participant");
      const selectedNodeInput =
        overrides.node || canvasCtx?.nodeRef || getQuery("node");
      const participantQueryRef = parseNodeRef(participantRefInput);
      const selectedNodeRef = parseNodeRef(selectedNodeInput);
      const hasParticipantOrEnrollmentRef =
        participantQueryRef?.kind === "participant" ||
        participantQueryRef?.kind === "enrollment" ||
        selectedNodeRef?.kind === "participant" ||
        selectedNodeRef?.kind === "enrollment";

      const explicitRouteSite =
        overrides.siteCode ||
        getQueryAny(["site", "siteId", "site_id", "siteCode", "site_code"]) ||
        routeScope.site_id ||
        "";
      const resolvedCanvasParticipant =
        resolveKnownParticipantFromCanvas(
          participantRefInput,
          canvasStore,
          candidateStudy
        ) ||
        resolveKnownParticipantFromCanvas(
          selectedNodeInput,
          canvasStore,
          candidateStudy
        );
      const knownParticipant =
        resolvedCanvasParticipant &&
        (!explicitRouteSite ||
          !resolvedCanvasParticipant.site_id ||
          String(resolvedCanvasParticipant.site_id).toUpperCase() ===
            explicitRouteSite.toUpperCase())
          ? resolvedCanvasParticipant
          : null;

      const subjectFromEcrfPath = path.match(/\/subjects\/([^/?#]+)/);
      const hasExplicitUnmappedParticipantRef = Boolean(
        (hasParticipantOrEnrollmentRef && !knownParticipant) ||
        (getQuery("participant") &&
          !knownParticipant &&
          !sanitizePseudonymousSubjectCode(getQuery("participant")))
      );
      const recordKnownSite = canvasStore?.record?.subjectCode
        ? findSubjectSiteFromCanvasOrFixtures(
            canvasStore.record.subjectCode,
            canvasStore,
            candidateStudy
          )
        : "";
      const recordMatchesExplicitSite =
        !hasExplicitUnmappedParticipantRef &&
        (!explicitRouteSite ||
          !recordKnownSite ||
          recordKnownSite.toUpperCase() === explicitRouteSite.toUpperCase());
      const rawSubjectCandidate =
        overrides.subjectCode ||
        canvasCtx?.subjectCode ||
        knownParticipant?.subject_id ||
        knownParticipant?.subjectCode ||
        (isCanvasRoute && recordMatchesExplicitSite
          ? canvasStore?.record?.subjectCode
          : "") ||
        getQueryAny([
          "subjectId",
          "subject_id",
          "subjectCode",
          "subject_code",
          "subject",
        ]) ||
        routeScope.subject_id ||
        (subjectFromEcrfPath
          ? safeDecodeSegment(subjectFromEcrfPath[1])
          : "") ||
        (!hasExplicitUnmappedParticipantRef ? standaloneScope.subject_id : "");
      const subjectCode = sanitizePseudonymousSubjectCode(rawSubjectCandidate);

      const candidateSite =
        overrides.siteCode ||
        explicitRouteSite ||
        canvasCtx?.siteCode ||
        knownParticipant?.site_id ||
        (isCanvasRoute ? canvasStore?.participantsFilter?.siteId : "") ||
        standaloneScope.site_id ||
        "";

      const authorizedStudyId = resolveAuthorizedScope(
        candidateStudy,
        [authStore?.assignedStudies || [], authStore?.studyIds || []],
        Boolean(authStore?.hasAllStudiesScope)
      );
      const authorizedSiteId = resolveAuthorizedScope(candidateSite, [
        authStore?.assignedSites || [],
        authStore?.siteIds || [],
      ]);

      const rawFormParam =
        overrides.form || canvasCtx?.form || getQuery("form");
      const parsedFormId =
        overrides.formId ||
        canvasCtx?.formId ||
        (rawFormParam && rawFormParam !== "new"
          ? collectionInstanceId(rawFormParam) ||
            (/^[A-Za-z0-9][A-Za-z0-9_-]{1,63}$/.test(rawFormParam)
              ? rawFormParam
              : "")
          : "") ||
        getQuery("formId");
      const formSpecCode =
        overrides.formSpecId ||
        canvasCtx?.formSpecId ||
        getQuery("spec") ||
        getQuery("collectionSpecId");
      const isNewForm = Boolean(canvasCtx?.isNewForm) || rawFormParam === "new";

      const obsPathMatch = path.match(/^\/observations\/([^/?#]+)/);
      const observationRef =
        overrides.observationRef ||
        canvasCtx?.observationRef ||
        getQuery("observation") ||
        (obsPathMatch ? safeDecodeSegment(obsPathMatch[1]) : "");

      const proposalRef =
        overrides.proposalRef || canvasCtx?.proposalRef || getQuery("proposal");

      let entityType = "";
      let entityId = "";
      if (parsedFormId) {
        entityType = "CRF_FORM";
        entityId = parsedFormId;
      } else if (isNewForm && formSpecCode) {
        entityType = "CRF_FORM";
        entityId = formSpecCode;
      } else if (subjectCode) {
        entityType = "SUBJECT";
        entityId = subjectCode;
      } else if (
        section === "documents" ||
        path.startsWith("/etmf") ||
        path.startsWith("/documents")
      ) {
        const docId = getQuery("documentId") || getQuery("artifactId");
        if (docId) {
          entityType = "TMF_DOCUMENT";
          entityId = docId;
        }
      } else if (section === "monitoring-visits" || path.startsWith("/ctms")) {
        const visitId = getQuery("visitId") || getQuery("mvrId");
        if (visitId) {
          entityType = "MVR_VISIT";
          entityId = visitId;
        }
      } else if (section === "supply") {
        const kitId = getQuery("kitId");
        if (kitId) {
          entityType = "SUPPLY_KIT";
          entityId = kitId;
        }
      }

      const defaultCategory = inferEscalationCategory({
        path,
        stage,
        section,
        hasActiveFormOrObservation: Boolean(
          parsedFormId || isNewForm || observationRef
        ),
        hasActiveParticipantOrSite: Boolean(subjectCode || authorizedSiteId),
      });

      const safeRouteLabel = formatSafeForTicketFreeText(
        isCanvasRoute ? canonicalizeContextualRoute(route) : route
      );
      const rawSourceRoute =
        sanitizeInternalSourceRoute(route, queryObj) ||
        sanitizeInternalSourceRoute(
          isCanvasRoute ? canonicalizeContextualRoute(route) : route
        );
      const contextLines = [
        `- Route: ${safeRouteLabel}`,
        `- Persona: ${persona}`,
        `- Matched SOP: ${articleTitle} (ID: ${formatSafeForTicketFreeText(articleId)})`,
      ];
      if (authorizedStudyId) contextLines.push(`- Study: ${authorizedStudyId}`);
      if (authorizedSiteId) contextLines.push(`- Site: ${authorizedSiteId}`);
      if (subjectCode) contextLines.push(`- Subject: ${subjectCode}`);
      if (parsedFormId) {
        contextLines.push(
          `- Form ID: ${formatSafeForTicketFreeText(parsedFormId)}`
        );
      }
      if (observationRef) {
        contextLines.push(
          `- Observation: ${formatSafeForTicketFreeText(observationRef)}`
        );
      }
      if (proposalRef) {
        contextLines.push(
          `- Proposal: ${formatSafeForTicketFreeText(proposalRef)}`
        );
      }
      const escalatedAt = isDemoBuild()
        ? demoNowIso()
        : new Date().toISOString();
      contextLines.push(`- Timestamp: ${escalatedAt}`);

      this.escalationPayload = {
        title: `[Help Escalation] Operational Assistance on ${safeRouteLabel}`,
        description: `User requested operational assistance from in-page Contextual Help.\n\nContext Details:\n${contextLines.join("\n")}\n\nPlease review and advise site/operations team.`,
        category: defaultCategory,
        gxp_severity: "MINOR",
        priority: "MEDIUM",
        study_id: authorizedStudyId,
        site_id: authorizedSiteId,
        subject_id: subjectCode,
        entity_type: entityType,
        entity_id: entityId,
        source_route: rawSourceRoute,
        persona,
        reason_for_change: `Escalated to Support Ticket from Contextual Help on ${safeRouteLabel}`,
      };

      this.wasOpenBeforeEscalation = Boolean(this.isOpen);
      this.isEscalating = true;
      return this.escalationPayload;
    },

    async fetchDrawerTickets(filtersOverride) {
      this.isTicketsLoading = true;
      this.ticketsError = null;
      try {
        let filters = {};
        if (filtersOverride && typeof filtersOverride === "object") {
          filters = { ...filtersOverride };
        } else {
          const { study_id, site_id, subject_id } = this.activeRouteScope || {};
          if (study_id) filters.study_id = study_id;
          if (site_id) filters.site_id = site_id;
          if (subject_id) filters.subject_id = subject_id;
        }
        const ticketsApi = await loadTicketsApi();
        const items = await ticketsApi.listTickets(filters);
        this.drawerTickets = Array.isArray(items) ? items : [];
        this.hasLoadedDrawerTickets = true;
        return this.drawerTickets;
      } catch (err) {
        this.ticketsError =
          describeApiError(err) ||
          err?.message ||
          "Unable to load scoped support tickets.";
        return [];
      } finally {
        this.isTicketsLoading = false;
      }
    },

    async selectDrawerTicket(ticketOrId) {
      const summaryTicket =
        ticketOrId && typeof ticketOrId === "object" ? ticketOrId : null;
      const ticketId =
        summaryTicket?.id ||
        summaryTicket?.reference ||
        (typeof ticketOrId === "string" ? ticketOrId.trim() : "");
      if (!ticketId) return null;

      this.selectedTicketId = ticketId;
      if (summaryTicket) {
        this.selectedTicket = summaryTicket;
      }
      this.isTicketDetailLoading = true;
      this.ticketDetailError = null;

      try {
        const ticketsApi = await loadTicketsApi();
        const detailed = await ticketsApi.getTicket(ticketId);
        if (detailed) {
          this.selectedTicket = detailed;
          this.drawerTickets = this.drawerTickets.map((existing) =>
            existing.id === detailed.id ||
            existing.reference === detailed.reference
              ? detailed
              : existing
          );
        }
        return this.selectedTicket;
      } catch (err) {
        this.ticketDetailError =
          describeApiError(err) ||
          err?.message ||
          "Unable to load support ticket details.";
        return this.selectedTicket;
      } finally {
        this.isTicketDetailLoading = false;
      }
    },

    clearSelectedDrawerTicket() {
      this.selectedTicketId = null;
      this.selectedTicket = null;
      this.ticketDetailError = null;
    },

    openCreatedTicketInDrawer(ticket) {
      if (!ticket) return;
      this.recordEscalatedTicket(ticket);
      this.cancelEscalation();
      const deduped = this.drawerTickets.filter(
        (existing) =>
          existing.id !== ticket.id && existing.reference !== ticket.reference
      );
      this.drawerTickets = [ticket, ...deduped];
      this.hasLoadedDrawerTickets = true;
      this.ticketsError = null;
      this.ticketDetailError = null;
      this.selectedTicketId = ticket.id || ticket.reference || null;
      this.selectedTicket = ticket;
      this.activeDrawerTab = "tickets";
      this.isOpen = true;
    },

    recordEscalatedTicket(ticket) {
      if (!ticket) return;
      this.lastEscalatedTicket = ticket;
      const deduped = this.escalatedTickets.filter(
        (existing) =>
          existing.id !== ticket.id && existing.reference !== ticket.reference
      );
      this.escalatedTickets = [ticket, ...deduped];
      if (isDemoBuild()) {
        saveSessionEscalatedTickets(this.escalatedTickets);
      }
    },

    clearEscalatedTickets() {
      this.escalatedTickets = [];
      this.lastEscalatedTicket = null;
      if (typeof sessionStorage !== "undefined") {
        sessionStorage.removeItem(DEMO_ESCALATED_TICKETS_STORAGE_KEY);
      }
    },

    cancelEscalation() {
      this.isEscalating = false;
      this.escalationPayload = null;
      if (this.wasOpenBeforeEscalation) {
        if (
          this.drawerTriggerElement &&
          typeof this.drawerTriggerElement.focus === "function" &&
          this.drawerTriggerElement.isConnected
        ) {
          this.drawerTriggerElement.focus({ preventScroll: true });
        }
        this.isOpen = true;
        this.wasOpenBeforeEscalation = false;
      }
    },
  },
});
