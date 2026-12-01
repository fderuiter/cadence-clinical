import { DEMO_PARTICIPANTS, DEMO_STUDY } from "demo-fixtures";
import { getActivePinia } from "pinia";
import type { LocationQuery, RouteLocationRaw } from "vue-router";
import type { SubjectSummary } from "../api/executionApi";
import { formatNodeRef, parseNodeRef, tryNodeRef } from "./nodeRef";
import { isScreenAvailable } from "../router/availability.js";
import { ROLE_ALIASES } from "../stores/auth.js";
import {
  clearActiveStudyScope,
  getOrCreateExplicitWorkspaceScopeFlags,
  getSyncedStudyScope,
  syncActiveStudyScope,
} from "../stores/studyScopeBridge";
import { isDemoBuild } from "../utils/demoMode.js";

export function hasRequiredRole(
  userRoles: readonly string[],
  requiredRoles: readonly string[]
): boolean {
  const aliasesMap = ROLE_ALIASES as Record<string, readonly string[]>;
  return userRoles.some((uRole) => {
    if (requiredRoles.includes(uRole)) return true;
    const aliases = aliasesMap[uRole] || [];
    return aliases.some((alias) => requiredRoles.includes(alias));
  });
}

function readPiniaClinicalRoot() {
  return getActivePinia()?.state.value as
    | {
        clinicalScope?: {
          activeStudyId?: string;
          activeSiteId?: string;
          activeSubjectId?: string;
          subjects?: ReadonlyArray<{
            id?: string;
            recordId?: string;
            siteId?: string;
            site_id?: string;
          }>;
        };
        clinical?: {
          activeStudyId?: string;
          activeSiteId?: string;
          activeSubjectId?: string;
          subjects?: ReadonlyArray<{
            id?: string;
            recordId?: string;
            siteId?: string;
            site_id?: string;
          }>;
        };
      }
    | undefined;
}

export function readInstantiatedClinicalScope(): {
  activeStudyId?: string;
  activeSiteId?: string;
  activeSubjectId?: string;
} | null {
  const root = readPiniaClinicalRoot();
  const state = root?.clinicalScope ?? root?.clinical;
  if (!state) return null;
  return {
    activeStudyId: state.activeStudyId,
    activeSiteId: state.activeSiteId,
    activeSubjectId: state.activeSubjectId,
  };
}

export function syncInstantiatedClinicalScope(next: {
  activeStudyId: string;
  activeSiteId: string;
  activeSubjectId: string;
}): void {
  const stateRoot = getActivePinia()?.state.value as
    | {
        clinicalScope?: {
          activeStudyId?: string;
          activeSiteId?: string;
          activeSubjectId?: string;
        };
      }
    | undefined;
  const scopeState = stateRoot?.clinicalScope;
  if (scopeState) {
    scopeState.activeStudyId = next.activeStudyId;
    scopeState.activeSiteId = next.activeSiteId;
    scopeState.activeSubjectId = next.activeSubjectId;
  }
  const pinia = getActivePinia() as
    | (ReturnType<typeof getActivePinia> & {
        _s?: Map<
          string,
          {
            activeStudyId?: string;
            activeSiteId?: string;
            activeSubjectId?: string;
            currentStudyId?: string;
            currentSiteId?: string;
          }
        >;
      })
    | undefined;
  if (pinia) {
    const flags = getOrCreateExplicitWorkspaceScopeFlags(pinia);
    flags.studyExplicit = Boolean(next.activeStudyId);
    flags.siteExplicit = Boolean(next.activeSiteId);
  }
  const clinicalInstance = pinia?._s?.get("clinical");
  if (clinicalInstance) {
    clinicalInstance.activeStudyId = next.activeStudyId;
    clinicalInstance.activeSiteId = next.activeSiteId;
    clinicalInstance.activeSubjectId = next.activeSubjectId;
  }
  const etmfInstance = pinia?._s?.get("etmf");
  if (etmfInstance) {
    etmfInstance.currentStudyId = next.activeStudyId;
    etmfInstance.currentSiteId = next.activeSiteId;
  }
  if (next.activeStudyId) {
    syncActiveStudyScope(next.activeStudyId, pinia);
  } else {
    clearActiveStudyScope();
  }
}

export type PaletteWorkspaceAction =
  | { kind: "open-help" }
  | { kind: "open-checklist" }
  | { kind: "start-tour" }
  | { kind: "switch-persona"; personaKey: string };

