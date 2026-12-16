import type { LocationQueryRaw } from "vue-router";
import type { EcrfForm } from "../../api/ecrfFormsApi";
import type { SubjectSummary } from "../../api/executionApi";
import { enrollmentIdFromParticipant } from "../../stores/studyCanvas";
import { isDemoBuild } from "../../utils/demoMode";
import type { StudyQuery } from "./canvasQueryTypes";
import type { CanvasRouteState, StudyCanvasStore } from "./useCanvasRouteState";

export function buildStudyLocation(query: StudyQuery, code: string) {
  const nextQuery: LocationQueryRaw = {};
  for (const [key, value] of Object.entries(query)) {
    if (value) nextQuery[key] = value;
  }
  return { name: "study", params: { studyCode: code }, query: nextQuery };
}

export function resolveSiteForFormLink(
  state: CanvasRouteState
): string | undefined {
  if (state.siteFilter.value) return state.siteFilter.value;
  if (!state.activeParticipantNodeText.value && state.zoomSite.value) {
    return state.zoomSite.value;
  }
  return undefined;
}

function resolveHandoffEnrollmentId(
  participant: SubjectSummary,
  canvas: StudyCanvasStore,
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
  state: CanvasRouteState,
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
  state: CanvasRouteState,
  canvas: StudyCanvasStore,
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
