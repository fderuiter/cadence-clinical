import type { Ref } from "vue";
import type {
  LocationQueryRaw,
  RouteLocationNormalizedLoaded,
  Router,
} from "vue-router";
import type { EcrfForm } from "../../api/ecrfFormsApi";
import type { SubjectSummary } from "../../api/executionApi";
import type {
  KernelObservation,
  KernelOrganizationSummary,
  KernelProtocolVersion,
  KernelSiteSummary,
  KernelStudySummary,
} from "../../api/kernelApi";
import type { SoaContextSnapshot } from "../../components/canvas/soaInspectorContext";
import type { useAuthStore } from "../../stores/auth";
import type { useKnowledgeStore } from "../../stores/knowledge.js";
import {
  enrollmentIdFromParticipant,
  type useStudyCanvasStore,
} from "../../stores/studyCanvas";
import { isDemoBuild } from "../../utils/demoMode";
import type { CanvasInspectorHandle } from "./useInspectorScrollPin";

export interface CanvasCore {
  route: RouteLocationNormalizedLoaded;
  router: Router;
  authStore: ReturnType<typeof useAuthStore>;
  knowledgeStore: ReturnType<typeof useKnowledgeStore>;
  canvas: ReturnType<typeof useStudyCanvasStore>;
  inAppShell: boolean;
  inspectorRef: Ref<CanvasInspectorHandle | null>;
  observationViewRef: Ref<{ discardCorrection?: () => void } | null>;
  paletteOpen: Ref<boolean>;
  loadedForm: Ref<EcrfForm | null>;
  formWorkspaceDirty: Ref<boolean>;
  observationWorkspaceDirty: Ref<boolean>;
  loadedObservation: Ref<KernelObservation | null>;
  resolvedLineage: Ref<{ siteCode: string; subjectCode: string } | null>;
  resolvedParticipantId: Ref<string>;
  isResolvingConductSubject: Ref<boolean>;
  soaSnapshot: Ref<SoaContextSnapshot>;
  focusedSoaCell: Ref<{ visitId: string | null; specId: string | null } | null>;
}

export type {
  EcrfForm,
  KernelObservation,
  KernelOrganizationSummary,
  KernelProtocolVersion,
  KernelSiteSummary,
  KernelStudySummary,
  SubjectSummary,
};

export interface StudyQuery {
  stage?: string;
  section?: string;
  status?: string;
  owner?: string;
  origin?: string;
  priority?: string;
  escalated?: string;
  assignee?: string;
  site?: string;
  q?: string;
  subject?: string;
  changed?: string;
  version?: string;
  node?: string;
  participant?: string;
  form?: string;
  item?: string;
  spec?: string;
  visit?: string;
  observation?: string;
  proposal?: string;
  ask?: string;
}

export interface WorkspaceBranchSnapshot {
  key: string;
  groupKey: string;
  depth: number;
  targets: Array<string | (() => HTMLElement | null)>;
  subjectCode: string;
  formId: string;
  isNewForm: boolean;
  specId: string;
  visitId: string;
  highlightItemId: string;
}

export const SECTION_HEADING_TARGETS: Record<string, string[]> = {
  participants: ["#participants-title"],
  "protocol-versions": ["#protocol-versions-title"],
  "schedule-of-activities": ["#schedule-of-activities-title"],
  sites: ["#sites-section-title", "#study-sites-title"],
  "site-activation": ["#site-activation-title"],
  "startup-greenlight": ["#ctms-greenlight-title"],
  "site-milestones": ["#ctms-milestones-title"],
  delegation: ["#ctms-delegation-title"],
  "monitoring-visits": ["#ctms-monitoring-title"],
  supply: ["#rtsm-supply-title"],
  documents: [
    "#document-grid-heading",
    "#cra-qc-queue-heading",
    "#btn-etmf-tab-binder",
  ],
  training: ["#study-training-title"],
  queries: ["#study-queries-title"],
  locks: ["#study-locks-title"],
  validation: ["#study-validation-title"],
  exports: ["#study-exports-title"],
};