/** Where a ⌘K palette choice takes the unified Clinical Canvas shell. */
export interface PaletteTarget {
  studyCode?: string;
  stage?: string;
  section?: string;
  site?: string;
  participant?: SubjectSummary;
  participantRef?: string;
  subject?: string;
  form?: string;
  observation?: string;
  proposal?: string;
  /** Canonical NodeRef when opening an indexed kernel or module entity hit. */
  nodeRef?: string;
  /** NodeKind of `nodeRef` (e.g. `study_site`, `enrollment`, `collection_instance`, `form_query`). */
  nodeKind?: string;
  /** Optional natural code of the hit. */
  nodeCode?: string | null;
  /** A question for the inspector's Assist pane (ADR-2635). */
  ask?: string;
  /** Authorized workflow or orientation route path. */
  routePath?: string;
  /** Workspace shell action (help drawer, setup checklist, guided tour, or persona view). */
  action?: PaletteWorkspaceAction;
}

export interface WorkspacePaletteOption {
  key: string;
  group: string;
  label: string;
  detail?: string;
  target: PaletteTarget;
}

export interface WorkspaceScopeSnapshot {
  studyCode: string;
  siteId: string;
  explicitSiteId: string;
  subjectCode: string;
  participantRef: string;
  enrollmentId: string;
  recordParticipantParam?: string;
  inspectorNodeParam?: string;
  versionParam?: string;
}

const DATA_COLLECTION_SPONSOR_ROLES = [
  "cra",
  "monitor",
  "data_manager",
  "sponsor_admin",
];
const DATA_COLLECTION_SITE_ROLES = [
  "site_investigator",
  "crc",
  "trial_coordinator",
];
export const SITE_READINESS_SPONSOR_ROLES = [
  ...DATA_COLLECTION_SPONSOR_ROLES,
  "unblinded_statistician",
];
export const SITE_READINESS_SITE_ROLES = [
  ...DATA_COLLECTION_SITE_ROLES,
  "pharmacist",
];
export const DATA_COLLECTION_ROLES = [
  ...DATA_COLLECTION_SITE_ROLES,
  ...DATA_COLLECTION_SPONSOR_ROLES,
];
export const ETMF_ROLES = [
  "cra",
  "monitor",
  "data_manager",
  "site_investigator",
  "crc",
  "trial_coordinator",
  "auditor",
  "tmf_auditor",
  "sponsor_admin",
];

const STAFF_HUB_ROLES = [
  ...SITE_READINESS_SPONSOR_ROLES,
  ...SITE_READINESS_SITE_ROLES,
  "sponsor_designer",
  "safety_reviewer",
  "safety_officer",
  "safety_physician",
  "sponsor_mm",
  "principal_investigator",
  "auditor",
  "tmf_auditor",
];

export function cleanQueryString(value: unknown): string {
  return typeof value === "string" ? value.trim() : "";
}

export function resolveSiteReadinessPath(
  normalizedRoles: string[],
  scopeOrStudyCode?:
    string | { studyCode?: string; siteId?: string; subjectCode?: string }
): string | null {
  const scope =
    typeof scopeOrStudyCode === "string"
      ? { studyCode: scopeOrStudyCode }
      : scopeOrStudyCode;
  let basePath: string | null = null;
  if (
    isScreenAvailable("ctms") &&
    hasRequiredRole(normalizedRoles, SITE_READINESS_SPONSOR_ROLES)
  ) {
    basePath = "/ctms";
  } else if (
    isScreenAvailable("ssu") &&
    hasRequiredRole(normalizedRoles, SITE_READINESS_SITE_ROLES)
  ) {
    basePath = "/ssu";
  }
  if (!basePath) return null;
  return buildScopedWorkflowPath(basePath, scope);
}

export function buildScopedWorkflowPath(
  basePath: string,
  scope?: { studyCode?: string; siteId?: string; subjectCode?: string }
): string {
  const fallbackClinical =
    scope === undefined ? readInstantiatedClinicalScope() : null;
  const fallbackStudy =
    scope === undefined
      ? cleanQueryString(fallbackClinical?.activeStudyId) ||
        cleanQueryString(getSyncedStudyScope())
      : "";
  const studyCode = scope?.studyCode?.trim() || fallbackStudy;
  const siteId =
    scope?.siteId?.trim() ||
    (scope === undefined &&
    studyCode &&
    cleanQueryString(fallbackClinical?.activeStudyId) === studyCode
      ? cleanQueryString(fallbackClinical?.activeSiteId)
      : "");
  const subjectCode =
    scope?.subjectCode?.trim() ||
    (scope === undefined &&
    studyCode &&
    cleanQueryString(fallbackClinical?.activeStudyId) === studyCode
      ? cleanQueryString(fallbackClinical?.activeSubjectId)
      : "");
  if (!studyCode && !siteId && !subjectCode) return basePath;
  const params = new URLSearchParams();
  if (studyCode) params.set("studyId", studyCode);
  if (siteId) params.set("siteId", siteId);
  if (subjectCode) params.set("subjectId", subjectCode);
  return `${basePath}?${params.toString()}`;
}

