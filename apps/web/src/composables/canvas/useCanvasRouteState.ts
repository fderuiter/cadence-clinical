import { computed, type Ref } from "vue";
import type { RouteLocationNormalizedLoaded } from "vue-router";
import type { EcrfForm } from "../../api/ecrfFormsApi";
import type { SubjectSummary } from "../../api/executionApi";
import type { KernelObservation } from "../../api/kernelApi";
import { canResolveNodesRemotely } from "../../canvas/nodeResolver";
import {
  STAGES,
  findSection,
  findStage,
  isParticipantState,
} from "../../canvas/lifecycle";
import type { NodeRef } from "../../canvas/nodeRef";
import { useCanvasSelection } from "../useCanvasSelection";
import { isSubjectCompatibleWithSite } from "../../stores/workspaceScope";
import {
  enrollmentIdFromParticipant,
  participantNodeRef,
  type useStudyCanvasStore,
} from "../../stores/studyCanvas";
import type { useAuthStore } from "../../stores/auth";
import { queryEnum, single } from "./canvasQueryTypes";
import { useCanvasAuthority } from "./useCanvasAuthority";
import { useCanvasZoomState } from "./useCanvasZoomState";

export type StudyCanvasStore = ReturnType<typeof useStudyCanvasStore>;
export type CanvasRouteState = ReturnType<typeof useCanvasRouteState>;

export interface UseCanvasRouteStateOptions {
  route: RouteLocationNormalizedLoaded;
  authStore: ReturnType<typeof useAuthStore>;
  canvas: StudyCanvasStore;
  loadedForm: Ref<EcrfForm | null>;
  loadedObservation: Ref<KernelObservation | null>;
  resolvedLineage: Ref<{ siteCode: string; subjectCode: string } | null>;
  resolvedParticipantId: Ref<string>;
}

