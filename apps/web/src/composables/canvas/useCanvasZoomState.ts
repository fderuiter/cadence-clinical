import { computed, type ComputedRef, type Ref } from "vue";
import type { EcrfForm } from "../../api/ecrfFormsApi";
import type { SubjectSummary } from "../../api/executionApi";
import type { KernelObservation } from "../../api/kernelApi";
import {
  canAnswerQueries,
  canManageParticipants,
  canManageQueries,
  canManageRulePacks,
  canReadEtmf,
  canReviewSource,
  canUnblindParticipant,
  canVerifySource,
} from "../../canvas/authority";
import type { STAGES } from "../../canvas/lifecycle";
import { formatNodeRef, type NodeRef } from "../../canvas/nodeRef";
import type { useAuthStore } from "../../stores/auth";
import { isSubjectCompatibleWithSite } from "../../stores/workspaceScope";
import {
  formatFormLabel,
  participantMatchesActiveSite,
} from "./canvasQueryTypes";

export function useCanvasAuthority(authStore: ReturnType<typeof useAuthStore>) {
  return {
    canManage: computed(() => canManageQueries(authStore)),
    canAnswer: computed(() => canAnswerQueries(authStore)),
    canManageRules: computed(() => canManageRulePacks(authStore)),
    canVerify: computed(() => canVerifySource(authStore)),
    canReview: computed(() => canReviewSource(authStore)),
    canChangeParticipants: computed(() => canManageParticipants(authStore)),
    canUnblindParticipants: computed(() => canUnblindParticipant(authStore)),
    callerAuthKey: computed(() =>
      [
        authStore.isAuthenticated ? "1" : "0",
        authStore.currentPersona ?? "",
        authStore.user?.id ?? "",
        authStore.user?.username ?? "",
        ...(authStore.rawRoles ?? []),
        ...(authStore.assignedSiteIds ?? []),
        ...(authStore.assignedStudyIds ?? []),
      ].join("|")
    ),
    canReadDocuments: computed(() =>
      !authStore.isAuthenticated && (authStore.rawRoles?.length ?? 0) === 0
        ? true
        : canReadEtmf(authStore)
    ),
  };
}

type LifecycleStage = (typeof STAGES)[number];
type LifecycleSection = LifecycleStage["sections"][number];

export interface UseCanvasZoomStateOptions {
  studyCode: ComputedRef<string>;
  stage: ComputedRef<LifecycleStage | undefined>;
  section: ComputedRef<LifecycleSection | undefined>;
  siteFilter: ComputedRef<string>;
  recordRef: ComputedRef<NodeRef | null>;
  selectedNode: ComputedRef<NodeRef | null>;
  selectedParticipant: ComputedRef<SubjectSummary | null>;
  recordParticipant: ComputedRef<SubjectSummary | null>;
  loadedFormParticipant: ComputedRef<SubjectSummary | null>;
  lineageParticipant: ComputedRef<SubjectSummary | null>;
  participantCodeQuery: ComputedRef<string>;
  resolvedLineage: Ref<{ siteCode: string; subjectCode: string } | null>;
  isParticipantRecordOpen: ComputedRef<boolean>;
  hasOpenForm: ComputedRef<boolean>;
  isNewForm: ComputedRef<boolean>;
  openFormId: ComputedRef<string | null>;
  openObservationRef: ComputedRef<string>;
  proposalRef: ComputedRef<string>;
  initialSpecId: ComputedRef<string>;
  initialVisitId: ComputedRef<string>;
  loadedForm: Ref<EcrfForm | null>;
  loadedObservation: Ref<KernelObservation | null>;
  activeParticipantNodeText: ComputedRef<string>;
}