export function buildScopedWorkflowLocation(
  basePath: string,
  scope?: { studyCode?: string; siteId?: string; subjectCode?: string }
): RouteLocationRaw {
  return buildScopedWorkflowPath(basePath, scope);
}

export interface ScopedStudyLocationOptions {
  stage?: string;
  section?: string;
  site?: string;
  participant?: string;
  subject?: string;
  version?: string;
  node?: string;
  form?: string;
  item?: string;
  observation?: string;
  proposal?: string;
  ask?: string;
  targetParticipant?: SubjectSummary | null;
}

export function promoteParticipantInspectorNode(
  inspectorNode: string | undefined,
  nextExplicitNode: string | undefined
): string {
  const cleanInspector = cleanQueryString(inspectorNode);
  const cleanNext =
    nextExplicitNode !== undefined
      ? cleanQueryString(nextExplicitNode)
      : undefined;
  if (!cleanInspector || !cleanNext) return "";
  const parsedInspector = parseNodeRef(cleanInspector);
  if (
    parsedInspector?.kind !== "enrollment" &&
    parsedInspector?.kind !== "participant"
  ) {
    return "";
  }
  const parsedNext = parseNodeRef(cleanNext);
  if (parsedNext?.kind === "enrollment" || parsedNext?.kind === "participant") {
    return "";
  }
  return formatNodeRef({
    kind: parsedInspector.kind,
    id: parsedInspector.id,
  });
}

export function buildScopedStudyLocation(
  targetStudyCode: string,
  options: ScopedStudyLocationOptions = {},
  currentScope?: Partial<WorkspaceScopeSnapshot> | null
): {
  name: "study";
  params: { studyCode: string };
  query: Record<string, string>;
} {
  const studyCode = targetStudyCode.trim();
  const priorStudy = cleanQueryString(currentScope?.studyCode);
  const isCrossStudy = Boolean(
    priorStudy && studyCode && priorStudy !== studyCode
  );
  const query: Record<string, string> = {};

  if (options.stage) query.stage = options.stage;
  if (options.section) query.section = options.section;

  if (options.targetParticipant) {
    const participantSite = cleanQueryString(options.targetParticipant.site_id);
    const explicitSite = cleanQueryString(options.site);
    const fallbackActiveSite = !isCrossStudy
      ? cleanQueryString(currentScope?.explicitSiteId) ||
        cleanQueryString(currentScope?.siteId)
      : "";
    const effectiveSite = explicitSite || participantSite || fallbackActiveSite;
    if (effectiveSite) {
      query.site = effectiveSite;
    }
    const participantNode = canonicalParticipantNodeFromSummary(
      options.targetParticipant
    );
    if (options.section) {
      if (participantNode) {
        query.node = formatNodeRef(participantNode);
      }
    } else {
      if (!query.stage) {
        query.stage = "conduct";
      }
      if (participantNode) {
        query.participant = formatNodeRef(participantNode);
      }
    }
  } else if (!isCrossStudy) {
    const site =
      options.site !== undefined
        ? cleanQueryString(options.site)
        : cleanQueryString(currentScope?.siteId);
    const recordParticipant = cleanQueryString(
      currentScope?.recordParticipantParam
    );
    const inspectorNode = cleanQueryString(currentScope?.inspectorNodeParam);
    const nextExplicitNode =
      options.node !== undefined ? cleanQueryString(options.node) : undefined;
    const promotedInspectorParticipant = promoteParticipantInspectorNode(
      inspectorNode,
      nextExplicitNode
    );
    const fallbackParticipant =
      !recordParticipant && (!inspectorNode || promotedInspectorParticipant)
        ? promotedInspectorParticipant ||
          cleanQueryString(currentScope?.participantRef) ||
          cleanQueryString(currentScope?.subjectCode)
        : "";
    const participant =
      options.participant !== undefined
        ? cleanQueryString(options.participant)
        : recordParticipant || fallbackParticipant;
    const node =
      nextExplicitNode !== undefined ? nextExplicitNode : inspectorNode;
    const version =
      options.version !== undefined
        ? cleanQueryString(options.version)
        : cleanQueryString(currentScope?.versionParam);

    if (site) query.site = site;
    if (participant) query.participant = participant;
    if (version) query.version = version;
    if (node) query.node = node;
  } else {
    if (options.site) query.site = cleanQueryString(options.site);
    if (options.participant) {
      query.participant = cleanQueryString(options.participant);
    }
    if (options.version) query.version = cleanQueryString(options.version);
    if (options.node) query.node = cleanQueryString(options.node);
  }

  if (options.subject) query.subject = options.subject;
  if (options.form) query.form = options.form;
  if (options.item) query.item = options.item;
  if (options.observation) query.observation = options.observation;
  if (options.proposal) query.proposal = options.proposal;
  if (options.ask) query.ask = options.ask;

  return {
    name: "study",
    params: { studyCode },
    query,
  };
}