export function useCanvasRouteState(options: UseCanvasRouteStateOptions) {
  const {
    route,
    authStore,
    canvas,
    loadedForm,
    loadedObservation,
    resolvedLineage,
    resolvedParticipantId,
  } = options;
  const authority = useCanvasAuthority(authStore);

  const studyCode = computed(() => single(route.params.studyCode).trim());
  const section = computed(() => findSection(route.query.section)?.section);
  const stage = computed(
    () =>
      findSection(route.query.section)?.stage ?? findStage(route.query.stage)
  );
  const statusFilter = computed(() => {
    const s = single(route.query.status);
    return isParticipantState(s) ? s : "";
  });
  const queryStatusFilter = computed(() =>
    queryEnum(route.query.status, ["open", "answered", "closed", "cancelled"])
  );
  const queryOwnerFilter = computed(() =>
    queryEnum(route.query.owner, ["site", "monitor", "data_manager"])
  );
  const queryOriginFilter = computed(() =>
    queryEnum(route.query.origin, ["manual", "system"])
  );
  const queryPriorityFilter = computed(() =>
    queryEnum(route.query.priority, ["low", "normal", "high"])
  );
  const queryEscalatedFilter = computed(() =>
    queryEnum(route.query.escalated, ["true", "false"])
  );
  const queryAssigneeFilter = computed(() =>
    single(route.query.assignee).trim()
  );
  const siteFilter = computed(() =>
    (single(route.query.site) || single(route.query.siteId)).trim()
  );
  const participantSearchFilter = computed(() => single(route.query.q).trim());
  const queryParticipantFilter = computed(() => {
    const raw = single(route.query.subject).trim();
    if (!raw) return "";
    if (
      siteFilter.value &&
      !isSubjectCompatibleWithSite(studyCode.value, siteFilter.value, raw)
    ) {
      return "";
    }
    return raw;
  });
  const queryChangedFilter = computed(() =>
    queryEnum(route.query.changed, ["true", "false"])
  );

  function isParticipantNodePending(node: NodeRef | null | undefined): boolean {
    if (!studyCode.value || !node) return false;
    if (canvas.findKnownParticipant(node)) return false;
    if (node.kind === "enrollment") {
      return (
        Boolean(canvas.enrollmentLookups[node.id]) ||
        !canvas.failedEnrollmentIds[node.id]
      );
    }
    return (
      Boolean(canvas.participantLookups[node.id]) ||
      !canvas.failedParticipantIds[node.id]
    );
  }

  const loadedFormParticipant = computed<SubjectSummary | null>(() => {
    const pid = loadedForm.value?.participant_id;
    return pid ? (canvas.knownParticipants[pid] ?? null) : null;
  });
  const lineageParticipant = computed<SubjectSummary | null>(() =>
    resolvedParticipantId.value
      ? (canvas.knownParticipants[resolvedParticipantId.value] ?? null)
      : null
  );

  const selection = useCanvasSelection({
    query: () => route.query,
    knownParticipants: () => canvas.knownParticipants,
    findParticipant: (node) => canvas.findKnownParticipant(node),
    loadedFormParticipant,
    lineageParticipant,
    isParticipantNodePending,
    canResolveRemotely: canResolveNodesRemotely,
  });

  const rawParticipantQuery = computed(() =>
    single(route.query.participant).trim()
  );
  const participantCodeQuery = computed(() =>
    !selection.recordRef.value && !rawParticipantQuery.value.includes(":")
      ? rawParticipantQuery.value
      : ""
  );
  const codeQueryParticipant = computed<SubjectSummary | null>(() => {
    if (!participantCodeQuery.value) return null;
    return (
      Object.values(canvas.knownParticipants).find(
        (item) => item?.subject_id === participantCodeQuery.value
      ) ?? null
    );
  });
  const hasRecordScope = computed(() =>
    Boolean(selection.recordRef.value || participantCodeQuery.value)
  );
  const isParticipantRecordOpen = computed(
    () =>
      hasRecordScope.value && stage.value?.id === "conduct" && !section.value
  );
  const recordParticipant = computed<SubjectSummary | null>(
    () => selection.recordParticipant.value ?? codeQueryParticipant.value
  );
  const activeFormParticipant = computed<SubjectSummary | null>(
    () => selection.activeFormParticipant.value ?? codeQueryParticipant.value
  );
  const activeParticipantNodeText = computed(() => {
    if (selection.activeParticipantNodeText.value) {
      return selection.activeParticipantNodeText.value;
    }
    return codeQueryParticipant.value
      ? participantNodeRef(codeQueryParticipant.value)
      : "";
  });
  const inspectedParticipant = computed<SubjectSummary | null>(
    () =>
      selection.inspectedParticipant.value ??
      (!selection.explicitNode.value &&
      !selection.selectedVersionText.value &&
      !selection.openObservationRef.value &&
      !selection.openFormId.value &&
      !selection.proposalRef.value
        ? codeQueryParticipant.value
        : null)
  );

  const conductSubjectQuery = computed(() => {
    if (hasRecordScope.value || section.value?.id === "queries") return "";
    if (stage.value && stage.value.id !== "conduct") return "";
    return single(route.query.subject).trim();
  });
  const inspectorContextParticipant = computed<SubjectSummary | null>(
    () =>
      inspectedParticipant.value ??
      (!selection.explicitNode.value ? activeFormParticipant.value : null)
  );

  const highlightItemQuery = computed(() => single(route.query.item).trim());
  const initialSpecId = computed(() => single(route.query.spec).trim());
  const initialVisitId = computed(() => single(route.query.visit).trim());
  const hasOpenForm = computed(
    () => selection.isNewForm.value || Boolean(selection.openFormId.value)
  );
  const askText = computed(() => single(route.query.ask).trim());

  const isRecordParticipantLoading = computed(() =>
    selection.recordRef.value
      ? isParticipantNodePending(selection.recordRef.value)
      : Boolean(
          studyCode.value &&
          participantCodeQuery.value &&
          !codeQueryParticipant.value &&
          canvas.participantCodeLookups?.[participantCodeQuery.value]
        )
  );

  const activeEnrollmentId = computed(() => {
    const persisted = enrollmentIdFromParticipant(activeFormParticipant.value);
    if (persisted) return persisted;
    if (
      activeFormParticipant.value &&
      canvas.record.subjectCode === activeFormParticipant.value.subject_id &&
      canvas.record.enrollmentId
    ) {
      return canvas.record.enrollmentId;
    }
    if (selection.recordRef.value?.kind === "enrollment") {
      return selection.recordRef.value.id;
    }
    return loadedForm.value?.enrollment_id ?? null;
  });

  const navigatorStages = computed(() =>
    stage.value ? [stage.value] : STAGES.filter((s) => s.sections.length)
  );
  const isDataWorklistSection = computed(
    () => section.value?.id === "queries" || section.value?.id === "validation"
  );

  const zoom = useCanvasZoomState({
    studyCode,
    stage,
    section,
    siteFilter,
    recordRef: selection.recordRef,
    selectedNode: selection.selectedNode,
    selectedParticipant: selection.selectedParticipant,
    recordParticipant,
    loadedFormParticipant,
    lineageParticipant,
    participantCodeQuery,
    resolvedLineage,
    isParticipantRecordOpen,
    hasOpenForm,
    isNewForm: selection.isNewForm,
    openFormId: selection.openFormId,
    openObservationRef: selection.openObservationRef,
    proposalRef: selection.proposalRef,
    initialSpecId,
    initialVisitId,
    loadedForm,
    loadedObservation,
    activeParticipantNodeText,
  });

  return {
    ...selection,
    ...zoom,
    ...authority,
    studyCode,
    section,
    stage,
    statusFilter,
    queryStatusFilter,
    queryOwnerFilter,
    queryOriginFilter,
    queryPriorityFilter,
    queryEscalatedFilter,
    queryAssigneeFilter,
    siteFilter,
    participantSearchFilter,
    queryParticipantFilter,
    queryChangedFilter,
    rawParticipantQuery,
    participantCodeQuery,
    codeQueryParticipant,
    hasRecordScope,
    isParticipantRecordOpen,
    recordParticipant,
    activeFormParticipant,
    activeParticipantNodeText,
    inspectedParticipant,
    conductSubjectQuery,
    inspectorContextParticipant,
    highlightItemQuery,
    initialSpecId,
    initialVisitId,
    hasOpenForm,
    askText,
    isRecordParticipantLoading,
    activeEnrollmentId,
    navigatorStages,
    isDataWorklistSection,
  };
}