export function useCanvasZoomState(opts: UseCanvasZoomStateOptions) {
  const zoomParticipant = computed(() => {
    const candidate =
      opts.recordParticipant.value ??
      opts.loadedFormParticipant.value ??
      opts.selectedParticipant.value ??
      opts.lineageParticipant.value;
    return participantMatchesActiveSite(candidate, opts.siteFilter.value)
      ? candidate
      : null;
  });

  const zoomParticipantCode = computed(() => {
    if (zoomParticipant.value?.subject_id) {
      return zoomParticipant.value.subject_id;
    }
    if (
      opts.participantCodeQuery.value &&
      isSubjectCompatibleWithSite(
        opts.studyCode.value,
        opts.siteFilter.value,
        opts.participantCodeQuery.value
      )
    ) {
      return opts.participantCodeQuery.value;
    }
    const lineage = opts.resolvedLineage.value;
    if (
      lineage?.subjectCode &&
      (!opts.siteFilter.value ||
        !lineage.siteCode ||
        lineage.siteCode.toUpperCase() === opts.siteFilter.value.toUpperCase())
    ) {
      return lineage.subjectCode;
    }
    return "";
  });

  const zoomSite = computed(
    () =>
      opts.siteFilter.value ||
      zoomParticipant.value?.site_id ||
      opts.resolvedLineage.value?.siteCode ||
      ""
  );

  const zoomCurrent = computed(() => {
    if (opts.openObservationRef.value) return "observation";
    if (opts.hasOpenForm.value) return "form";
    if (zoomParticipantCode.value) {
      return opts.isParticipantRecordOpen.value ? "participant" : "section";
    }
    return zoomSite.value ? "site" : "study";
  });

  const zoomFormLabel = computed(() => {
    if (opts.isNewForm.value) {
      if (opts.initialSpecId.value && opts.initialVisitId.value) {
        return `Forms · ${opts.initialSpecId.value} · ${opts.initialVisitId.value}`;
      }
      return opts.initialSpecId.value
        ? `Forms · ${opts.initialSpecId.value}`
        : "Forms";
    }
    if (
      opts.loadedForm.value &&
      opts.loadedForm.value.form_id === opts.openFormId.value
    ) {
      return formatFormLabel(opts.loadedForm.value);
    }
    return "Case report form";
  });

  const zoomObservationLabel = computed(
    () => opts.loadedObservation.value?.concept || "Observation"
  );

  const workspaceLabel = computed(() => {
    if (opts.proposalRef.value) return "Proposal review";
    if (opts.openObservationRef.value) {
      return `Observation ${zoomObservationLabel.value}`;
    }
    if (opts.hasOpenForm.value) return zoomFormLabel.value;
    if (opts.isParticipantRecordOpen.value) {
      return `${opts.recordParticipant.value?.subject_id ?? (opts.participantCodeQuery.value || "Participant")} data`;
    }
    if (!opts.stage.value) return `${opts.studyCode.value} home`;
    return opts.section.value
      ? `${opts.stage.value.label}: ${opts.section.value.label}`
      : opts.stage.value.label;
  });

  const activeParticipantScopeParam = computed(() => {
    if (opts.recordRef.value) {
      if (
        opts.recordParticipant.value &&
        !participantMatchesActiveSite(
          opts.recordParticipant.value,
          opts.siteFilter.value
        )
      ) {
        return "";
      }
      return formatNodeRef(opts.recordRef.value);
    }
    if (
      opts.participantCodeQuery.value &&
      isSubjectCompatibleWithSite(
        opts.studyCode.value,
        opts.siteFilter.value,
        opts.participantCodeQuery.value
      )
    ) {
      return opts.participantCodeQuery.value;
    }
    return "";
  });

  const activeInspectorParticipantNodeParam = computed(() => {
    if (opts.selectedNode.value) {
      if (
        opts.selectedParticipant.value &&
        !participantMatchesActiveSite(
          opts.selectedParticipant.value,
          opts.siteFilter.value
        )
      ) {
        return "";
      }
      return formatNodeRef(opts.selectedNode.value);
    }
    if (
      !activeParticipantScopeParam.value &&
      opts.activeParticipantNodeText.value
    ) {
      return opts.siteFilter.value && !zoomParticipant.value
        ? ""
        : opts.activeParticipantNodeText.value;
    }
    return "";
  });

  return {
    zoomParticipant,
    zoomParticipantCode,
    zoomSite,
    zoomCurrent,
    zoomFormLabel,
    zoomObservationLabel,
    workspaceLabel,
    activeParticipantScopeParam,
    activeInspectorParticipantNodeParam,
  };
}