export function buildStudiesWorkspacePath(scope?: {
  studyCode?: string;
  siteId?: string;
  subjectCode?: string;
  participantRef?: string;
}): string {
  const studyCode = scope?.studyCode?.trim() || "";
  if (!studyCode) return "/studies";
  const basePath = `/studies/${encodeURIComponent(studyCode)}`;
  const siteId = scope?.siteId?.trim() || "";
  const participant =
    scope?.participantRef?.trim() || scope?.subjectCode?.trim() || "";
  if (!siteId && !participant) return basePath;
  const params = new URLSearchParams();
  if (siteId) params.set("site", siteId);
  if (participant) params.set("participant", participant);
  return `${basePath}?${params.toString()}`;
}

export function canAccessDataCollection(normalizedRoles: string[]): boolean {
  const screenAvailable = isDemoBuild()
    ? isScreenAvailable("ecrf")
    : isScreenAvailable("study") || isScreenAvailable("ecrf");
  return (
    screenAvailable && hasRequiredRole(normalizedRoles, DATA_COLLECTION_ROLES)
  );
}

export function canAccessSupportHub(normalizedRoles: string[]): boolean {
  return (
    isScreenAvailable("tickets") &&
    hasRequiredRole(normalizedRoles, STAFF_HUB_ROLES)
  );
}

export function canAccessKnowledgeHub(normalizedRoles: string[]): boolean {
  return (
    isScreenAvailable("knowledge") &&
    hasRequiredRole(normalizedRoles, STAFF_HUB_ROLES)
  );
}

function extractParticipantNodeFromQueryValue(
  value: unknown
): { kind: "enrollment" | "participant"; id: string } | null {
  const parsed = parseNodeRef(value);
  if (parsed?.kind === "enrollment" || parsed?.kind === "participant") {
    return { kind: parsed.kind, id: parsed.id };
  }
  if (typeof value === "string") {
    for (const kind of ["enrollment", "participant"] as const) {
      const prefix = `${kind}:`;
      if (value.startsWith(prefix)) {
        const rawId = value.slice(prefix.length).split("@")[0]?.trim() || "";
        if (rawId) return { kind, id: rawId };
      }
    }
  }
  return null;
}

function canonicalParticipantNodeFromSummary(
  item: SubjectSummary | undefined
): { kind: "enrollment" | "participant"; id: string } | null {
  if (!item) return null;
  const enrollment = parseNodeRef(item.enrollment_ref);
  if (enrollment?.kind === "enrollment") {
    return { kind: "enrollment", id: enrollment.id };
  }
  const fallback = tryNodeRef("participant", item.id);
  return fallback ? { kind: "participant", id: fallback.id } : null;
}

function findCanvasParticipantBySubject(
  canvasStore:
    { knownParticipants?: Record<string, SubjectSummary> } | null | undefined,
  subjectCode: string
): SubjectSummary | undefined {
  return subjectCode && canvasStore?.knownParticipants
    ? Object.values(canvasStore.knownParticipants).find(
        (item) => item?.subject_id === subjectCode
      )
    : undefined;
}

function findCanvasParticipantByNode(
  canvasStore:
    | {
        knownParticipants?: Record<string, SubjectSummary>;
        knownParticipantsByEnrollmentId?: Record<string, SubjectSummary>;
      }
    | null
    | undefined,
  node: { kind: "enrollment" | "participant"; id: string } | null | undefined
): SubjectSummary | undefined {
  if (!node || !canvasStore) return undefined;
  return node.kind === "enrollment"
    ? (canvasStore.knownParticipantsByEnrollmentId?.[node.id] ??
        canvasStore.knownParticipants?.[node.id])
    : canvasStore.knownParticipants?.[node.id];
}