export function single(value: unknown): string {
  return typeof value === "string" ? value : "";
}

export function queryEnum(value: unknown, allowed: readonly string[]): string {
  const clean = single(value).toLowerCase();
  return allowed.includes(clean) ? clean : "";
}

export function formatFormLabel(form: EcrfForm): string {
  const title = form.collection_title || form.collection_spec_id;
  return form.planned_activity_id
    ? `${title} · ${form.planned_activity_id}`
    : title;
}

export function participantMatchesActiveSite(
  participant: Pick<SubjectSummary, "site_id"> | null | undefined,
  targetSite: string
): boolean {
  const activeSite = (targetSite || "").trim();
  const participantSite = (participant?.site_id || "").trim();
  if (!activeSite || !participantSite) return true;
  return participantSite.toUpperCase() === activeSite.toUpperCase();
}

export function buildStudyLocation(query: StudyQuery, code: string) {
  const nextQuery: LocationQueryRaw = {};
  for (const [key, value] of Object.entries(query)) {
    if (value) nextQuery[key] = value;
  }
  return { name: "study", params: { studyCode: code }, query: nextQuery };
}

interface HandoffRouteState {
  studyCode: Ref<string>;
  siteFilter: Ref<string>;
  zoomSite: Ref<string>;
  activeParticipantNodeText: Ref<string>;
  activeFormParticipant: Ref<SubjectSummary | null>;
  openFormId: Ref<string | null>;
  initialSpecId: Ref<string>;
  initialVisitId: Ref<string>;
  highlightItemQuery: Ref<string>;
}

interface HandoffCanvasStore {
  record: { subjectCode: string | null; enrollmentId: string | null };
}

export function resolveSiteForFormLink(
  state: HandoffRouteState
): string | undefined {
  if (state.siteFilter.value) return state.siteFilter.value;
  if (!state.activeParticipantNodeText.value && state.zoomSite.value) {
    return state.zoomSite.value;
  }
  return undefined;
}

function resolveHandoffEnrollmentId(
  participant: SubjectSummary,
  canvas: HandoffCanvasStore,
  loadedForm: EcrfForm | null
): string | null {
  const persisted = enrollmentIdFromParticipant(participant);
  if (persisted) return persisted;
  if (canvas.record.subjectCode === participant.subject_id) {
    return canvas.record.enrollmentId;
  }
  return loadedForm?.participant_id === participant.id
    ? (loadedForm.enrollment_id ?? null)
    : null;
}

function applyActiveFormHandoffFields(
  query: LocationQueryRaw,
  state: HandoffRouteState,
  loadedForm: EcrfForm | null
): void {
  if (state.openFormId.value) query.formId = state.openFormId.value;
  const specId = loadedForm?.collection_spec_id || state.initialSpecId.value;
  if (specId) query.collectionSpecId = specId;
  const visitId = loadedForm?.planned_activity_id || state.initialVisitId.value;
  if (visitId) {
    query.plannedActivityId = visitId;
    query.visitId = visitId;
  }
  if (state.highlightItemQuery.value) {
    query.itemId = state.highlightItemQuery.value;
  }
}

export function buildEcrfHandoffLocation(
  participant: SubjectSummary,
  state: HandoffRouteState,
  canvas: HandoffCanvasStore,
  loadedForm: EcrfForm | null
) {
  if (!isDemoBuild()) return null;
  const query: LocationQueryRaw = {
    studyId: state.studyCode.value,
    subjectId: participant.subject_id,
  };
  const isActive = state.activeFormParticipant.value?.id === participant.id;
  const siteId = participant.site_id || (isActive ? state.zoomSite.value : "");
  if (siteId) query.siteId = siteId;
  const enrollmentId = resolveHandoffEnrollmentId(
    participant,
    canvas,
    loadedForm
  );
  if (enrollmentId) query.enrollmentId = enrollmentId;
  if (isActive) applyActiveFormHandoffFields(query, state, loadedForm);
  return { name: "ecrf", query };
}