function lookupKnownParticipant(
  studyCode: string,
  candidate: {
    node?: { kind: "enrollment" | "participant"; id: string } | null;
    subjectCode?: string;
    enrollmentId?: string;
  },
  canvasStore?: {
    studyCode?: string;
    knownParticipants?: Record<string, SubjectSummary>;
    knownParticipantsByEnrollmentId?: Record<string, SubjectSummary>;
  } | null,
  clinicalSubjects?: ReadonlyArray<{
    id?: string;
    recordId?: string;
    siteId?: string;
    site_id?: string;
  }>
): { siteId: string; subjectCode: string } {
  let subjectCode = "";
  if (studyCode && canvasStore?.studyCode === studyCode) {
    const hit =
      findCanvasParticipantByNode(canvasStore, candidate.node) ??
      (candidate.enrollmentId
        ? canvasStore.knownParticipantsByEnrollmentId?.[candidate.enrollmentId]
        : undefined) ??
      findCanvasParticipantBySubject(canvasStore, candidate.subjectCode || "");
    subjectCode = cleanQueryString(hit?.subject_id);
    const siteId = cleanQueryString(hit?.site_id);
    if (siteId) return { siteId, subjectCode };
  }
  if (Array.isArray(clinicalSubjects)) {
    const hit = clinicalSubjects.find(
      (item) =>
        (candidate.node && item?.recordId === candidate.node.id) ||
        (candidate.subjectCode && item?.id === candidate.subjectCode)
    );
    subjectCode = subjectCode || cleanQueryString(hit?.id);
    const siteId = cleanQueryString(hit?.siteId ?? hit?.site_id);
    if (siteId) return { siteId, subjectCode };
  }
  if (isDemoBuild() && studyCode === DEMO_STUDY.code) {
    const hit = DEMO_PARTICIPANTS.find(
      (item) =>
        (candidate.node &&
          (item.enrollmentUuid === candidate.node.id ||
            item.participantUuid === candidate.node.id)) ||
        (candidate.enrollmentId &&
          item.enrollmentUuid === candidate.enrollmentId) ||
        (candidate.subjectCode && item.subjectCode === candidate.subjectCode)
    );
    subjectCode = subjectCode || cleanQueryString(hit?.subjectCode);
    const siteId = cleanQueryString(hit?.siteCode);
    if (siteId) return { siteId, subjectCode };
  }
  return { siteId: "", subjectCode };
}

/**
 * Resolves the active participant and kernel enrollment ID from Clinical Canvas state
 * when the current study matches the canvas store's loaded study.
 */
export function resolveCanvasParticipantContext(
  activeStudyCode: string,
  routeQuery: LocationQuery | Record<string, unknown> | undefined,
  canvasStore: {
    studyCode?: string;
    knownParticipants?: Record<string, SubjectSummary>;
    knownParticipantsByEnrollmentId?: Record<string, SubjectSummary>;
    record?: { subjectCode?: string; enrollmentId?: string | null };
    participantsFilter?: { siteId?: string };
  }
): { subjectCode: string; participantRef: string; enrollmentId: string } {
  const empty = { subjectCode: "", participantRef: "", enrollmentId: "" };
  const study = activeStudyCode.trim();
  if (!study || canvasStore.studyCode !== study) return empty;
  const explicitSite =
    cleanQueryString(routeQuery?.site) ||
    cleanQueryString(routeQuery?.siteId) ||
    cleanQueryString(canvasStore.participantsFilter?.siteId);
  const parsedRef =
    parseNodeRef(routeQuery?.participant) ?? parseNodeRef(routeQuery?.node);
  const participantNode =
    parsedRef?.kind === "enrollment" || parsedRef?.kind === "participant"
      ? { kind: parsedRef.kind, id: parsedRef.id }
      : null;
  const extractedNode =
    participantNode ??
    extractParticipantNodeFromQueryValue(routeQuery?.participant) ??
    extractParticipantNodeFromQueryValue(routeQuery?.node);
  const rawParticipantParam = cleanQueryString(routeQuery?.participant);
  const rawParticipantCode =
    !extractedNode && !rawParticipantParam.includes(":")
      ? rawParticipantParam
      : "";
  const known =
    findCanvasParticipantByNode(canvasStore, extractedNode) ??
    findCanvasParticipantBySubject(canvasStore, rawParticipantCode);
  if (explicitSite && (extractedNode || rawParticipantCode)) {
    const routeTargetSite =
      cleanQueryString(known?.site_id) ||
      lookupKnownParticipant(
        study,
        { node: extractedNode, subjectCode: rawParticipantCode },
        canvasStore
      ).siteId;
    if (
      routeTargetSite &&
      routeTargetSite.toUpperCase() !== explicitSite.toUpperCase()
    ) {
      return empty;
    }
  }

  let fallbackRecordSubject = cleanQueryString(canvasStore.record?.subjectCode);
  if (fallbackRecordSubject && explicitSite) {
    const recordSite = lookupKnownParticipant(
      study,
      {
        subjectCode: fallbackRecordSubject,
        enrollmentId: cleanQueryString(canvasStore.record?.enrollmentId),
      },
      canvasStore
    ).siteId;
    if (recordSite && recordSite.toUpperCase() !== explicitSite.toUpperCase()) {
      fallbackRecordSubject = "";
    }
  }

  const subjectCode =
    known?.subject_id || rawParticipantCode || fallbackRecordSubject || "";
  const persistedEnrollment = parseNodeRef(known?.enrollment_ref);
  const resolvedRefNode =
    (persistedEnrollment?.kind === "enrollment"
      ? { kind: "enrollment" as const, id: persistedEnrollment.id }
      : (participantNode ?? canonicalParticipantNodeFromSummary(known))) ??
    canonicalParticipantNodeFromSummary(
      findCanvasParticipantBySubject(canvasStore, subjectCode)
    );
  const participantRef = resolvedRefNode ? formatNodeRef(resolvedRefNode) : "";
  const enrollmentId =
    (persistedEnrollment?.kind === "enrollment"
      ? persistedEnrollment.id
      : "") ||
    (extractedNode?.kind === "enrollment" ? extractedNode.id : "") ||
    (subjectCode &&
    canvasStore.record?.subjectCode === subjectCode &&
    canvasStore.record?.enrollmentId
      ? canvasStore.record.enrollmentId
      : "");
  return { subjectCode, participantRef, enrollmentId };
}

/**
 * Resolves URL-first study, site, and participant scope with read-only fallback
 * to in-memory `studyCanvas` and `clinicalScope` stores (never fabricating IDs outside demo mode).
 */
export function resolveActiveWorkspaceScope(
  route:
    | {
        params?: Record<string, unknown>;
        query?: LocationQuery | Record<string, unknown>;
      }
    | null
    | undefined,
  canvasStore?: {
    studyCode?: string;
    knownParticipants?: Record<string, SubjectSummary>;
    knownParticipantsByEnrollmentId?: Record<string, SubjectSummary>;
    record?: { subjectCode?: string; enrollmentId?: string | null };
    participantsFilter?: { siteId?: string };
  } | null,
  clinicalStore?: {
    activeStudyId?: string;
    activeSiteId?: string;
    activeSubjectId?: string;
    subjects?: ReadonlyArray<{
      id?: string;
      recordId?: string;
      siteId?: string;
      site_id?: string;
    }>;
  } | null
): WorkspaceScopeSnapshot {
  const effectiveClinical =
    clinicalStore !== undefined
      ? clinicalStore
      : readInstantiatedClinicalScope();
  const piniaRoot = readPiniaClinicalRoot();
  const clinicalSubjects =
    clinicalStore?.subjects ??
    piniaRoot?.clinicalScope?.subjects ??
    piniaRoot?.clinical?.subjects;
  const allowClinicalFallback = Boolean(effectiveClinical);
  const routeParamStudy = cleanQueryString(route?.params?.studyCode);
  const routeQueryStudy =
    cleanQueryString(route?.query?.studyId) ||
    cleanQueryString(route?.query?.study);
  const routeStudy = routeParamStudy || routeQueryStudy;

  const studyCode =
    routeStudy ||
    cleanQueryString(canvasStore?.studyCode) ||
    (allowClinicalFallback
      ? cleanQueryString(effectiveClinical?.activeStudyId)
      : "") ||
    cleanQueryString(getSyncedStudyScope());

  const hasExplicitStandaloneStudyQuery = Boolean(
    !routeParamStudy && routeQueryStudy
  );
  const routeSite =
    cleanQueryString(route?.query?.site) ||
    cleanQueryString(route?.query?.siteId);
  const extractedRouteParticipantNode =
    extractParticipantNodeFromQueryValue(route?.query?.participant) ??
    extractParticipantNodeFromQueryValue(route?.query?.node);
  const routeNodeLookup = extractedRouteParticipantNode
    ? lookupKnownParticipant(
        studyCode,
        { node: extractedRouteParticipantNode },
        canvasStore,
        clinicalSubjects
      )
    : { siteId: "", subjectCode: "" };
  const participantSite = !routeSite ? routeNodeLookup.siteId : "";

  let storeSite = "";
  if (!routeSite && studyCode) {
    if (canvasStore?.studyCode === studyCode) {
      storeSite = cleanQueryString(canvasStore.participantsFilter?.siteId);
    }
    if (
      !storeSite &&
      allowClinicalFallback &&
      !hasExplicitStandaloneStudyQuery &&
      cleanQueryString(effectiveClinical?.activeStudyId) === studyCode
    ) {
      storeSite = cleanQueryString(effectiveClinical?.activeSiteId);
    }
  }

  const explicitSiteId = routeSite || storeSite;
  const siteId = routeSite || participantSite || storeSite;

  const rawParticipantParam = cleanQueryString(route?.query?.participant);
  const rawNodeParam = cleanQueryString(route?.query?.node);
  const rawVersionParam = cleanQueryString(route?.query?.version);
  const parsedParticipantParam = parseNodeRef(rawParticipantParam);
  const parsedNodeParam = parseNodeRef(rawNodeParam);
  const parsedVersionParam = parseNodeRef(rawVersionParam);
  const routeSubject =
    cleanQueryString(route?.query?.subjectId) ||
    cleanQueryString(route?.query?.subject) ||
    (!parsedParticipantParam && !rawParticipantParam.includes(":")
      ? rawParticipantParam
      : "");
  const routeEnrollment = cleanQueryString(route?.query?.enrollmentId);
  const canvasParticipant = canvasStore
    ? resolveCanvasParticipantContext(studyCode, route?.query, canvasStore)
    : { subjectCode: "", participantRef: "", enrollmentId: "" };

  const rawClinicalSubject = cleanQueryString(
    effectiveClinical?.activeSubjectId
  );
  const verifiedClinicalSubject =
    rawClinicalSubject &&
    (rawClinicalSubject !== "SUBJ-001" ||
      Boolean(clinicalSubjects?.some((s) => s?.id === rawClinicalSubject)))
      ? rawClinicalSubject
      : "";
  const clinicalSiteId = cleanQueryString(effectiveClinical?.activeSiteId);
  const siteMatchesClinicalStore =
    !routeSite || !clinicalSiteId || clinicalSiteId === routeSite;

  const candidateSubjectCode =
    routeSubject ||
    canvasParticipant.subjectCode ||
    routeNodeLookup.subjectCode ||
    (allowClinicalFallback &&
    !hasExplicitStandaloneStudyQuery &&
    !extractedRouteParticipantNode &&
    siteMatchesClinicalStore &&
    studyCode &&
    cleanQueryString(effectiveClinical?.activeStudyId) === studyCode
      ? verifiedClinicalSubject
      : "");

  const knownParticipantSiteForActive = explicitSiteId
    ? lookupKnownParticipant(
        studyCode,
        {
          node: extractedRouteParticipantNode,
          subjectCode: candidateSubjectCode,
          enrollmentId: routeEnrollment || canvasParticipant.enrollmentId,
        },
        canvasStore,
        clinicalSubjects
      ).siteId
    : "";
  const participantMatchesExplicitSite =
    !explicitSiteId ||
    !knownParticipantSiteForActive ||
    knownParticipantSiteForActive.toUpperCase() ===
      explicitSiteId.toUpperCase();

  const subjectCode = participantMatchesExplicitSite
    ? candidateSubjectCode
    : "";

  let participantRef = !participantMatchesExplicitSite
    ? ""
    : routeSubject && routeSubject !== canvasParticipant.subjectCode
      ? ""
      : canvasParticipant.participantRef;
  if (
    participantMatchesExplicitSite &&
    !participantRef &&
    (parsedParticipantParam?.kind === "enrollment" ||
      parsedParticipantParam?.kind === "participant")
  ) {
    participantRef = formatNodeRef({
      kind: parsedParticipantParam.kind,
      id: parsedParticipantParam.id,
    });
  }
  if (
    participantMatchesExplicitSite &&
    !participantRef &&
    subjectCode &&
    studyCode &&
    canvasStore?.studyCode === studyCode
  ) {
    const refNode = canonicalParticipantNodeFromSummary(
      findCanvasParticipantBySubject(canvasStore, subjectCode)
    );
    if (refNode) participantRef = formatNodeRef(refNode);
  }

  const enrollmentId = !participantMatchesExplicitSite
    ? ""
    : (routeSubject
        ? routeEnrollment
        : routeEnrollment || canvasParticipant.enrollmentId) || "";

  const recordParticipantParam =
    routeParamStudy && participantMatchesExplicitSite
      ? parsedParticipantParam?.kind === "enrollment" ||
        parsedParticipantParam?.kind === "participant"
        ? formatNodeRef({
            kind: parsedParticipantParam.kind,
            id: parsedParticipantParam.id,
          })
        : !rawParticipantParam.includes(":")
          ? rawParticipantParam
          : ""
      : "";
  const isParticipantInspectorNode =
    parsedNodeParam?.kind === "enrollment" ||
    parsedNodeParam?.kind === "participant" ||
    Boolean(extractParticipantNodeFromQueryValue(rawNodeParam));
  const inspectorNodeParam =
    !participantMatchesExplicitSite && isParticipantInspectorNode
      ? ""
      : routeParamStudy && parsedNodeParam
        ? formatNodeRef(parsedNodeParam)
        : routeParamStudy
          ? rawNodeParam
          : "";
  const versionParam =
    routeParamStudy && parsedVersionParam?.kind === "protocol_version"
      ? formatNodeRef(parsedVersionParam)
      : routeParamStudy && parsedNodeParam?.kind === "protocol_version"
        ? formatNodeRef(parsedNodeParam)
        : "";

  return {
    studyCode,
    siteId,
    explicitSiteId,
    subjectCode,
    participantRef,
    enrollmentId,
    recordParticipantParam,
    inspectorNodeParam,
    versionParam,
  };
}

export function resolveWorkspaceNavigationScope(
  route?: {
    params?: Record<string, unknown>;
    query?: LocationQuery | Record<string, unknown>;
  } | null,
  canvasStore?: {
    studyCode?: string;
    knownParticipants?: Record<string, SubjectSummary>;
    knownParticipantsByEnrollmentId?: Record<string, SubjectSummary>;
    record?: { subjectCode?: string; enrollmentId?: string | null };
    participantsFilter?: { siteId?: string };
  } | null,
  clinicalStore?: {
    activeStudyId?: string;
    activeSiteId?: string;
    activeSubjectId?: string;
  } | null,
  fallbackStudyCode?: string
): WorkspaceScopeSnapshot {
  const resolved = resolveActiveWorkspaceScope(
    route,
    canvasStore,
    clinicalStore
  );
  if (!resolved.studyCode && fallbackStudyCode?.trim()) {
    return {
      ...resolved,
      studyCode: fallbackStudyCode.trim(),
    };
  }
  return resolved;
}

/**
 * Builds the Data collection workspace path: targets Clinical Canvas Conduct (`/studies` or
 * `/studies/:studyCode?stage=conduct...`) outside demo mode, and `/ecrf` in static demo builds.
 */
export function buildDataCollectionPath(context: {
  studyCode?: string;
  siteId?: string;
  participantRef?: string;
  subjectCode?: string;
  enrollmentId?: string | null;
}): string {
  const studyCode = context.studyCode?.trim() || "";
  const siteId = context.siteId?.trim() || "";
  if (isDemoBuild()) {
    const subjectCode = context.subjectCode?.trim() || "";
    const enrollmentId = context.enrollmentId?.trim() || "";
    if (!studyCode && !siteId && !subjectCode && !enrollmentId) return "/ecrf";
    const params = new URLSearchParams();
    if (studyCode) {
      params.set("studyId", studyCode);
    }
    if (siteId) {
      params.set("siteId", siteId);
    }
    if (subjectCode) {
      params.set("subjectId", subjectCode);
    }
    if (enrollmentId) {
      params.set("enrollmentId", enrollmentId);
    }
    return `/ecrf?${params.toString()}`;
  }

  if (!studyCode) {
    return "/studies?stage=conduct&section=participants";
  }

  const params = new URLSearchParams();
  params.set("stage", "conduct");
  if (siteId) {
    params.set("site", siteId);
  }
  const participantRef = context.participantRef?.trim() || "";
  const subjectCode = context.subjectCode?.trim() || "";
  const parsedParticipant =
    parseNodeRef(participantRef) ?? tryNodeRef("participant", participantRef);
  if (
    parsedParticipant?.kind === "enrollment" ||
    parsedParticipant?.kind === "participant"
  ) {
    params.set(
      "participant",
      formatNodeRef({ kind: parsedParticipant.kind, id: parsedParticipant.id })
    );
  } else if (subjectCode) {
    params.set("subject", subjectCode);
  } else {
    params.set("section", "participants");
  }
  return `/studies/${encodeURIComponent(studyCode)}?${params.toString()}`;
}
